using System.Collections.Concurrent;
using Lastro.Contracts;
using Lastro.Core.Thermal;
using Lastro.Sources;
using Inventory = Lastro.Core.Thermal.Inventory;

namespace Lastro.Service;

/// <summary>
/// Temperaturas e ventoinhas, em thread própria. Não espera o banco nem a tela: pausar a gravação não solta as ventoinhas, e banco lento não atrasa a proteção.
/// O que precisa ser gravado sai por uma fila que o gravador esvazia.
/// </summary>
public sealed class ThermalHost : IControlWriter, IDisposable
{
    private sealed record Batch(Inventory Inv, int DeviceGeneration, IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls);
    private sealed class Source(string name, Func<IThermalProvider> open, Func<long> clock) : IDisposable
    {
        private long _look; private Inventory _inv = Inventory.Empty; private int _generation;
        public Isolated<IThermalProvider, Batch> Device { get; private set; } = null!;
        public string Name => name;
        /// <summary>Última lista de peças que respondeu. Fonte que cai continua na lista, sem leitura.</summary>
        public Inventory Inventory = Inventory.Empty; public int Generation;
        public bool Pending;
        public void Refresh() => Interlocked.Exchange(ref _look, 0);
        public Source Init()
        {
            Device = new(name, open, d =>
            {
                var now = clock();
                // De minuto em minuto confere se alguma peça entrou ou saiu
                if (now >= Interlocked.Read(ref _look) || _generation != Device.Opened)
                {
                    Interlocked.Exchange(ref _look, now + 60_000);
                    _inv = d.Discover();
                    // O componente respondeu antes de achar as peças: pergunta de novo já, e não daqui a um minuto
                    if (_inv.Sensors.Count == 0) Interlocked.Exchange(ref _look, now + 500);
                    _generation = Device.Opened;
                }
                var (s, c) = d.Read(now);
                if (d is BrokerClient { Known: { Sensors.Count: > 0 } known }) _inv = known;
                return new(_inv, _generation, s, c);
            });
            return this;
        }
        public void Dispose() => Device.Dispose();
    }

    private readonly Source[] _sources;
    private readonly Func<long> _clock;
    private readonly SensorFiles _files;
    private readonly ControlEngine _engine;
    private readonly AlertEngine _alerts = new();
    private readonly ManualResetEventSlim _stop = new();
    private readonly ConcurrentQueue<Action> _asks = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private readonly ProfileKeeper _keep = new(); private bool _gaveUp;
    private int _queued;
    private int _epoch; private long _seq, _watched = long.MinValue / 2;
    private Calibrator? _cal; private PairingProbe? _pair; private volatile CalibrationStatus? _calNow; private string? _calRpm;
    private volatile Dictionary<(string, string), CalibrationResult> _known = [];
    private volatile State _now = new(Inventory.Empty, ThermalSnapshot.Empty, [], [], [], null);
    private int? _profile;
    /// <summary>Outro controlador de ventoinhas aberto. Com ele, o Lastro não assume.</summary>
    public volatile string? Rival;
    /// <summary>Fechar por completo: o componente de sensores fecha junto.</summary>
    public volatile bool Closing;

    public sealed record State(Inventory Inv, ThermalSnapshot Snap, IReadOnlyList<ControlEngine.View> Channels, Dictionary<string, Value> Nodes, IReadOnlyList<AlertSpan> Alerts, int? Profile);
    public sealed record RecordingFrame(Inventory Inventory, ThermalSnapshot Snapshot);
    public State Now => _now;
    public bool Simulated { get; }
    /// <summary>Serviço de desenvolvimento: o componente é sempre de mentira, então um controlador aberto no PC não importa.</summary>
    public bool Bench { get; init; }

    // Para o gravador
    public readonly ConcurrentQueue<RecordingFrame> Snapshots = new();
    public readonly ConcurrentQueue<ControlEvent> Events = new();
    public readonly ConcurrentQueue<AlertSpan> AlertChanges = new();
    public readonly ConcurrentQueue<CalibrationResult> Calibrated = new();

    public ThermalHost(IEnumerable<(string Name, Func<IThermalProvider> Open)> sources, string files, Func<long> clock, bool simulated = false)
    {
        (_clock, _files, Simulated) = (clock, new(files), simulated);
        _sources = [.. sources.Select(s => new Source(s.Name, s.Open, clock).Init())];
        _engine = new(this);
    }

    /// <summary>Começo do motivo quando a peça não existe neste PC. Não é falha.</summary>
    public const string Absent = "Este PC não tem", Resting = "Dormindo para poupar bateria";
    public SourceState[] Sources => [.. _sources.Select(s => new SourceState(s.Name, s.Device.Error is not { } e || e.StartsWith(Absent, StringComparison.Ordinal), s.Device.Error ?? "Lendo"))];
    /// <summary>Por que o Lastro não pode comandar ventoinha nenhuma. Nulo quando pode.</summary>
    public string? WhyNoControl
    {
        get
        {
            if (Rival is { } other) return $"O {other} está aberto e já comanda as ventoinhas";
            var c = _now.Inv.Controls;
            return c.Count == 0 ? "O Lastro não achou aqui uma ventoinha que saiba comandar. Quem cuida delas é a própria placa" : c.All(x => x.Blocked is not null) ? c[^1].Blocked : null;
        }
    }

    public void Start(IReadOnlyList<CalibrationResult> calibrations, AlertRule[] rules)
    {
        _known = calibrations.ToDictionary(c => (c.Control, c.Print));
        _alerts.Set(rules);
        _thread = new(Loop) { Name = "Térmica", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }
    public void Watched() { if (Environment.TickCount64 - Interlocked.Exchange(ref _watched, Environment.TickCount64) > 10_000) _wake.Set(); }

    /// <summary>Roda na thread térmica, a única que mexe no motor.</summary>
    public async Task<T> Ask<T>(Func<ControlEngine, T> f)
    {
        if (_stop.IsSet) throw new InvalidOperationException("A leitura térmica está encerrando.");
        if (Interlocked.Increment(ref _queued) > 32)
        {
            Interlocked.Decrement(ref _queued);
            throw new InvalidOperationException("Há pedidos térmicos demais em andamento.");
        }
        var deadline = Environment.TickCount64 + 8000;
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _asks.Enqueue(() =>
        {
            Interlocked.Decrement(ref _queued);
            try
            {
                if (Environment.TickCount64 >= deadline || _stop.IsSet) throw new TimeoutException("O pedido não foi executado.");
                done.SetResult(f(_engine));
            }
            catch (Exception e) { done.SetException(e); }
        });
        _wake.Set();
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    // Comandos da pessoa -------------------------------------------------------------------
    private void Free() { if (WhyNoControl is { } w) throw new InvalidOperationException(w + "."); }
    private bool Measuring => _cal is { Running: true } || _pair is { Running: true };
    private bool Busy => Measuring || _engine.Channels.Any(c => c.State is ChannelState.Armed or ChannelState.Manual or ChannelState.Curve or ChannelState.Releasing);
    private void StopMeasurement(string reason, bool allowFallback = true) { _cal?.Cancel(reason, allowFallback); _pair?.Cancel(reason); }
    private void Event(ControlEvent item)
    {
        Events.Enqueue(item);
        while (Events.Count > 512) Events.TryDequeue(out _);
    }
    public HashSet<string> CalibratedControls(ThermalProfile p)
    {
        var known = _known;
        var valid = new HashSet<string>();
        foreach (var d in _now.Inv.Controls)
        {
            var channel = p.Channels.FirstOrDefault(c => c.Control == d.Key);
            if (channel?.IgnoreTachometer != true && known.TryGetValue((d.Key, d.Print), out var result) && result.Matches(d, channel?.Paired))
                valid.Add(d.Key);
        }
        return valid;
    }
    public CalibrationResult[] Calibrations() { var k = _known; return [.. _now.Inv.Controls.Where(c => k.ContainsKey((c.Key, c.Print))).Select(c => k[(c.Key, c.Print)])]; }
    public bool HasCalibration(string key, string print, string? rpm) =>
        _known.GetValueOrDefault((key, print)) is { Format: >= 2, RpmSensor: { } source } && source == rpm;

    public Task<bool> Activate(ThermalProfile p, int revision) => Ask(e =>
    {
        if (p.Channels.Any(c => c.Mode != ChannelMode.Firmware)) Free();
        if (p.Check(_now.Inv, CalibratedControls(p)).FirstOrDefault(i => i.Fatal) is { } bad) throw new InvalidOperationException($"{(bad.Path.Length > 0 ? bad.Path + ": " : "")}{bad.Text}");
        if (Measuring) throw new InvalidOperationException("Há uma medição em andamento.");
        e.Activate(p, _clock()); _profile = revision;
        _keep.Want(p, revision); _gaveUp = false;
        return true;
    });
    /// <summary>O perfil que estava ligado antes de o serviço fechar. Volta sozinho quando as peças responderem.</summary>
    public void Resume(ThermalProfile p, int revision) => _asks.Enqueue(() => _keep.Want(p, revision, true));
    private volatile int _steadyEpoch = -1; private long _steadyAt;
    /// <summary>O modo Padrão para as peças deste PC. Só depois de meio minuto com a mesma lista, com a placa mandando em tudo e com leitura boa.</summary>
    public ThermalProfile? Suggest()
    {
        var now = _now; var at = _clock();
        if (now.Inv.Epoch != _steadyEpoch) { (_steadyEpoch, _steadyAt) = (now.Inv.Epoch, at); return null; }
        if (at - _steadyAt < 30_000 || WhyNoControl is not null || Measuring || now.Profile is not null) return null;
        var p = Starter.Make(now.Inv, StarterKind.Standard, "modelo-padrao", Before);
        return p is null || p.Check(now.Inv, CalibratedControls(p)).Any(i => i.Fatal) ? null : p;
        (double?, double?) Before(string key)
        {
            var c = now.Snap.Controls.GetValueOrDefault(key); var d = now.Inv.Controls.First(x => x.Key == key);
            return (c?.DutyPct, d.Rpm is { } r && now.Snap.Sensors.GetValueOrDefault(r) is { Value: { } v, Why: Quality.Good } ? v : null);
        }
    }
    public Task<bool> Manual(string control, double pct) => Ask(e =>
    {
        Free();
        if (Measuring) throw new InvalidOperationException("Há uma medição em andamento.");
        e.Manual(control, pct, _clock());
        if (e.ChannelOf(control) is { } set) _keep.Override(set);
        return true;
    });
    public Task<bool> IsActive(int revision) => Ask(_ => _profile == revision);
    public Task<bool> Release(string? control) => Ask(e =>
    {
        if (control is not null && _now.Inv.Controls.All(c => c.Key != control)) throw new ArgumentException("Controle não encontrado.");
        if (control is null || control == _cal?.Control || control == _pair?.Control) StopMeasurement("Devolvido a pedido");
        e.Release(control, _clock());
        if (control is null) { _profile = null; _keep.Forget(); }
        else _keep.Override(new(control));
        if (e.Channels.Any(c => (control is null || control == c.D.Key) && c.State == ChannelState.Releasing))
            throw new InvalidOperationException("A devolução ainda não foi confirmada.");
        return true;
    });
    /// <summary>Um sumiu, outro entrou: o que valia deixa de valer sem esperar ninguém.</summary>
    public void SetRules(AlertRule[] rules) => _asks.Enqueue(() => _alerts.Set(rules));
    public Task<bool> Silence(string rule, int minutes) => Ask(_ =>
    {
        if (rule.Length > 80) throw new ArgumentException("Alerta inválido.");
        _alerts.Silence(rule, _clock() + Math.Clamp(minutes, 0, 24 * 60) * 60_000L);
        return true;
    });
    public bool Silenced(string rule) => _alerts.Silenced(rule, _clock());

    private ControlDescriptor CheckMeasurement(string control)
    {
        Free();
        if (Busy) throw new InvalidOperationException("Volte todas as ventoinhas ao automático e conclua a medição anterior.");
        var d = _now.Inv.Controls.FirstOrDefault(c => c.Key == control) ?? throw new ArgumentException("Controle não encontrado.");
        if (d.Blocked is { } w) throw new InvalidOperationException(w);
        if (_now.Snap.Controls.GetValueOrDefault(control)?.Owner != ControlOwner.Firmware) throw new InvalidOperationException("A volta ao automático ainda não foi confirmada.");
        return d;
    }

    /// <summary>Medir exige a placa no comando de tudo. O perfil sai e volta sozinho no fim.</summary>
    private async Task Clear(string control)
    {
        await Ask(e => { Free(); if (Measuring) throw new InvalidOperationException("Há uma medição em andamento."); if (Busy) { e.Release(null, _clock(), "Devolvido para medir"); _profile = null; } _pauseUntil = _clock() + 12_000; return true; });
        for (var i = 0; i < 50; i++)
        {
            if (_now.Channels.All(c => c.State is not (ChannelState.Releasing or ChannelState.Armed or ChannelState.Curve or ChannelState.Manual)) && _now.Snap.Controls.GetValueOrDefault(control)?.Owner == ControlOwner.Firmware) return;
            await Task.Delay(200);
        }
        throw new InvalidOperationException("A placa ainda não confirmou que voltou a mandar. Tente de novo.");
    }
    private long _pauseUntil;

    public async Task<bool> Calibrate(string control, string? rpm) { await Clear(control); return await Ask(_ =>
    {
        var d = CheckMeasurement(control);
        if (rpm is not null && _now.Inv.Sensors.All(s => s.Key != rpm || s.Kind != SensorKind.Rpm)) throw new ArgumentException("Medidor de rotação não encontrado.");
        _calRpm = rpm ?? d.Rpm ?? throw new InvalidOperationException("Esta ventoinha não tem medidor de rotação. Escolha o par dela antes.");
        _cal = new(d, this, _clock(), rpmSensor: _calRpm);
        _calNow = new(control, _cal.Step, 0, null, null, true, Simulated);
        return true;
    }); }
    public async Task<bool> Pair(string control) { await Clear(control); return await Ask(_ =>
    {
        var d = CheckMeasurement(control);
        var available = _now.Inv.Sensors.Where(s => s.Kind == SensorKind.Rpm && s.Source == d.Source).Take(64).ToArray();
        if (available.Length == 0) throw new InvalidOperationException("Nenhum tacômetro disponível nesta fonte.");
        _pair = new(d, this, available);
        _calNow = new(control, _pair.Step, 0, null, null, true, Simulated);
        return true;
    }); }
    public async Task<bool> Refresh()
    {
        var seq = await Ask(_ =>
        {
            if (Measuring) throw new InvalidOperationException("Aguarde a medição antes de atualizar os sensores.");
            foreach (var source in _sources) source.Refresh();
            return Now.Snap.Seq;
        });
        for (var i = 0; i < 40 && Now.Snap.Seq == seq; i++) await Task.Delay(100);
        return Now.Snap.Seq != seq;
    }
    public Task<bool> CancelCalibration() => Ask(_ => { StopMeasurement("Cancelado"); return true; });
    public CalibrationStatus? Calibration => _calNow;

    // O motor e a calibração escrevem por aqui: o dono da peça é quem recebe
    private IControlWriter? WriterOf(string control) =>
        _sources.FirstOrDefault(s => s.Inventory.Controls.Any(c => c.Key == control && c.Blocked is null))?.Device.Device as IControlWriter;
    WriteOutcome IControlWriter.Set(string control, double pct, int leaseMs) => WriterOf(control)?.Set(control, pct, leaseMs) ?? WriteOutcome.Rejected;
    bool IControlWriter.Release(string control) => WriterOf(control)?.Release(control) ?? false;

    // Uma volta --------------------------------------------------------------------------------
    private void Loop()
    {
        while (!_stop.IsSet)
        {
            var began = Environment.TickCount64;
            try { for (var i = 0; i < 8 && _asks.TryDequeue(out var a); i++) a(); Tick(); }
            catch (Exception e) { Event(new(_clock(), null, "leitura", 1, "Térmica, volta perdida: " + e.Message)); }
            var watching = began - Interlocked.Read(ref _watched) < 10_000;
            // Comandando ou com a tela aberta, 1 s. Senão 2 s: os picos continuam aparecendo, e custa a metade
            // Na partida, há um perfil esperando as peças responderem: confere mais depressa
            var starting = _profile is null && _keep.Wanted is not null && began - _opened < 60_000;
            var wait = (int)Math.Max(50, (starting ? 250 : _engine.Active || Measuring || watching ? 1000 : 2000) - (Environment.TickCount64 - began));
            _wake.WaitOne(wait);
        }
        StopMeasurement("O serviço está parando");
        _engine.Release(null, _clock(), "O serviço está parando");
        for (var i = 0; i < 3 && _engine.Holding; i++) { Thread.Sleep(300); _engine.Tick(_now.Snap, _clock() + 2000 * (i + 1), _ => Value.None("")); }
        if (_engine.Holding) Event(new(_clock(), null, "devolucao", 2, "Uma devolução não foi confirmada."));
        else if (Closing) Event(new(_clock(), null, "devolucao", 0, "O Lastro foi fechado por completo. As ventoinhas ficaram com a placa."));
        foreach (var e in _engine.TakeEvents()) Event(e);
    }

    private void Tick()
    {
        var now = _clock();
        var changed = false;
        var sensors = new Dictionary<string, SensorReading>(); var controls = new Dictionary<string, ControlReading>();
        var deadline = Environment.TickCount64 + 1800;
        var fast = _engine.Active || Measuring || Environment.TickCount64 - Interlocked.Read(ref _watched) < 10_000;
        foreach (var s in _sources) { if (s.Device.Device is BrokerClient b) b.Fast = fast; s.Pending = s.Device.TryBeginRead(); }
        foreach (var s in _sources)
        {
            var b = s.Pending ? s.Device.EndRead((int)Math.Max(0, deadline - Environment.TickCount64)) : null;
            if (b is not null && !ReferenceEquals(b.Inv, s.Inventory))
            {
                changed |= s.Generation != b.DeviceGeneration || !s.Inventory.Sensors.SequenceEqual(b.Inv.Sensors) || !s.Inventory.Controls.SequenceEqual(b.Inv.Controls);
                s.Inventory = b.Inv;
                s.Generation = b.DeviceGeneration;
            }
            foreach (var d in s.Inventory.Sensors) sensors[d.Key] = new(d.Key, null, b is null ? Quality.Timeout : Quality.Missing, now);
            if (b is null) continue;
            foreach (var r in b.Sensors) if (sensors.ContainsKey(r.Key)) sensors[r.Key] = r;
            // A mesma ventoinha pode vir de duas fontes: vale a que pode comandar
            foreach (var c in b.Controls)
                if (!controls.ContainsKey(c.Key) || s.Inventory.Controls.Any(x => x.Key == c.Key && x.Blocked is null)) controls[c.Key] = c;
        }
        now = _clock();
        var inv = _now.Inv;
        if (changed)
        {
            StopMeasurement("O inventário mudou");
            inv = new(++_epoch, [.. _sources.SelectMany(s => s.Inventory.Sensors).DistinctBy(s => s.Key)],
                [.. _sources.SelectMany(s => s.Inventory.Controls).GroupBy(c => c.Key).Select(g => g.FirstOrDefault(c => c.Blocked is null) ?? g.Last())]);
            _engine.SetInventory(inv, now, d => _known.GetValueOrDefault((d.Key, d.Print)));
            Event(new(now, null, "inventario", 0, $"{inv.Sensors.Count} sensores e {inv.Controls.Count} ventoinhas no inventário"));
        }
        var snap = new ThermalSnapshot(++_seq, _epoch, now, sensors, controls);
        if (Rival is { } rival) { _engine.YieldToOther(now, $"O {rival} abriu"); _profile = null; }
        if (Measuring)
        {
            if (now - _now.Snap.AtMs >= ControlEngine.LeaseMs || Rival is not null)
                StopMeasurement("A comunicação foi interrompida ou há outro controlador aberto", allowFallback: false);
            if (controls.GetValueOrDefault(_cal?.Control ?? _pair!.Control) is not { Why: Quality.Good, Owner: not (ControlOwner.Other or ControlOwner.Unknown) })
                StopMeasurement("Não foi possível confirmar o estado do controlador", allowFallback: false);
        }
        _engine.Tick(snap, now, f => _files.Read(f, now));
        double? Hot()
        {
            double? max = null;
            foreach (var d in inv.Sensors.Where(d => d.Kind == SensorKind.Temperature && SensorGroup.Of(d.Key) is "cpu" or "gpu"))
            {
                if (!sensors.TryGetValue(d.Key, out var r) || r is not { Value: { } value, Why: Quality.Good } || now - r.AtMs is < 0 or > 3000)
                    return null;
                var t = Scale.Show(SensorKind.Temperature, value);
                max = Math.Max(max ?? t, t);
            }
            return max;
        }
        if (_cal is { } cal)
        {
            if (cal.Running)
            {
                var tach = sensors.GetValueOrDefault(_calRpm!);
                cal.Tick(now, tach is { Value: { } rpm, Why: Quality.Good } && now - tach.AtMs is >= 0 and <= 1500 ? rpm : null, Hot(), tach?.AtMs);
            }
            _calNow = new(cal.Control, cal.Step, cal.Progress, cal.Result, cal.Error, cal.Running, Simulated);
            if (!cal.Running)
            {
                if (cal.Result is { } ok)
                {
                    _known = new(_known) { [(ok.Control, ok.Print)] = ok };
                    _engine.SetCalibration(ok.Control, ok);
                    Calibrated.Enqueue(ok);
                    while (Calibrated.Count > 32) Calibrated.TryDequeue(out _);
                }
                Event(new(now, cal.Control, "calibracao", cal.Error is null ? 0 : 1, cal.Error is null ? "Calibração pronta" : "Calibração cancelada: " + cal.Error));
                _cal = null;
            }
        }
        if (_pair is { } pair)
        {
            if (pair.Running) pair.Tick(now, sensors, Hot());
            _calNow = new(pair.Control, pair.Step, pair.Progress, null, pair.Error, pair.Running, Simulated, pair.Result);
            if (!pair.Running)
            {
                Event(new(now, pair.Control, "pareamento", pair.Error is null ? 0 : 1, pair.Error ?? "Comparação concluída"));
                _pair = null;
            }
        }
        Keep(now, inv);
        foreach (var e in _engine.TakeEvents()) Event(e);
        var kinds = _engine.Sensors;
        foreach (var a in _alerts.Tick(now, key => sensors.TryGetValue(key, out var r) ? (r.Value is { } v && kinds.TryGetValue(key, out var d) ? Scale.Show(d.Kind, v) : null, r.Why) : (null, Quality.Disconnected))) AlertChanges.Enqueue(a);
        while (AlertChanges.Count > 512) AlertChanges.TryDequeue(out _);
        _now = new(inv, snap, _engine.Channels, _engine.Nodes, _alerts.Open, _profile);
        Snapshots.Enqueue(new(inv, snap));
        while (Snapshots.Count > 300) Snapshots.TryDequeue(out _); // o gravador parou: melhor perder o mais velho que crescer sem fim
    }

    /// <summary>Religa o perfil da pessoa quando o motivo da queda passou.</summary>
    private void Keep(long now, Inventory inv)
    {
        if (_keep.Wanted is not { } p || Measuring || now < _pauseUntil) return;
        var lost = _profile is null || ProfileKeeper.Lost(p, _engine.Channels);
        string? bad = lost ? WhyNoControl ?? p.Check(inv, CalibratedControls(p)).FirstOrDefault(i => i.Fatal)?.Text : null;
        if (_keep.Due(now, bad is null, lost))
        {
            _engine.Activate(p, now, true); _profile = _keep.Revision;
            if (!_took) Event(new(now, null, "perfil", 0, $"O perfil {p.Name} voltou {(Environment.TickCount64 - _opened) / 1000.0:0.0} s depois de o serviço abrir"));
            _took = true;
        }
        else if (_keep.GaveUp && !_gaveUp) { _gaveUp = true; Event(new(now, null, "perfil", 2, $"O perfil {p.Name} caiu várias vezes seguidas. As ventoinhas ficaram com a placa até você ligar o perfil de novo")); }
        if (bad is null) _badSince = -1;
        else if (_badSince < 0) _badSince = now;
        else if (now - _badSince > 120_000 && _saidBad != bad) { _saidBad = bad; Event(new(now, null, "perfil", 1, $"O perfil {p.Name} está esperando: {bad}")); }
    }
    private long _badSince = -1; private string? _saidBad;
    private readonly long _opened = Environment.TickCount64; private bool _took;

    public void Dispose()
    {
        _stop.Set(); _wake.Set();
        _thread?.Join(8000);
        if (Closing) foreach (var s in _sources) if (s.Device.Device is BrokerClient b) b.Quit();
        foreach (var s in _sources) s.Dispose();
    }
}
