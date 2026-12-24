namespace Lastro.Core;

/// <param name="InterruptMs">Desde a partida, com suspensão.</param>
/// <param name="UnbiasedMs">Desde a partida, sem suspensão.</param>
/// <param name="UtcMs">Hora civil. Só serve para dizer a que minuto pertence.</param>
public readonly record struct ClockStamp(long InterruptMs, long UnbiasedMs, long UtcMs);

public enum UseState { Input = 1, Present = 2, NoInput = 3, Locked = 4, NoSession = 5, AgentLost = 6 }

[Flags]
public enum SampleFlags { None = 0, Game = 1, Paused = 2, UncertainTime = 4, FullScreen = 8, Media = 16, DisplayOff = 32 }

/// <summary>Uma linha de `raw`. Contadores absolutos. Nulo é ausência, nunca zero.</summary>
public sealed record Sample
{
    public required ClockStamp Clock { get; init; }
    public int EpochId { get; init; }
    public UseState State { get; init; } = UseState.AgentLost;
    public SampleFlags Flags { get; init; }
    public long? FgAppId { get; init; }
    public long? CpuPwh { get; init; }
    public long? CpuSrc100ns { get; init; }
    public long? GpuMj { get; init; }
    public long? GpuMw { get; init; }
    public long? GpuC { get; init; }
    public long? GpuUtil { get; init; }
    public long? GpuFan { get; init; }
    public long? GpuPstate { get; init; }
    public long? GpuClkMhz { get; init; }
    public long? GpuThr { get; init; }
    public long? VramMib { get; init; }
    public long? SysIdle100ns { get; init; }
    public long? SysTotal100ns { get; init; }
    public long? RamMib { get; init; }
    public long? CommitMib { get; init; }
    public long? Nvme0C { get; init; }
    public long? Nvme1C { get; init; }
    public long? DiskRdB { get; init; }
    public long? DiskWrB { get; init; }
    public long? DiskBusyPm { get; init; }
    public long? DiskBusyId { get; init; }
    public long? RxB { get; init; }
    public long? TxB { get; init; }
    public long? LinkMbps { get; init; }
}

public readonly record struct BulkDelta(string Source, long FromMs, long ToMs, long Amount, bool LowerBound);
public readonly record struct SegmentStart(string Source, long FromMs, string Reason);
public sealed record EngineOutput(IReadOnlyList<MinuteRow> Minutes, IReadOnlyList<BulkDelta> Bulk, IReadOnlyList<SegmentStart> Segments);

/// <summary>
/// Transforma amostras em minutos. Usa só o que está em `raw`, por isso o mesmo código refaz os minutos depois de uma queda.
/// Regras em ANALYTICS_ENGINE.md e DATABASE_DESIGN.md, "Minuto".
/// </summary>
public sealed class MinuteEngine
{
    public const int CadenceMs = 2000;
    private const int GapMs = CadenceMs * 5 / 2;
    /// <summary>"Com alguém usando" dura até este tempo sem entrada. Ao virar "sem entrada", a espera é devolvida.</summary>
    public const int IdleAfterMs = 60_000;
    // Um minuto só fecha depois que a fonte mais lenta (10 s) passou por ele e que a espera de entrada pode ser devolvida
    private const double CpuMaxW = 400;

    private readonly CounterTracker _cpu = new(new(CadenceMs, CpuMaxW * 1000, 65_536_000)); // em mJ
    private readonly CounterTracker _gpu;
    private readonly CounterTracker _rx = new(new(CadenceMs, 25e9 / 8)), _tx = new(new(CadenceMs, 25e9 / 8));
    private readonly List<MinuteRow> _open = [];
    private readonly List<BulkDelta> _bulk = [];
    private readonly List<SegmentStart> _segments = [];
    private Sample? _prev;
    private long _prevCpuSrc, _inputFrom = -1;

    /// <param name="gpuMaxW">1,5 vezes o maior limite que a placa informa.</param>
    /// <param name="resumeAtMs">Fim do último minuto já gravado desta partida. Nada antes dele sai de novo.</param>
    /// <param name="idleAfterMs">Tempo sem entrada até ninguém estar usando.</param>
    public MinuteEngine(double gpuMaxW = 900, long resumeAtMs = 0, int idleAfterMs = IdleAfterMs) { Idle = idleAfterMs; _gpu = new(new(CadenceMs, gpuMaxW * 1000)); _resumeAt = resumeAtMs; }
    private readonly long _resumeAt;
    private int _idle, _hold;
    /// <summary>Vale daqui em diante. O que já fechou não muda.</summary>
    public int Idle { get => _idle; set => (_idle, _hold) = (value, 30_000 + value); }

    public static long PwhToMj(long pwh) => (long)((Int128)pwh * 36 / 10_000_000);

    public EngineOutput Add(Sample s)
    {
        var now = s.Clock.InterruptMs;
        var offset = s.Clock.UtcMs - now;
        if (_prev is not { } prev)
        {
            OpenSlot(now, offset, s.EpochId);
            if (_resumeAt > now) _open[^1].EndMs = _resumeAt; // trecho já gravado: existe só para a conta, e não sai
            else if (_resumeAt == 0) _open[^1].Flags |= 1;
            Counters(s, now, now);
            _prev = s;
            return Take(now);
        }

        var from = prev.Clock.InterruptMs;
        if (now <= from) throw new ArgumentOutOfRangeException(nameof(s), "O tempo do PC tem de crescer.");
        var awake = Math.Clamp(s.Clock.UnbiasedMs - prev.Clock.UnbiasedMs, 0, now - from);
        var slept = now - from - awake > 1000;
        if (!slept) awake = now - from;
        var gap = slept || now - from > GapMs;

        Extend(from, now, offset, s.EpochId);
        Split(from, now, awake, (m, part, len) =>
        {
            m.Add(Host.awake_ms, part);
            m.Add(Host.asleep_ms, len - part);
            m.Add(gap ? Host.agentlost_ms : StateColumn(s.State), part);
            if (s.Flags.HasFlag(SampleFlags.UncertainTime)) m.Flags |= 2;
            if (s.Flags.HasFlag(SampleFlags.Game)) m.Flags |= 4;
        });
        if (!gap && s.State is UseState.NoInput or UseState.Locked or UseState.NoSession)
            foreach (var (m, a, b) in Overlaps(from, now)) m.Away.Add((a, b));

        if (!gap && prev.State == UseState.Input && s.State == UseState.NoInput && _inputFrom >= 0)
            GiveBack(Math.Max(_inputFrom, now - _idle), from);
        _inputFrom = gap || s.State != UseState.Input ? -1 : _inputFrom < 0 ? from : _inputFrom;

        if (slept) Break(now, "resume");
        Counters(s, from, now);
        if (!gap) Load(prev, s, from, now);

        if (prev.EpochId != s.EpochId) { _open[^1].EndMs = now; OpenSlot(now, offset, s.EpochId); }
        _prev = s;
        return Take(now);
    }

    /// <summary>Reinício de driver, troca de dispositivo: a conta recomeça sem inventar delta.</summary>
    public void Break(long atMs, string reason, string? source = null)
    {
        foreach (var (name, t) in new[] { ("cpu", _cpu), ("gpu", _gpu), ("rx", _rx), ("tx", _tx) })
            if (source is null || source == name) { t.BreakSegment(); _segments.Add(new(name, atMs, reason)); }
    }

    /// <summary>Fecha tudo. Usado ao parar e ao refazer uma partida que morreu.</summary>
    public EngineOutput Flush()
    {
        if (_prev is { } p && _open.Count > 0)
        {
            _open[^1].EndMs = p.Clock.InterruptMs;
            _open[^1].Flags |= 1;
        }
        return Take(long.MaxValue);
    }

    private EngineOutput Take(long now)
    {
        var done = new List<MinuteRow>();
        while (_open.Count > 0 && (now == long.MaxValue || _open.Count > 1 && _open[0].EndMs + _hold <= now))
        {
            var m = _open[0];
            _open.RemoveAt(0);
            if (m.LenMs <= 0 || m.StartMs < _resumeAt) continue;
            m.Finish();
            done.Add(m);
        }
        var o = new EngineOutput(done, [.. _bulk], [.. _segments]);
        _bulk.Clear();
        _segments.Clear();
        return o;
    }

    private void OpenSlot(long at, long offset, int epoch) => _open.Add(new(at, at + offset, epoch) { EndMs = NextMinute(at, offset) });

    private static long NextMinute(long at, long offset)
    {
        var utc = at + offset;
        return at + 60_000 - ((utc % 60_000) + 60_000) % 60_000;
    }

    private void Extend(long from, long now, long offset, int epoch)
    {
        // A hora civil pode ter sido ajustada no meio: o minuto aberto termina onde a régua nova manda
        var last = _open[^1];
        if (last.EndMs != _resumeAt) last.EndMs = Math.Max(from, Math.Max(last.StartMs, Math.Min(last.EndMs, NextMinute(Math.Max(from, last.StartMs), offset))));
        while (_open[^1].EndMs <= now) OpenSlot(_open[^1].EndMs, offset, _prev!.EpochId);
        _ = epoch;
    }

    private IEnumerable<(MinuteRow M, long From, long To)> Overlaps(long from, long to)
    {
        for (var i = 0; i < _open.Count; i++)
        {
            long a = Math.Max(from, _open[i].StartMs), b = Math.Min(to, _open[i].EndMs);
            if (b > a) yield return (_open[i], a, b);
        }
    }

    private void Split(long from, long to, long amount, Action<MinuteRow, long, long> each)
    {
        var parts = Overlaps(from, to).ToArray();
        if (parts.Length == 0) return;
        var share = Apportion.ByWeight(amount, [.. parts.Select(p => p.To - p.From)]);
        for (var i = 0; i < parts.Length; i++) each(parts[i].M, share[i], parts[i].To - parts[i].From);
    }

    private void GiveBack(long from, long to)
    {
        foreach (var (m, a, b) in Overlaps(from, to))
        {
            var x = Math.Min(b - a, m[Host.input_ms] ?? 0);
            m.Add(Host.input_ms, -x);
            m.Add(Host.noinput_ms, x);
            m.Away.Add((a, b));
        }
    }

    private static Host StateColumn(UseState s) => s switch
    {
        UseState.Input => Host.input_ms, UseState.Present => Host.present_ms, UseState.NoInput => Host.noinput_ms,
        UseState.Locked => Host.locked_ms, UseState.NoSession => Host.nosession_ms, _ => Host.agentlost_ms,
    };

    private Sample? _gpuPrev;

    private void Counters(Sample s, long from, long now)
    {
        if (s.CpuPwh is { } pwh)
        {
            var d = Step("cpu", _cpu, now, PwhToMj(pwh), CadenceMs);
            if (d.Kind == DeltaKind.Normal)
            {
                var src = s.CpuSrc100ns is { } t && t > _prevCpuSrc && _prevCpuSrc > 0 ? (t - _prevCpuSrc) / 10_000.0 : d.ToMs - d.FromMs;
                var mw = (long)Math.Round(d.Amount * 1000.0 / src);
                Split(d.FromMs, now, d.Amount, (m, part, len) =>
                {
                    m.Add(Host.cpu_mj, part); m.Add(Host.cpu_cov_ms, len);
                    m.Min(Host.cpu_mw_min, mw); m.Max(Host.cpu_mw_max, mw); m.Max(Host.cpu_win_ms, now - d.FromMs);
                });
                Spans(d, m => m.CpuSpans);
            }
            _prevCpuSrc = s.CpuSrc100ns ?? 0;
        }
        if (s.GpuMj is { } mj)
        {
            // Em jogo a placa é lida a cada 5 ou 10 s. Nulo no meio é combinado, não é lacuna
            var d = Step("gpu", _gpu, now, mj, 10_000);
            if (d.Kind == DeltaKind.Normal) Gpu(s, d, now);
            _gpuPrev = s;
        }
        Net("rx", _rx, s.RxB, Host.rx_b, Host.rx_bps_max, now, true);
        Net("tx", _tx, s.TxB, Host.tx_b, Host.tx_bps_max, now, false);
        _ = from;
    }

    private void Gpu(Sample s, CounterDelta d, long now)
    {
        var len0 = now - d.FromMs;
        var mw = d.Amount * 1000 / len0;
        Split(d.FromMs, now, d.Amount, (m, part, len) =>
        {
            m.Add(Host.gpu_mj, part); m.Add(Host.gpu_cov_ms, len);
            m.Min(Host.gpu_mw_min, mw); m.Max(Host.gpu_mw_max, mw); m.Max(Host.gpu_win_ms, len0);
            if (s.GpuUtil is { } u) { m.Add(Host.gpu_busy_ms, len * u / 100); m.Max(Host.gpu_busy_pm_max, u * 10); }
            if (s.VramMib is { } v) m.Max(Host.vram_mib_max, v);
            if (s.GpuC is { } c) { m.Add(Host.gpu_c10_ms, c * 10 * len); m.Max(Host.gpu_c10_max, c * 10); }
            if (s.GpuFan is { } f) m.Add(Host.gpu_fan_pm_ms, f * 10 * len);
            if (s.GpuThr is { } r)
            {
                // S3 v2: parada, a placa também acusa "limite de potência" (16 W, uso 0). Só conta com uso de 50 % ou mais
                m.Add(Host.gpu_thr_power_ms, (r & 0x80) != 0 || (r & 0x04) != 0 && s.GpuUtil >= 50 ? len : 0);
                m.Add(Host.gpu_thr_thermal_ms, (r & 0x60) != 0 ? len : 0);
                m.Add(Host.gpu_thr_other_ms, (r & 0x108) != 0 ? len : 0);
            }
        });
        Spans(d, m => m.GpuSpans);
    }

    private void Spans(CounterDelta d, Func<MinuteRow, List<(long, long, long)>> list)
    {
        var o = Overlaps(d.FromMs, d.ToMs).ToArray();
        if (o.Length == 0) return;
        var share = Apportion.ByWeight(d.Amount, [.. o.Select(p => p.To - p.From)]);
        for (var i = 0; i < o.Length; i++) list(o[i].M).Add((o[i].From, o[i].To, share[i]));
    }

    private void Net(string name, CounterTracker t, long? value, Host sum, Host max, long now, bool coverage)
    {
        if (value is not { } v) return;
        var d = Step(name, t, now, v, CadenceMs);
        if (d.Kind != DeltaKind.Normal) return;
        var bps = d.Amount * 8000 / (now - d.FromMs);
        Split(d.FromMs, now, d.Amount, (m, part, len) => { m.Add(sum, part); m.Max(max, bps); if (coverage) m.Add(Host.net_cov_ms, len); });
    }

    private CounterDelta Step(string name, CounterTracker t, long now, long value, long cadence)
    {
        var d = t.Next(new(now, value), cadence);
        if (d.Kind == DeltaKind.Bulk) _bulk.Add(new(name, d.FromMs, d.ToMs, d.Amount, d.LowerBound));
        if (d.Kind is DeltaKind.Decrease or DeltaKind.Implausible) _segments.Add(new(name, now, d.Kind == DeltaKind.Decrease ? "decrease" : "implausible"));
        return d;
    }

    private void Load(Sample a, Sample b, long from, long now)
    {
        if (a.SysTotal100ns is not { } t0 || b.SysTotal100ns is not { } t1 || a.SysIdle100ns is not { } i0 || b.SysIdle100ns is not { } i1 || t1 <= t0 || i1 < i0) return;
        var busy = Math.Clamp(1 - (i1 - i0) / (double)(t1 - t0), 0, 1);
        foreach (var (m, x, y) in Overlaps(from, now))
        {
            var len = y - x;
            m.Add(Host.load_cov_ms, len);
            m.Add(Host.cpu_busy_ms, (long)Math.Round(busy * len));
            m.Max(Host.cpu_busy_pm_max, (long)Math.Round(busy * 1000));
            if (b.RamMib is { } r) { m.Add(Host.ram_mib_ms, r * len); m.Max(Host.ram_mib_max, r); }
            if (b.CommitMib is { } c) m.Max(Host.commit_mib_max, c);
        }
    }
}
