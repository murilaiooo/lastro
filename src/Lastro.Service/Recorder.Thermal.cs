using System.Collections.Concurrent;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core.Thermal;
using Lastro.Storage;

namespace Lastro.Service;

/// <summary>A parte do gravador que leva a térmica ao banco e responde às telas dela.</summary>
public sealed partial class Recorder
{
    private readonly ThermalHost? _thermal;
    private int _thermalEpoch = -1;
    private readonly SemaphoreSlim _profiles = new(1, 1);
    private readonly List<ThermalHost.RecordingFrame> _thermalFrames = [];
    private readonly List<ControlEvent> _thermalEvents = [];
    private readonly List<AlertSpan> _thermalAlerts = [];
    private readonly List<CalibrationResult> _thermalCalibrations = [];
    private const string RulesKey = "termica-alertas", ActiveKey = "termica-ativa", StartsKey = "termica-partidas";
    public ThermalHost Thermal => _thermal ?? throw new InvalidOperationException("A leitura térmica está desligada.");

    private void ThermalBegin(long utc)
    {
        if (_thermal is null) return;
        var rules = DefaultRules; List<CalibrationResult> cal = [];
        _store.Transaction(() =>
        {
            _store.CloseLostAlerts();
            cal = _store.Calibrations(_thermal.Simulated);
            try { if (_store.Setting(RulesKey) is { } j) rules = JsonSerializer.Deserialize<AlertRule[]>(j) ?? rules; } catch (JsonException e) { _log("Alertas ilegíveis, vale o padrão: " + e.Message); }
        });
        _rules = rules;
        _thermal.Start(cal, Expand(rules));
        ThermalResume(utc);
    }

    /// <summary>Liga de novo o perfil que valia antes. Se o serviço vem caindo em sequência, não insiste: a placa cuida das ventoinhas.</summary>
    private void ThermalResume(long utc)
    {
        if (!int.TryParse(_store.Setting(ActiveKey), out var revision) || revision <= 0) return;
        var starts = (_store.Setting(StartsKey) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => utc - v is >= 0 and < 600_000).Append(utc).ToArray();
        var p = _store.ProfileApproved(revision) ? _store.LoadProfile(revision) : null;
        _store.Transaction(() =>
        {
            _store.SetSetting(StartsKey, string.Join(',', starts));
            if (starts.Length > 4) _store.ThermalEvent(utc, "perfil", 2, null, "O serviço do Lastro abriu mais de quatro vezes em dez minutos. As ventoinhas ficam com a placa até você ligar o perfil de novo");
        });
        if (p is null || starts.Length > 4) return;
        _thermal!.Resume(p, revision);
    }

    private long _nextDefault; private bool _chosen;
    /// <summary>
    /// Quem nunca escolheu nada recebe o modo Padrão, assim que as peças respondem. Uma vez só: qualquer escolha, inclusive voltar ao automático, vale mais.
    /// </summary>
    private void ThermalDefault(long ms)
    {
        if (_chosen || _thermal is not { Simulated: false, Bench: false } || ms < _nextDefault) return;
        _nextDefault = ms + 15_000;
        if (_store.Setting(ActiveKey) is not null) { _chosen = true; return; }
        if (_thermal.Suggest() is not { } p) return;
        _nextDefault = ms + 120_000;
        _ = Task.Run(async () =>
        {
            try
            {
                if (await SaveProfile(p, "user") is not { Revision: { } revision } || await WriteAsync(db => db.Setting(ActiveKey)) is not null) return;
                await ActivateProfile(revision);
                _log($"Ventoinhas no modo {p.Name}, que já vem ligado.");
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or TimeoutException or Microsoft.Data.Sqlite.SqliteException) { _log("O modo Padrão não ligou: " + e.Message); }
        });
    }

    // Os alertas de fábrica valem para todo sensor daquele tipo. "*" no sensor é isso
    private static readonly AlertRule[] DefaultRules =
    [
        new("cpu-quente", AlertKind.Above, "*cpu", 92, 4, 60, 1), new("gpu-quente", AlertKind.Above, "*gpu", 86, 4, 60, 1), new("ssd-quente", AlertKind.Above, "*nvme", 72, 4, 300, 1),
    ];
    private AlertRule[] _rules = DefaultRules;
    public AlertRule[] Rules => _rules;
    private AlertRule[] Expand(AlertRule[] rules)
    {
        if (_thermal is null) return [];
        var o = new List<AlertRule>();
        foreach (var r in rules)
        {
            if (!r.Sensor.StartsWith('*')) { o.Add(r); continue; }
            var group = r.Sensor[1..];
            o.AddRange(_thermal.Now.Inv.Sensors.Where(s => s.Kind == SensorKind.Temperature && SensorGroup.Of(s.Key) == group).Select(s => r with { Id = $"{r.Id}:{s.Key}"[..Math.Min(80, r.Id.Length + 1 + s.Key.Length)], Sensor = s.Key }));
        }
        return [.. o];
    }

    /// <summary>Dentro da transação da volta: tudo que a térmica juntou desde a anterior.</summary>
    private void ThermalStore(long utc)
    {
        if (_thermal is null) return;
        Take(_thermal.Snapshots, _thermalFrames, 300);
        Take(_thermal.Events, _thermalEvents, 512);
        Take(_thermal.AlertChanges, _thermalAlerts, 512);
        Take(_thermal.Calibrated, _thermalCalibrations, 32);
        foreach (var group in _thermalFrames.GroupBy(f => f.Inventory.Epoch))
        {
            var first = group.First();
            if (first.Inventory.Sensors.Count == 0) continue;
            if (group.Key != _thermalEpoch || _store.ThermalNeedsSync)
            {
                _store.ThermalSync(first.Inventory, _boot, first.Snapshot.AtMs, first.Snapshot.AtMs + _offset);
                _thermalEpoch = group.Key;
                _thermal.SetRules(Expand(_rules));
            }
            _store.AddThermal(_boot, [.. group.Select(f => f.Snapshot)], _offset);
        }
        foreach (var e in _thermalEvents) _store.ThermalEvent(e.AtMs + _offset, e.Kind, e.Severity, e.Control, e.Text);
        foreach (var a in _thermalAlerts)
        {
            _store.ThermalAlert(a.FromMs + _offset, a.ToMs + _offset, a.Rule.Id, a.Rule.Severity, AlertText(a));
            if (a.ToMs is null && a.Rule.Severity > 0) _store.ThermalPin(_boot, a.FromMs - 600_000, a.FromMs + 600_000, "alert", a.Rule.Id);
        }
        foreach (var c in _thermalCalibrations) _store.SaveCalibration(c, _thermal.Simulated, utc);
    }

    private static void Take<T>(ConcurrentQueue<T> source, List<T> batch, int limit)
    {
        while (batch.Count < limit && source.TryDequeue(out var item)) batch.Add(item);
    }

    private void ThermalCommitted()
    {
        _thermalFrames.Clear();
        _thermalEvents.Clear();
        _thermalAlerts.Clear();
        _thermalCalibrations.Clear();
    }

    private (long? Free, long? Total) Volume() { try { var d = new DriveInfo(Path.GetPathRoot(_store.Path)!); return (d.AvailableFreeSpace, d.TotalSize); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return (null, null); } }

    private string NameOf(string key) => _thermal?.Now.Inv.Sensors.FirstOrDefault(s => s.Key == key) is { } d ? $"{d.Hardware}, {d.Name}" : "Sensor";
    public string AlertText(AlertSpan a)
    {
        var unit = _thermal?.Now.Inv.Sensors.FirstOrDefault(s => s.Key == a.Rule.Sensor)?.Kind switch { SensorKind.Rpm => "RPM", SensorKind.Duty => "%", SensorKind.Voltage => "V", _ => "°C" };
        var peak = a.Peak is { } p && a.Rule.Kind is AlertKind.Above or AlertKind.Below ? $", chegou a {a.Peak:0} {unit}" : "";
        return NameOf(a.Rule.Sensor) + a.Rule.Kind switch { AlertKind.Above => $" acima de {a.Rule.Limit:0} {unit}{peak}", AlertKind.Below => $" abaixo de {a.Rule.Limit:0} {unit}{peak}", AlertKind.Stopped => " parada", _ => " sem leitura" };
    }

    // Respostas às telas -------------------------------------------------------------------
    public ThermalLive ThermalLive(bool watching = true)
    {
        var host = Thermal;
        if (watching) host.Watched();
        var now = host.Now; var at = now.Snap.AtMs; var utc = Now;
        var known = _store.Sensors().ToDictionary(s => s.Id);
        var rows = new List<SensorRow>(); var used = new HashSet<long>();
        foreach (var d in now.Inv.Sensors)
        {
            var live = d.Kind == SensorKind.Voltage; long id = live ? -1 - rows.Count : _store.SensorId(d.Key) ?? 0; // tensão não vai ao banco: o número só vale nesta resposta
            if (known.GetValueOrDefault(id) is var k && k is null && !live) continue; // ainda vai ao banco na próxima volta
            used.Add(id);
            var r = now.Snap.Sensors.GetValueOrDefault(d.Key);
            var age = r is null ? 0 : Math.Max(0, at - r.AtMs);
            var quality = r?.Why ?? Quality.Missing;
            if (quality == Quality.Good && age > 3L * Math.Max(1000, d.CadenceMs)) quality = Quality.Stale;
            rows.Add(new(id, d.Key, d.Kind, d.Source, d.Hardware, d.Name, k?.Alias, k?.Favorite ?? false, k?.Hidden ?? false, quality == Quality.Good && r?.Value is { } v ? Scale.Show(d.Kind, v) : null, quality, age, d.CadenceMs, true));
        }
        // Sensor que já existiu e hoje não aparece: o histórico dele continua
        rows.AddRange(known.Values.Where(k => !used.Contains(k.Id)).Select(k => new SensorRow(k.Id, "", k.Kind, k.Source, k.Hardware, k.Name, k.Alias, k.Favorite, k.Hidden, null, Quality.Disconnected, Math.Max(0, utc - k.LastUtcMs), k.CadenceMs, false)));
        var why = host.WhyNoControl;
        var controls = now.Inv.Controls.Select(c =>
        {
            var v = now.Channels.FirstOrDefault(x => x.D.Key == c.Key); var r = now.Snap.Controls.GetValueOrDefault(c.Key);
            var id = _store.SensorId(c.Rpm ?? "") ?? _store.SensorId(c.Key) ?? _store.SensorId(c.Key + "/duty");
            var rpm = v?.IgnoreTachometer == true ? null : v?.Paired ?? c.Rpm;
            return new ControlRow(c.Key, c.Source, c.Hardware, c.Name, id is { } named && known.TryGetValue(named, out var k) ? k.Alias : null, rpm,
                r is { Why: Quality.Good } ? r.DutyPct : null,
                rpm is not null && now.Snap.Sensors.GetValueOrDefault(rpm) is { Value: { } turns, Why: Quality.Good } tach && at - tach.AtMs is >= 0 and <= 3000 ? turns : null,
                r?.Owner ?? ControlOwner.Unknown, v?.State ?? ChannelState.Unavailable, v?.Curve, v?.AskedPct, c.MinPct, c.MaxPct, c.CanZero, c.Critical, c.Blocked, host.HasCalibration(c.Key, c.Print, rpm), v?.Note, id, c.Proven);
        });
        return new(now.Snap.Seq, now.Inv.Epoch, at + _offset, [.. rows], [.. controls], why, host.Simulated, now.Profile, host.Sources,
            [.. now.Alerts.Select(a => new AlertRow(a.Rule.Id, AlertText(a), a.Rule.Severity, a.FromMs + _offset, host.Silenced(a.Rule.Id)))], [.. now.Nodes.Select(n => new SinkRow(n.Key, n.Value.V is { } v ? Math.Round(v, 2) : null, n.Value.Why))]);
    }

    public ThermalStorage ThermalStorage() => _store.ThermalStorage(_backupDir);
    public ProfileCheck CheckProfile(ThermalProfile p) => new([.. p.Check(Thermal.Now.Inv, Thermal.CalibratedControls(p))], null);

    /// <summary>Guardar não liga nada. Perfil com erro grave também pode ser guardado como rascunho: quem barra é a ativação.</summary>
    public async Task<ProfileCheck> SaveProfile(ThermalProfile p, string origin)
    {
        if (origin is not ("user" or "import")) throw new ArgumentException("Origem desconhecida.");
        if (p.Id is not { Length: > 0 and <= 40 } || p.Name is not { Length: > 0 and <= 60 }) throw new ArgumentException("O perfil precisa de um nome de até 60 letras.");
        return CheckProfile(p) with { Revision = await WriteAsync(db => db.SaveProfile(p, origin, Now)) };
    }
    public async Task<bool> ActivateProfile(int revision, bool approvedOnly = false)
    {
        await _profiles.WaitAsync();
        try
        {
            var p = await WriteAsync(db =>
            {
                if (approvedOnly && !db.ProfileApproved(revision)) throw new ArgumentException("A revisão ainda precisa ser aprovada na tela.");
                return db.LoadProfile(revision);
            }) ?? throw new ArgumentException("Perfil não encontrado.");
            await Thermal.Activate(p, revision);
            try { return await WriteAsync(db => { if (!approvedOnly) db.ApproveProfile(revision, Now); db.SetSetting(ActiveKey, revision.ToString(System.Globalization.CultureInfo.InvariantCulture)); db.SetSetting(StartsKey, ""); return true; }); }
            catch { await Thermal.Release(null); throw; }
        }
        finally { _profiles.Release(); }
    }
    public async Task<bool> ReleaseControl(string? control)
    {
        // A lembrança sai antes: se algo falhar no meio, o perfil não volta sozinho depois
        if (control is null) await WriteAsync(db => { db.SetSetting(ActiveKey, "0"); return true; });
        return await Thermal.Release(control);
    }
    public async Task<bool> DeleteProfile(int revision)
    {
        await _profiles.WaitAsync();
        try
        {
            if (await Thermal.IsActive(revision)) throw new InvalidOperationException("Este perfil está em uso. Ative outro ou volte ao automático antes.");
            return await WriteAsync(db => db.DeleteProfile(revision)) > 0;
        }
        finally { _profiles.Release(); }
    }
    public async Task<bool> SaveRules(AlertRule[] rules)
    {
        if (rules.Length > 60 || rules.Any(r => !r.Valid) || rules.DistinctBy(r => r.Id).Count() != rules.Length) throw new ArgumentException("Alerta fora do limite.");
        await WriteAsync(db => { db.SetSetting(RulesKey, JsonSerializer.Serialize(rules)); return true; });
        _rules = rules;
        Thermal.SetRules(Expand(rules));
        return true;
    }
}
