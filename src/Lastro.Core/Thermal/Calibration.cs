namespace Lastro.Core.Thermal;

public sealed record CalibrationBand(double FromPct, double ToPct);

/// <param name="Points">% e RPM, em ordem crescente e sem queda.</param>
/// <param name="StopPct">Menor comando em que a ventoinha se mantém girando. Nulo se o teste não chegou lá.</param>
/// <param name="StartPct">Menor comando que a tira do zero. Nulo se ela não pode parar.</param>
/// <param name="UpMs">Tempo até 90 % da subida de 30 a 100 %.</param>
public sealed record CalibrationResult(string Control, string Print, CurvePoint[] Points, double? StopPct, double? StartPct, double MaxRpm, int UpMs, int DownMs, int Format = 1, CalibrationBand[]? Unstable = null, string? RpmSensor = null)
{
    public bool Matches(ControlDescriptor control, string? paired) => Format >= 2 && RpmSensor is not null && RpmSensor == (paired ?? control.Rpm);

    /// <summary>% para um RPM pedido. Fora da tabela vale a ponta: acima do máximo, 100 %.</summary>
    public double PctFor(double rpm)
    {
        if (rpm <= 0) return 0;
        if (Points.Length == 0) return 100;
        if (rpm <= Points[0].Y) return Points[0].C;
        for (var i = 1; i < Points.Length; i++)
            if (rpm <= Points[i].Y) return Points[i].Y == Points[i - 1].Y ? Points[i].C : Points[i - 1].C + (Points[i].C - Points[i - 1].C) * (rpm - Points[i - 1].Y) / (Points[i].Y - Points[i - 1].Y);
        return 100;
    }

    /// <summary>Tacômetro treme. A menor correção que deixa a tabela sem queda: média dos vizinhos fora de ordem.</summary>
    public static CurvePoint[] Monotone(IEnumerable<CurvePoint> raw)
    {
        var l = new List<(double Sum, int N, List<double> C)>();
        foreach (var p in raw.OrderBy(p => p.C))
        {
            l.Add((p.Y, 1, [p.C]));
            while (l.Count > 1 && l[^2].Sum / l[^2].N > l[^1].Sum / l[^1].N) { var (a, b) = (l[^2], l[^1]); l.RemoveRange(l.Count - 2, 2); l.Add((a.Sum + b.Sum, a.N + b.N, [.. a.C, .. b.C])); }
        }
        return [.. l.SelectMany(g => g.C.Select(c => new CurvePoint(c, Math.Round(g.Sum / g.N))))];
    }
}

public enum CalibrationPhase { Waiting, Top, Down, Start, Rise, Done, Aborted }

/// <summary>
/// Descobre como a ventoinha responde. Um passo por volta, sem dormir: dá para cancelar a qualquer momento.
/// Quem cuida de processador ou bomba nunca vai abaixo do piso da peça. Temperatura alta cancela e devolve.
/// </summary>
public sealed class Calibrator(ControlDescriptor d, IControlWriter writer, long now, double stopC = 80, string? rpmSensor = null)
{
    private const int MaxMs = 8 * 60_000, SettleMs = 2500, StepLimitMs = 12_000;
    private readonly List<CurvePoint> _raw = [];
    private readonly List<CalibrationBand> _unstable = [];
    private readonly Queue<(long At, double Rpm)> _seen = new();
    private readonly long _begin = now;
    private long _stepAt = now, _wroteAt = long.MinValue / 2; private double _pct = 100, _max; private double? _stop, _start; private int _up, _down, _fails; private double _from, _goal;
    private long _lastRpm = -1;
    public CalibrationPhase Phase { get; private set; } = CalibrationPhase.Waiting;
    public string? Error { get; private set; }
    public string Control => d.Key;
    public CalibrationResult? Result { get; private set; }
    public bool Running => Phase is not (CalibrationPhase.Done or CalibrationPhase.Aborted);
    public double Progress => Phase switch { CalibrationPhase.Waiting => 0, CalibrationPhase.Top => .05, CalibrationPhase.Down => .1 + .6 * (100 - _pct) / 100, CalibrationPhase.Start => .75, CalibrationPhase.Rise => .9, _ => 1 };
    public string Step => Phase switch { CalibrationPhase.Waiting => "Preparando", CalibrationPhase.Top => "Medindo a velocidade máxima", CalibrationPhase.Down => $"Medindo a {_pct:0} %", CalibrationPhase.Start => $"Procurando a partida: {_pct:0} %", CalibrationPhase.Rise => "Medindo a resposta", CalibrationPhase.Done => "Pronto", _ => Error ?? "Cancelado" };

    private bool MayStop => d is { CanZero: true, Critical: false };
    private double Floor => MayStop ? d.MinPct : Math.Max(d.MinPct, 20);
    private bool _attempted;

    public void Cancel(string why = "Cancelado", bool allowFallback = true)
    {
        if (!Running) return;
        Error = why; Phase = CalibrationPhase.Aborted;
        Back(allowFallback);
    }
    private void Back(bool allowFallback = true)
    {
        if (!_attempted) return;
        bool ok; try { ok = writer.Release(d.Key); } catch (Exception) { ok = false; }
        if (ok) return;
        Error = (Error is null ? "" : Error + ". ") + "O firmware não confirmou que voltou a mandar";
        Phase = CalibrationPhase.Aborted; Result = null;
        try { if (allowFallback) writer.Set(d.Key, d.MaxPct, ControlEngine.LeaseMs); } catch (Exception) { /* A devolução continua sem confirmação. */ }
    }

    private bool Set(double pct, long at)
    {
        _attempted = true;
        WriteOutcome r; try { r = writer.Set(d.Key, pct, ControlEngine.LeaseMs); } catch (Exception) { r = WriteOutcome.Failed; }
        if (r == WriteOutcome.Done) { (_wroteAt, _fails) = (at, 0); return true; }
        if (r == WriteOutcome.Rejected || ++_fails >= 3) Cancel("A peça não aceitou o comando");
        return false;
    }
    private void Go(double pct, long at) { _pct = pct; _stepAt = at; _seen.Clear(); Set(pct, at); }

    /// <param name="rpm">Nulo quando o medidor não respondeu.</param>
    /// <param name="hottest">A maior temperatura de agora, entre processador e placa de vídeo. Nula quando não há.</param>
    public void Tick(long at, double? rpm, double? hottest, long? rpmAt = null)
    {
        if (!Running) return;
        if (hottest is not { } temp || !double.IsFinite(temp)) { Cancel("Sem leitura de temperatura não dá para calibrar com segurança"); return; }
        if (hottest >= stopC) { Cancel($"Chegou a {hottest:0} °C"); return; }
        if (at - _begin > MaxMs) { Cancel("Passou de 8 minutos"); return; }
        if (Phase == CalibrationPhase.Waiting)
        {
            if (d.Blocked is not null || d.MaxPct - Floor < 10) { Cancel("Não há faixa segura para calibrar"); return; }
            Phase = CalibrationPhase.Top; Go(d.MaxPct, at); return;
        }
        if (_wroteAt >= _begin && at - _wroteAt >= ControlEngine.LeaseMs) { Cancel("O empréstimo expirou"); return; }
        if (at - _wroteAt > ControlEngine.LeaseMs / 3 && !Set(_pct, at)) return;
        if (!Running) return;
        var stamp = rpmAt ?? at;
        if (rpm is >= 0 and < 30_000 && stamp > _lastRpm && stamp - _stepAt >= SettleMs)
        {
            _lastRpm = stamp;
            _seen.Enqueue((stamp, rpm.Value));
        }
        while (_seen.Count > 0 && at - _seen.Peek().At > 4000) _seen.Dequeue();
        if (Phase == CalibrationPhase.Rise) { Rise(at, rpm); return; }
        if (_seen.Count < 3)
        {
            if (at - _stepAt >= StepLimitMs) Cancel("O medidor de rotação não respondeu");
            return;
        }
        var sorted = _seen.Select(x => x.Rpm).Order().ToArray();
        var lo = sorted[0];
        var median = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
        var unstable = sorted[^1] - lo > Math.Max(25, median * .04);
        if (unstable && at - _stepAt < StepLimitMs) return;
        if (unstable)
        {
            _unstable.Add(new(Math.Max(Floor, _pct - 2.5), Math.Min(d.MaxPct, _pct + 2.5)));
            if (Phase != CalibrationPhase.Down || !MayStop && lo <= 0)
            {
                Cancel("A rotação oscilou fora da faixa estável");
                return;
            }
            if (_pct <= Floor) { BeginRise(at); return; }
            Go(Math.Max(Floor, _pct - 5), at);
            return;
        }

        switch (Phase)
        {
            case CalibrationPhase.Top:
                if (median < 60) { Cancel("No patamar máximo a rotação é baixa demais. Confira o pareamento"); return; }
                _max = median; _raw.Add(new(_pct, median)); Phase = CalibrationPhase.Down; Go(Math.Max(Floor, _pct - 10), at);
                break;
            case CalibrationPhase.Down:
                if (lo <= 0)
                {
                    if (!MayStop) { Cancel($"A ventoinha parou a {_pct:0} %, e ela não pode parar"); return; }
                    _stop = _raw.Min(p => p.C); Phase = CalibrationPhase.Start; Go(Math.Max(1, _pct), at);
                    break;
                }
                _raw.Add(new(_pct, median));
                var next = Math.Max(Floor, _pct - (_pct > 40 ? 10 : 5));
                if (next < _pct && next > 0) Go(next, at); else BeginRise(at);
                break;
            case CalibrationPhase.Start:
                if (lo > 0) { _start = _pct; BeginRise(at); }
                else if (_pct >= d.MaxPct) Cancel("A ventoinha não voltou a girar");
                else Go(Math.Min(d.MaxPct, _pct + 5), at);
                break;
        }
    }

    private void BeginRise(long at)
    {
        Phase = CalibrationPhase.Rise; _from = _raw.MinBy(p => p.C)!.Y; _goal = 1;
        Go(Math.Max(Math.Max(Floor, _start ?? 0), _raw.Min(p => p.C)), at); _up = -1; _down = -1;
    }
    private void Rise(long at, double? rpm)
    {
        // Primeiro assenta no mínimo, depois 100 %, depois volta
        if (_goal == 1) { if (at - _stepAt >= 4000) { _goal = 2; Go(d.MaxPct, at); } return; }
        if (rpm is not (>= 0 and < 30_000))
        {
            if (at - _stepAt >= StepLimitMs) Cancel("O medidor de rotação não respondeu");
            return;
        }
        var r = rpm.Value;
        if (_goal == 2)
        {
            if (r < _from + (_max - _from) * .9 && at - _stepAt < StepLimitMs) return;
            _up = r < _from + (_max - _from) * .9 ? -1 : (int)(at - _stepAt); _goal = 3; Go(Math.Max(Math.Max(Floor, _start ?? 0), _raw.Min(p => p.C)), at);
            return;
        }
        if (r > _max - (_max - _from) * .9 && at - _stepAt < StepLimitMs) return;
        _down = r > _max - (_max - _from) * .9 ? -1 : (int)(at - _stepAt);
        if (_raw.Count < 2) { Cancel("Não houve dois patamares estáveis para montar a tabela"); return; }
        Result = new(d.Key, d.Print, CalibrationResult.Monotone(_raw), _stop, _start, Math.Round(_max), _up, _down, 2, [.. _unstable.OrderBy(s => s.FromPct)], rpmSensor ?? d.Rpm);
        Phase = CalibrationPhase.Done;
        Back();
    }
}
