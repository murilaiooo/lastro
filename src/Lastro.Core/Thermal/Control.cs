namespace Lastro.Core.Thermal;

public enum ChannelState { Unavailable, Firmware, Observe, Armed, Manual, Curve, Fault, Releasing }

/// <param name="Severity">0 informa, 1 atenção, 2 grave.</param>
public sealed record ControlEvent(long AtMs, string? Control, string Kind, int Severity, string Text);

/// <summary>Do valor da curva ao comando. Uma por controle, com a memória do último comando.</summary>
public sealed class OutputShaper
{
    /// <summary>Piso de ventoinha sem calibração que não pode parar.</summary>
    public const double UnknownFloor = 30;
    private double? _last; private long _at, _kickUntil;
    public void Reset() { _last = null; _kickUntil = 0; }
    /// <summary>De onde a rampa parte: o que a peça fazia antes de o Lastro mandar.</summary>
    public void StartFrom(double? pct, long now) => (_last, _at) = (pct, now);

    /// <param name="y">% ou RPM, conforme o canal.</param>
    /// <param name="emergency">Passa por cima de rampa, teto da pessoa e faixas evitadas.</param>
    /// <returns>Nulo quando não dá para decidir.</returns>
    public double? Next(Channel c, ControlDescriptor d, double y, CalibrationResult? cal, long now, bool emergency)
    {
        if (!double.IsFinite(y)) return null;
        if (c.Rpm && c.Mode == ChannelMode.Curve && !emergency) { if (cal is null) return null; y = cal.PctFor(y); }
        var target = y + c.OffsetPct;
        var zero = c.AllowZero && d is { CanZero: true, Critical: false };
        if (emergency) target = 100;
        else if (target <= 0 || target < c.StopPct) target = zero ? 0 : Math.Max(c.MinPct, d.MinPct);
        if (target > 0)
        {
            // O piso é o menor giro que ela sustenta. Sem calibração, vale um que qualquer ventoinha de gabinete aguenta
            var floor = Math.Max(d.MinPct, Math.Max(c.MinPct, cal?.StopPct ?? (zero || d.Critical ? 0 : UnknownFloor)));
            target = Math.Clamp(target, floor, emergency ? 100 : Math.Max(floor, c.MaxPct));
            if (!emergency) target = Skip(c, target);
        }

        var v = target;
        if (_last is { } last && !emergency)
        {
            var s = Math.Clamp((now - _at) / 1000.0, 0, 10);
            if (last == 0 && target > 0) { _kickUntil = now + c.KickMs; v = target; }
            else if (target > last && c.UpPerS > 0) v = Math.Min(target, last + c.UpPerS * s);
            else if (target < last && c.DownPerS > 0) v = Math.Max(target, last - c.DownPerS * s);
            if (v > 0 && v != target) v = Pass(c, v, target > last); // no meio da rampa também não para em faixa ruim
            if (zero && target == 0 && v > 0 && v < Math.Max(c.StopPct, cal?.StopPct ?? 0)) v = 0;
        }
        (_last, _at) = (v, now);
        if (now < _kickUntil && v > 0) v = Math.Max(v, Math.Max(c.StartPct, cal?.StartPct ?? 0));
        // Por último, o que a peça aceita. Nada passa daqui
        return v <= 0 ? zero ? 0 : d.MinPct : Math.Clamp(v, d.MinPct, d.MaxPct);
    }

    private static double Skip(Channel c, double v) { foreach (var b in c.Avoid ?? []) if (v > b.From && v < b.To) return b.To; return v; }
    private static double Pass(Channel c, double v, bool up) { foreach (var b in c.Avoid ?? []) if (v > b.From && v < b.To) return up ? b.To : b.From; return v; }
}

/// <summary>Empréstimo de comando. Vive do lado que tem o hardware, em thread própria: se o resto travar, isto devolve.</summary>
public sealed class LeaseTable
{
    private readonly Dictionary<string, long> _until = [];
    private readonly Lock _lock = new();
    public void Renew(string control, long now, int ms) { lock (_lock) _until[control] = now + Math.Clamp(ms, 500, 10_000); }
    public void Drop(string control) { lock (_lock) _until.Remove(control); }
    public string[] Held { get { lock (_lock) return [.. _until.Keys]; } }
    /// <summary>Vencidos. Continuam na lista até alguém confirmar a devolução com <see cref="Drop"/>.</summary>
    public string[] Expired(long now) { lock (_lock) return [.. _until.Where(x => x.Value <= now).Select(x => x.Key)]; }
}

/// <summary>
/// O motor: decide o estado de cada canal a cada retrato. Não conhece hardware, banco nem relógio.
/// Regra de ouro: na dúvida, devolve ao firmware; se a devolução não for confirmada, vai a 100 %.
/// </summary>
public sealed class ControlEngine(IControlWriter writer)
{
    public const int LeaseMs = 5000, GoodNeeded = 3, StaleIntervals = 3;
    private sealed class Chan
    {
        public required ControlDescriptor D; public Channel? C; public ChannelState State = ChannelState.Firmware; public readonly OutputShaper Shape = new();
        public double? Asked, Written; public long WroteAt, WroteSince, StaleSince = -1, StallSince = -1, HotUntil = -1, RetryAt, ConflictSince = -1; public int Good, Fails; public bool Emergency, Stalled; public string? Note; public CalibrationResult? Cal; public long ProbeAt = -1; public double ProbePct; public double? ProbeRpm;
        public bool Ours => State is ChannelState.Manual or ChannelState.Curve;
    }
    private readonly Dictionary<string, Chan> _chans = [];
    private readonly List<ControlEvent> _events = [];
    /// <summary>Em peça nunca conferida: as que já mostraram que obedecem, e as que não obedeceram e ficam com a placa até a pessoa ligar de novo.</summary>
    private readonly HashSet<string> _answered = [], _muted = [];
    private CurveRunner? _runner;
    private int _epoch = -1;
    private long _now, _seq = -1;
    private Dictionary<string, SensorDescriptor> _sensors = [];
    public Dictionary<string, Value> Nodes { get; private set; } = [];
    public IReadOnlyDictionary<string, SensorDescriptor> Sensors => _sensors;

    public sealed record View(ControlDescriptor D, ChannelState State, double? AskedPct, string? Curve, string? Note, bool Emergency, bool Calibrated, string? Paired = null, bool IgnoreTachometer = false, bool Muted = false);
    public IReadOnlyList<View> Channels => [.. _chans.Values.Select(c => new View(c.D, c.State, c.Asked, c.C?.Curve, c.Note, c.Emergency, c.C?.IgnoreTachometer != true && c.Cal?.Matches(c.D, c.C?.Paired) == true, c.C?.Paired, c.C?.IgnoreTachometer == true, _muted.Contains(c.D.Key)))];
    public Channel? ChannelOf(string control) => _chans.GetValueOrDefault(control)?.C;
    /// <summary>Comandando ou prestes a: a leitura precisa ser de segundo em segundo.</summary>
    public bool Active => _chans.Values.Any(c => c.Ours || c.State is ChannelState.Releasing or ChannelState.Armed);
    public bool Holding => _chans.Values.Any(c => c.Ours || c.State == ChannelState.Releasing);
    public List<ControlEvent> TakeEvents() { var l = _events.ToList(); _events.Clear(); return l; }
    private void Say(Chan? c, string kind, int severity, string text) { _events.Add(new(_now, c?.D.Key, kind, severity, c is null ? text : $"{c.D.Name}: {text}")); if (c is not null) c.Note = text; }

    /// <summary>Peças novas, volta da suspensão ou driver reiniciado. Tudo volta ao firmware e precisa provar de novo que lê bem.</summary>
    /// <param name="calibration">Calibração válida para a impressão daquela peça.</param>
    public void SetInventory(Inventory inv, long now, Func<ControlDescriptor, CalibrationResult?> calibration)
    {
        _now = now;
        var old = _chans.ToDictionary();
        foreach (var c in old.Values.Where(c => c.Ours || c.State == ChannelState.Releasing)) TryRelease(c);
        _sensors = inv.Sensors.ToDictionary(s => s.Key);
        _chans.Clear(); _epoch = inv.Epoch;
        foreach (var d in inv.Controls)
        {
            var c = new Chan { D = d, Cal = calibration(d), State = d.Blocked is null ? ChannelState.Firmware : ChannelState.Observe, Note = d.Blocked };
            _chans[d.Key] = c;
            if (!old.TryGetValue(d.Key, out var was)) continue;
            if (was.State == ChannelState.Releasing) { c.State = ChannelState.Releasing; c.C = was.C; continue; } // ainda deve a devolução
            if (was.C is null || was.State == ChannelState.Fault) { c.State = was.State == ChannelState.Fault ? ChannelState.Fault : c.State; c.Note = was.Note ?? c.Note; continue; }
            if (was.D.Print != d.Print) { c.State = ChannelState.Fault; Say(c, "peca", 1, "a peça mudou. Confira e ative de novo"); continue; }
            (c.C, c.State, c.Note) = (was.C, ChannelState.Armed, "Conferindo os sensores antes de voltar a comandar");
        }
        foreach (var gone in old.Values.Where(c => c.C is not null && !_chans.ContainsKey(c.D.Key))) Say(gone, "peca", 1, "sumiu. O comando parou");
    }

    public void SetCalibration(string control, CalibrationResult? cal) { if (_chans.TryGetValue(control, out var c)) c.Cal = cal; }

    /// <summary>Liga um perfil já aprovado e conferido. Nada é escrito ainda: cada canal espera três leituras boas.</summary>
    /// <param name="again">O Lastro religando sozinho. A ventoinha que não obedeceu continua de fora.</param>
    public void Activate(ThermalProfile p, long now, bool again = false)
    {
        _now = now;
        if (!again) _muted.Clear();
        _runner = new(p);
        var by = p.Channels.ToDictionary(c => c.Control);
        foreach (var c in _chans.Values)
        {
            if (by.GetValueOrDefault(c.D.Key) is { Mode: not ChannelMode.Firmware } n && c.D.Blocked is null && !_muted.Contains(c.D.Key))
            {
                (c.C, c.Fails, c.Good) = (n, 0, 0);
                // Trocar de perfil não solta a ventoinha no meio do caminho: a rampa continua de onde estava
                if (c.Ours) c.State = n.Mode == ChannelMode.Curve ? ChannelState.Curve : ChannelState.Manual;
                else if (c.State != ChannelState.Releasing) c.State = ChannelState.Armed;
                c.Note = null;
            }
            else { c.C = null; if (_muted.Contains(c.D.Key)) continue; if (c.Ours || c.State == ChannelState.Armed) BeginRelease(c, "O perfil deixa esta ventoinha no automático"); }
        }
        Say(null, "perfil", 0, $"Perfil {p.Name} ativado");
    }

    public void Manual(string control, double pct, long now)
    {
        _now = now;
        if (!_chans.TryGetValue(control, out var c)) throw new ArgumentException("Controle não encontrado.");
        if (c.D.Blocked is { } why) throw new InvalidOperationException(why);
        if (c.State == ChannelState.Releasing) throw new InvalidOperationException("Aguarde a confirmação de devolução.");
        if (!(pct is >= 0 and <= 100)) throw new ArgumentException("De 0 a 100 %.");
        c.C = (c.C ?? new Channel(control)) with { Mode = ChannelMode.Manual, ManualPct = pct };
        _muted.Remove(control);
        (c.Fails, c.Good) = (0, GoodNeeded); // a pessoa está olhando: não espera
        if (!c.Ours) c.Shape.Reset();
        c.State = ChannelState.Manual;
    }

    /// <summary>Devolve ao firmware. Nulo devolve tudo e esquece o perfil.</summary>
    public void Release(string? control, long now, string why = "Devolvido a pedido")
    {
        _now = now;
        foreach (var c in _chans.Values.Where(c => control is null || c.D.Key == control))
        {
            c.C = null;
            if (c.Ours) BeginRelease(c, why);
            else if (c.State is ChannelState.Armed or ChannelState.Fault) { c.State = c.D.Blocked is null ? ChannelState.Firmware : ChannelState.Observe; c.Note = null; }
        }
        if (control is null) _runner = null;
    }

    public void YieldToOther(long now, string reason)
    {
        _now = now;
        foreach (var c in _chans.Values.Where(c => c.Ours || c.State is ChannelState.Armed or ChannelState.Releasing))
            YieldToOther(c, reason);
    }

    private void YieldToOther(Chan c, string reason)
    {
        bool ok;
        try { ok = writer.Release(c.D.Key); } catch (Exception) { ok = false; }
        c.C = null;
        c.State = ChannelState.Fault;
        c.Shape.Reset();
        (c.Asked, c.Written, c.Emergency) = (null, null, false);
        Say(c, "disputa", 2, ok ? reason : reason + ". Devolução sem confirmação");
    }

    private void BeginRelease(Chan c, string why) { c.State = ChannelState.Releasing; c.RetryAt = 0; Say(c, "devolucao", 0, why); TryRelease(c); }

    private void TryRelease(Chan c)
    {
        bool ok;
        try { ok = writer.Release(c.D.Key); } catch (Exception) { ok = false; }
        if (ok)
        {
            c.State = c.C is null ? c.D.Blocked is null ? ChannelState.Firmware : ChannelState.Observe : ChannelState.Fault;
            (c.Asked, c.Written, c.Emergency, c.Stalled, c.StaleSince, c.StallSince, c.ConflictSince, c.ProbeAt) = (null, null, false, false, -1, -1, -1, -1);
            c.Shape.Reset();
            return;
        }
        if (c.State != ChannelState.Releasing || c.RetryAt == 0) Say(c, "devolucao", 2, "a placa não confirmou a devolução");
        c.State = ChannelState.Releasing; c.RetryAt = _now + 2000; c.Asked = c.D.MaxPct;
        try { if (writer.Set(c.D.Key, c.D.MaxPct, LeaseMs) == WriteOutcome.Done) c.Written = c.D.MaxPct; } catch (Exception) { /* tenta de novo em 2 s */ }
    }

    private void Fail(Chan c, string kind, string text) { Say(c, kind, 2, text); c.State = ChannelState.Releasing; c.RetryAt = 0; TryRelease(c); }

    public const int ProbeMs = 9000, ProbeGiveUpMs = 60_000; private const double ProbeStep = 35;
    /// <summary>
    /// Peça nunca conferida: ao assumir, segura uma velocidade, sobe um degrau e olha a rotação. Se ela não acompanha, o Lastro não está mandando de verdade, e a placa fica com a ventoinha.
    /// Nunca pede menos que a curva.
    /// </summary>
    /// <returns>A velocidade a pedir agora, ou nulo se a ventoinha foi devolvida.</returns>
    private double? Probe(Chan c, double want, double? turns, long now)
    {
        if (c.D.Proven || _answered.Contains(c.D.Key)) return want;
        if (c.Emergency) { Mute(c, $"esquentou antes de o Lastro confirmar que ela obedece. {With(c)}"); return null; }
        if (c.ProbeAt < 0) (c.ProbeAt, c.ProbePct, c.ProbeRpm) = (now, Math.Max(want, 40), null);
        var low = Math.Max(want, Math.Min(c.ProbePct, 100 - ProbeStep));
        c.Note = "Conferindo se ela obedece";
        if (c.ProbeRpm is not { } before)
        {
            if (now - c.ProbeAt < ProbeMs) return low;
            if (turns is not null && low <= 100 - ProbeStep + 1) { (c.ProbeRpm, c.ProbePct, c.ProbeAt) = (turns, low, now); return Math.Min(100, low + ProbeStep); }
            // Sem medidor respondendo ou já perto do máximo não dá para comparar
            if (turns is null && now - c.ProbeAt > ProbeGiveUpMs) { Mute(c, $"sem rotação não dá para confirmar que ela obedece. {With(c)}"); return null; }
            return low;
        }
        var high = Math.Max(want, Math.Min(100, c.ProbePct + ProbeStep));
        if (now - c.ProbeAt < ProbeMs) return high;
        if (turns is null) { if (now - c.ProbeAt > ProbeGiveUpMs) { Mute(c, $"o medidor de rotação parou no meio da conferência. {With(c)}"); return null; } return high; }
        if (turns - before < Math.Max(50, before * .06)) { Mute(c, $"o Lastro pediu mais velocidade e a rotação ficou em {turns:0} RPM. {With(c)}"); return null; }
        _answered.Add(c.D.Key); c.ProbeAt = -1;
        Say(c, "resposta", 0, $"obedece: foi de {before:0} para {turns:0} RPM"); c.Note = null;
        return want;
    }
    private static string With(Chan c) => SensorGroup.Laptop(c.D.Key) ? "Ficou com o notebook" : "Ficou com a placa-mãe";
    private void Mute(Chan c, string why) { _muted.Add(c.D.Key); c.C = null; Say(c, "resposta", 1, why); c.State = ChannelState.Releasing; c.RetryAt = 0; TryRelease(c); }

    /// <summary>Uma volta. Chamar no máximo a cada segundo e sempre com o tempo do PC.</summary>
    public void Tick(ThermalSnapshot s, long now, Func<FileSensor, Value> file)
    {
        var slept = _now > 0 && now - _now > 15_000;
        _now = now;
        foreach (var c in _chans.Values.Where(c => c.State == ChannelState.Releasing && now >= c.RetryAt))
            if (s.Controls.GetValueOrDefault(c.D.Key)?.Owner == ControlOwner.Other) YieldToOther(c, "Outro controlador está ativo");
            else TryRelease(c);
        if (slept)
            foreach (var c in _chans.Values.Where(c => c.Ours)) { TryRelease(c); if (c.State == ChannelState.Fault) { c.State = ChannelState.Armed; c.Good = 0; c.Note = "Conferindo os sensores depois de uma pausa"; } }
        if (s.Epoch != _epoch) return; // retrato de outro inventário

        Value Sensor(string key)
        {
            if (!_sensors.TryGetValue(key, out var d)) return Value.None("O sensor não existe mais");
            if (!s.Sensors.TryGetValue(key, out var r)) return Value.None("Sem leitura");
            // Placa de vídeo de notebook desligada para poupar bateria: está fria e não pede ventoinha
            if (r.Why == Quality.Asleep && d.Kind == SensorKind.Temperature && SensorGroup.Of(key) == "gpu" && now - r.AtMs is >= 0 and <= 10_000) return new(0);
            if (r is not { Value: { } v, Why: Quality.Good }) return Value.None(r.Why switch { Quality.Timeout => "O sensor não respondeu", Quality.Invalid => "O sensor deu um valor impossível", Quality.Asleep => "A peça está em repouso", _ => "Sem leitura" });
            return now < r.AtMs || now - r.AtMs > StaleIntervals * (long)Math.Max(d.CadenceMs, 1000) ? Value.None("Leitura fora do prazo") : new(Scale.Show(d.Kind, v));
        }

        var fresh = s.Seq != _seq; _seq = s.Seq;
        if (_runner is null) { Nodes = []; foreach (var c in _chans.Values.Where(c => c.State == ChannelState.Manual)) Step(c, new(c.C!.ManualPct), Sensor, s, now); return; }
        Nodes = _runner.Run(now, Sensor, file, (ch, y) =>
        {
            if (!_chans.TryGetValue(ch.Control, out var c) || c.C is null) return Value.None("Está no automático");
            if (c.State == ChannelState.Manual) y = new(c.C.ManualPct);
            if (c.State == ChannelState.Armed)
            {
                if (fresh) c.Good = y.V is null ? 0 : c.Good + 1;
                if (c.Good < GoodNeeded) { c.Note = y.Why ?? "Conferindo os sensores"; return Value.None("Ainda não está no comando"); }
                c.State = c.C.Mode == ChannelMode.Manual ? ChannelState.Manual : ChannelState.Curve;
                c.Shape.StartFrom(s.Controls.GetValueOrDefault(c.D.Key)?.DutyPct, now);
                Say(c, "assumiu", 0, c.State == ChannelState.Manual ? $"{c.C.ManualPct:0} % fixo" : "seguindo a curva");
            }
            if (!c.Ours) return Value.None(c.Note ?? "Sem comando");
            Step(c, y, Sensor, s, now);
            return c.Ours && c.Asked is { } a ? new(a) : Value.None(c.Note ?? "Sem comando");
        });
        // Manual ligado fora do perfil
        foreach (var c in _chans.Values.Where(c => c.State == ChannelState.Manual && _runner.Profile.Channels.All(x => x.Control != c.D.Key))) Step(c, new(c.C!.ManualPct), Sensor, s, now);
        foreach (var c in _chans.Values.Where(c => c.Ours)) if (c.StaleSince < 0 && !c.Emergency && !c.Stalled && c.ProbeAt < 0) c.Note = null;
    }

    private IEnumerable<string> Roots(string id)
    {
        var pending = new Stack<string>();
        var visited = new HashSet<string>();
        pending.Push(id);
        while (pending.TryPop(out var next))
        {
            if (!visited.Add(next)) continue;
            if (_runner?.Profile.Nodes.FirstOrDefault(n => n.Id == next) is { } node)
                foreach (var source in node.Sources) pending.Push(source);
            else if (next.StartsWith('@'))
            {
                if (_chans.TryGetValue(next[1..], out var c) && c.C?.Curve is { } upstream) pending.Push(upstream);
            }
            else if (_sensors.GetValueOrDefault(next)?.Kind == SensorKind.Temperature) yield return next;
        }
    }

    /// <summary>A memória da placa de vídeo trabalha mais quente que o resto por projeto.</summary>
    private static double Limit(string sensor, double limit) => sensor.StartsWith("lhm:/gpu-nvidia/", StringComparison.Ordinal) ? Math.Max(limit, 100) : limit;

    /// <summary>A placa de vídeo responde por si, e o resto do gabinete pelo processador e por ela.</summary>
    private string[] Own(Chan c)
    {
        var gpu = SensorGroup.Of(c.D.Key) == "gpu";
        return [.. _sensors.Values.Where(s => s.Kind == SensorKind.Temperature && SensorGroup.Of(s.Key) is var g && (g == "gpu" || !gpu && g == "cpu")).Select(s => s.Key)];
    }

    private void Step(Chan c, Value y, Func<string, Value> sensor, ThermalSnapshot s, long now)
    {
        var ch = c.C!;
        var read = s.Controls.GetValueOrDefault(c.D.Key);
        if (read is { Owner: ControlOwner.Other }) { YieldToOther(c, "Outro programa assumiu este controle"); return; }
        // O alarme sempre vê as fontes brutas, mesmo quando uma curva usa arquivo, ajuste ou média.
        var roots = ch.Mode == ChannelMode.Curve && ch.Curve is { } k ? Roots(k) : [];
        var chosen = ch.Guard ?? [];
        var guards = chosen.Concat(roots).Concat(Own(c)).Distinct();
        double worst = double.NegativeInfinity; var limit = ch.EmergencyC ?? 90;
        // Um sensor secundário que falha não derruba nada: quem decide isso é a curva. Mas a peça que esta ventoinha resfria precisa
        // de ao menos uma leitura viva, e sensor escolhido pela pessoa como proteção é obrigatório.
        var parts = roots.Select(SensorGroup.Of).Where(g => g is "cpu" or "gpu").Append(SensorGroup.Of(c.D.Key) == "gpu" ? "gpu" : "cpu").ToHashSet();
        var missingGuard = false; double shown = 0;
        foreach (var x in guards)
        {
            if (sensor(x).V is { } t) { var v = t - (Limit(x, limit) - limit); if (v > worst) (worst, shown) = (v, t); parts.Remove(SensorGroup.Of(x)); }
            else if (chosen.Contains(x)) missingGuard = true;
        }
        missingGuard |= parts.Count > 0;
        if (worst >= limit) { if (!c.Emergency) Say(c, "emergencia", 2, $"{shown:0} °C, limite de {limit + shown - worst:0}. Indo a 100 %"); (c.Emergency, c.HotUntil) = (true, now + 10_000); }
        else if (c.Emergency && worst > limit - 5) c.HotUntil = now + 10_000;
        else if (c.Emergency && double.IsFinite(worst) && now >= c.HotUntil) { c.Emergency = false; Say(c, "emergencia", 0, "a temperatura está abaixo do limiar"); c.Shape.StartFrom(c.D.MaxPct, now); }

        // Velocidade fixa também precisa de alguém olhando a temperatura. Sem nenhum sensor, é o mesmo que curva sem leitura
        if (missingGuard || double.IsNegativeInfinity(worst)) y = Value.None("Um sensor bruto de proteção não responde");
        if (read is not { Why: Quality.Good, Owner: ControlOwner.Firmware or ControlOwner.Lastro } || now - read.AtMs is < 0 or > 3000)
        {
            if (c.StaleSince < 0) c.StaleSince = now;
            c.Note = "A leitura do controlador não confirmou o estado";
            if (now - c.StaleSince >= LeaseMs) YieldToOther(c, "A leitura do controlador não confirmou o estado");
            return; // Não renova o empréstimo durante perda de retorno.
        }

        if (y.V is null && !c.Emergency)
        {
            // Segura o último comando por três leituras. Depois disso não adivinha: devolve
            if (c.StaleSince < 0) c.StaleSince = now;
            c.Note = y.Why ?? "Sem leitura";
            if (now - c.StaleSince > StaleIntervals * 1000L * 2) { Fail(c, "sensor", (y.Why ?? "sem leitura") + ". Voltou ao automático"); return; }
            if (c.Asked is { } held) Write(c, held, now);
            return;
        }
        c.StaleSince = -1;

        var pct = c.Shape.Next(ch, c.D, y.V ?? 100, c.Cal, now, c.Emergency);
        if (pct is not { } p) { Fail(c, "conta", "a curva em RPM precisa de calibração. Voltou ao automático"); return; }

        var rpm = ch.Tachometer(c.D);
        double? seen = rpm is not null && s.Sensors.GetValueOrDefault(rpm) is { Value: { } moving, Why: Quality.Good } meter && now - meter.AtMs is >= 0 and <= 3000 ? moving : null;
        if (Probe(c, p, seen, now) is not { } tried) return;
        p = tried;

        // Parada inesperada: manda girar e o medidor diz zero
        if (rpm is not null && s.Sensors.GetValueOrDefault(rpm) is { Value: { } turns, Why: Quality.Good } tach && now - tach.AtMs is >= 0 and <= 3000 && c.Written is { } w)
        {
            var need = Math.Max(c.D.MinPct, c.Cal?.StartPct ?? ch.StartPct);
            if (turns == 0 && w >= need && now - c.WroteSince > 5000) { if (c.StallSince < 0) c.StallSince = now; } else if (turns > 0) { if (c.Stalled) Say(c, "parada", 0, "voltou a girar"); (c.StallSince, c.Stalled) = (-1, false); }
            if (c.StallSince >= 0 && now - c.StallSince > 3000) { if (!c.Stalled) { c.Stalled = true; Say(c, "parada", 2, "não está girando. Indo a 100 %"); } p = c.D.MaxPct; }
        }

        // Outro programa mexeu: o que se lê não é o que se pediu
        if (read is { DutyPct: { } duty, Why: Quality.Good } && c.Written is { } asked && now - c.WroteSince > 4000 && Math.Abs(duty - asked) > 10)
        {
            if (c.ConflictSince < 0) c.ConflictSince = now;
            else if (now - c.ConflictSince > 6000) { Fail(c, "disputa", $"pedi {asked:0} % e a peça mostra {duty:0} %. Outro programa pode estar no comando. O Lastro saiu"); return; }
        }
        else c.ConflictSince = -1;
        Write(c, p, now);
    }

    private void Write(Chan c, double pct, long now)
    {
        c.Asked = pct;
        // Regravar mantém o empréstimo. Mudança pequena não vale uma escrita
        if (c.Written is { } w && Math.Abs(w - pct) < 0.5 && now - c.WroteAt < LeaseMs / 3) return;
        WriteOutcome r;
        try { r = writer.Set(c.D.Key, pct, LeaseMs); } catch (Exception) { r = WriteOutcome.Failed; }
        if (r == WriteOutcome.Done) { if (c.Written is not { } old || Math.Abs(old - pct) >= 3) c.WroteSince = now; (c.Written, c.WroteAt, c.Fails) = (pct, now, 0); return; }
        if (r == WriteOutcome.Rejected || ++c.Fails >= 3) Fail(c, "escrita", r == WriteOutcome.Rejected ? "o comando foi recusado. Voltou ao automático" : "a peça não aceitou o comando três vezes. Voltou ao automático");
    }
}
