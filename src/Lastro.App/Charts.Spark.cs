using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lastro.Contracts;
using Lastro.Core;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Os últimos 10 minutos de cada leitura, na memória da janela. O começo vem do histórico; o resto, da mesma leitura que já alimenta os números, sem pedido a mais ao gravador.</summary>
internal static class Trails
{
    public const long Span = 600_000;
    /// <summary>Acima disso entre dois pontos, a linha se interrompe: ali não houve leitura.</summary>
    public const long Break = 25_000;
    private static readonly Dictionary<string, List<(long T, float V)>> _all = [];
    private static long _last;
    public static readonly IReadOnlyList<(long T, float V)> None = [];
    public static IReadOnlyList<(long T, float V)> Of(string key) => _all.GetValueOrDefault(key) ?? None;
    public static string Key(SensorRow s) => "s" + s.Id;
    /// <summary>A mais rápida das ventoinhas em cada instante.</summary>
    public const string Fans = "fans";
    public static bool Fresh(long now) => now - _last < Break;

    private static void Add(string key, long t, double? v)
    {
        if (!_all.TryGetValue(key, out var l)) _all[key] = l = [];
        if (l.Count > 0 && t <= l[^1].T) return;
        l.Add((t, v is { } x && double.IsFinite(x) ? (float)x : float.NaN));
        var old = l.FindIndex(p => p.T >= t - Span - Break); if (old > 0) l.RemoveRange(0, old);
    }
    public static void Add(LiveReply l)
    {
        _last = l.UtcMs;
        foreach (var (k, v) in new[] { ("cpu", l.CpuPct), ("gpu", l.GpuPct), ("ram", l.RamMib / 1024.0), ("rx", l.RxMbit), ("tx", l.TxMbit), ("disk", l.DiskReadMb is { } r && l.DiskWriteMb is { } w ? r + w : null) }) Add(k, l.UtcMs, v);
    }
    private static bool Wanted(SensorRow s) => s is { Present: true, Hidden: false, Kind: SensorKind.Temperature or SensorKind.Rpm };
    public static void Add(ThermalLive h)
    {
        foreach (var s in h.Sensors.Where(Wanted)) Add(Key(s), h.UtcMs, s.Value);
        Add(Fans, h.UtcMs, h.Sensors.Where(s => Wanted(s) && s.Kind == SensorKind.Rpm).Max(s => s.Value));
    }

    /// <summary>Os 10 minutos antes de agora, do histórico. Pedido uma vez ao abrir, e de novo só depois de uma pausa.</summary>
    public static async Task Seed(PipeClient p, ThermalLive? h)
    {
        const int step = 10; var from = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Span) / 10_000 * 10_000; const int n = (int)(Span / 1000 / step);
        var s = await p.SeriesAsync(new(from, step, n));
        var ids = (h?.Sensors ?? []).Where(Wanted).ToArray();
        var t = ids.Length > 0 ? await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([.. ids.Select(x => x.Id)], from, step, n)) : null;
        _all.Clear();
        void Put(string key, float[] v, long at0, int each) { for (var i = 0; i < v.Length; i++) if (float.IsFinite(v[i])) Add(key, at0 + (i * 2L + 1) * each * 500, v[i]); }
        Put("cpu", s.CpuPct, s.FromUtcMs, s.StepS); Put("gpu", s.GpuPct, s.FromUtcMs, s.StepS); Put("ram", s.RamGb, s.FromUtcMs, s.StepS); Put("rx", s.Rx, s.FromUtcMs, s.StepS); Put("tx", s.Tx, s.FromUtcMs, s.StepS);
        Put("disk", [.. s.DiskReadMb.Zip(s.DiskWriteMb, (a, b) => a + b)], s.FromUtcMs, s.StepS);
        if (t is null) return;
        var fans = new float[n]; Array.Fill(fans, float.NaN);
        foreach (var l in t.Lines)
        {
            if (ids.FirstOrDefault(x => x.Id == l.Id) is not { } who) continue;
            var v = SensorLine.Unpack(l.Mean); Put(Key(who), v, t.FromUtcMs, t.StepS);
            if (who.Kind == SensorKind.Rpm) for (var i = 0; i < Math.Min(n, v.Length); i++) if (float.IsFinite(v[i]) && !(fans[i] >= v[i])) fans[i] = v[i];
        }
        Put(Fans, fans, t.FromUtcMs, t.StepS);
    }
}

/// <summary>Gráfico pequeno, de uma área só, na cor dela. Sem eixo: o número grande ao lado diz o agora, e o mouse diz o resto.</summary>
internal sealed class Spark : Drawn
{
    private readonly string _ink; private readonly Func<double, string> _say;
    private IReadOnlyList<(long T, float V)> _a = [], _b = [];
    private long _from, _to, _gap; private bool _bars, _live; private double _at = -1;
    /// <summary>Topo e base fixos. Sem topo, vale o maior valor à vista, nunca abaixo de <see cref="Least"/>.</summary>
    public double? Max { get; init; }
    public double Min { get; init; }
    public double Least { get; init; } = 1;
    /// <summary>Linha tracejada de referência, com o nome dela.</summary>
    public (double V, string Name)? Mark { get; init; }
    /// <summary>Cor e nome da segunda linha.</summary>
    public string? Ink2 { get; init; }
    public string NameA { get; init; } = "";
    public string NameB { get; init; } = "";

    private readonly TranslateTransform _slide = new(); private readonly ScaleTransform _rise = new(); private double _peak = 1;
    private static readonly DependencyProperty TopProperty = DependencyProperty.Register(nameof(Top), typeof(double), typeof(Spark), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private double Top { get => (double)GetValue(TopProperty); set => SetValue(TopProperty, value); }
    private static DoubleAnimation Ease(double from, double to, int ms, FillBehavior end = FillBehavior.Stop) { var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = end }; Timeline.SetDesiredFrameRate(a, 30); return a; }

    public Spark(string name, string ink, Func<double, string> say, double height = 64)
    {
        (_ink, _say, Height, ClipToBounds) = (ink, say, height, true);
        AutomationProperties.SetName(this, name);
    }
    protected override HitTestResult HitTestCore(PointHitTestParameters h) => new PointHitTestResult(this, h.HitPoint);
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    /// <summary>Os últimos 10 minutos. A borda direita é agora.</summary>
    public void Now(string key, string? second = null)
    {
        (_a, _b, _bars, _live, _gap) = (Trails.Of(key), second is null ? [] : Trails.Of(second), false, true, Trails.Break);
        var end = Math.Max(_a.Count > 0 ? _a[^1].T : 0, _b.Count > 0 ? _b[^1].T : 0);
        if (end == 0) end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Draw(end - Trails.Span, end);
    }
    /// <summary>Uma curva do período.</summary>
    public void Curve(long from, int stepS, float[] v)
    {
        var l = new List<(long, float)>(v.Length); for (var i = 0; i < v.Length; i++) l.Add((from + (i * 2L + 1) * stepS * 500, v[i]));
        (_a, _b, _bars, _live, _gap) = (l, [], false, false, stepS * 2500L);
        Draw(from, from + v.Length * stepS * 1000L);
    }
    /// <summary>Minutos de uso em cada fatia do período.</summary>
    public void Use(SeriesReply s)
    {
        var each = Math.Max(1, (int)Math.Ceiling(s.N / 24.0)); var l = new List<(long, float)>();
        for (var i = 0; i < s.N; i += each) { var used = 0; for (var j = i; j < Math.Min(s.N, i + each); j++) if (s.Use[j] == 1) used++; l.Add((s.FromUtcMs + (i + each / 2) * s.StepS * 1000L, used * s.StepS / 60f)); }
        (_a, _b, _bars, _live, _gap) = (l, [], true, false, 0);
        Draw(s.FromUtcMs, s.FromUtcMs + s.N * s.StepS * 1000L);
    }
    private void Draw(long from, long to)
    {
        // A borda anda e a escala muda aos poucos, sem salto. Os valores são sempre os lidos
        var step = _to > 0 ? (double)(to - _to) / Math.Max(1, to - from) * ActualWidth : 0; var fresh = Math.Abs((to - from) - (_to - _from)) > 1000 || Math.Abs(step) > ActualWidth / 10; (_from, _to) = (from, Math.Max(from + 1, to));
        if (fresh) Rise(_rise); else if (_live && step > .2 && Moving.On && IsVisible) _slide.BeginAnimation(TranslateTransform.XProperty, Ease(step, 0, 900));
        var now = Math.Max(Least, _a.Concat(_b).Where(p => p.T >= _from && float.IsFinite(p.V)).Select(p => (double)p.V).DefaultIfEmpty(0).Max() * 1.12);
        // Subiu: a escala abre na hora, para o pico nunca sair cortado. Desceu: fecha devagar
        if (Max is null && _live && !fresh && now < _peak * .98 && Moving.On && IsVisible) BeginAnimation(TopProperty, Ease(Top, now, 700, FillBehavior.HoldEnd)); else if (Max is null && _live && Math.Abs(now - _peak) > 1e-9) { BeginAnimation(TopProperty, null); Top = now; }
        _peak = now;
        var seen = _a.Where(p => p.T >= _from && float.IsFinite(p.V)).Select(p => p.V).ToArray();
        AutomationProperties.SetHelpText(this, seen.Length == 0 ? "Sem leitura" : $"{(_live ? "Últimos 10 minutos" : "Período")}: de {_say(seen.Min())} a {_say(seen.Max())}");
        InvalidateVisual();
    }

    private double X(long t) => (double)(t - _from) / (_to - _from) * (ActualWidth - (_live ? 5 : 0));
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 20 || h < 16) return;
        double top = Max ?? (_live ? Top : _peak), foot = h - 1;
        double Y(double v) => foot - Math.Clamp((v - Min) / (top - Min), 0, 1) * (foot - 4);
        H(dc, B("Rule"), foot, 0, w);
        if (!_a.Any(p => p.T >= _from && float.IsFinite(p.V))) { var none = T("Sem leitura"); dc.DrawText(none, new(0, Math.Max(0, h - none.Height - 6))); return; }
        if (Mark is { } m && m.V < top && m.V > Min)
        {
            var pen = new Pen(B("Ctl"), 1) { DashStyle = new([3, 4], 0) }; var y = Math.Round(Y(m.V)) + .5; dc.DrawLine(pen, new(0, y), new(w, y));
            var t = T(m.Name, "Ink2", 11); if (_at < 0 && h >= 50) dc.DrawText(t, new(0, y + 2));
        }
        dc.PushTransform(_slide); dc.PushTransform(_rise); _rise.CenterY = foot;
        if (_bars)
        {
            var bar = Fade(_ink, 1, 4, foot, .45);
            double one = w / _a.Count, gap = Math.Min(3, one * .25);
            for (var i = 0; i < _a.Count; i++) if (_a[i].V > 0) { var y = Math.Min(foot - 2, Y(_a[i].V)); var r = Math.Min(4, (one - gap) / 2); dc.DrawRoundedRectangle(bar, null, new(i * one, y, Math.Max(1, one - gap), foot - y), r, r); }
        }
        else
        {
            if (Ink2 is { } two) Flow(dc, Runs(_b, Y), two, .12, 2, foot, 1.6);
            Flow(dc, Runs(_a, Y), _ink, .42, 2, foot);
            if (_live && _a[^1] is var last && float.IsFinite(last.V)) { Point tipAt = new(X(last.T), Y(last.V)); dc.PushOpacity(.22); dc.DrawEllipse(B(_ink), null, tipAt, 7, 7); dc.Pop(); dc.DrawEllipse(B(_ink), null, new(X(last.T), Y(last.V)), 3.5, 3.5); }
        }
        dc.Pop(); dc.Pop();
        if (_at < 0) return;
        var when = _from + (long)(_at / w * (_to - _from)); var p = _a.Where(q => float.IsFinite(q.V)).MinBy(q => Math.Abs(q.T - when)); if (p.T == 0) return;
        var ago = (_to - p.T) / 1000; var time = _live ? ago < 5 ? "agora" : ago < 60 ? $"há {ago} s" : $"há {ago / 60} min" : Time.Local(p.T).ToString(_to - _from > 2 * 86_400_000L ? Time.F("d MMM, HH:mm") : "HH:mm", Time.Pt);
        var words = NameA + _say(p.V);
        if (Ink2 is not null && _b.Where(q => float.IsFinite(q.V)).DefaultIfEmpty().MinBy(q => Math.Abs(q.T - when)) is { T: > 0 } q2) words += ", " + NameB + _say(q2.V);
        if (Math.Abs(p.T - when) > Math.Max(_gap, (_to - _from) / 24)) return;
        var x = X(p.T); if (!_bars) { V(dc, B("Ctl"), x, 0, foot); dc.DrawEllipse(B("Plot"), null, new(x, Y(p.V)), 5, 5); dc.DrawEllipse(B(_ink), null, new(x, Y(p.V)), 3.5, 3.5); }
        var tip = T($"{words} · {time}", "Ink"); tip.MaxTextWidth = Math.Max(40, w - 16); var bx = Math.Clamp(x + 8, 0, Math.Max(0, w - tip.Width - 12)); if (x + 20 + tip.Width > w) bx = Math.Max(0, x - tip.Width - 20);
        dc.DrawRoundedRectangle(B("Back"), new Pen(B("Ctl"), 1), new(Math.Round(bx) + .5, .5, Math.Round(tip.Width) + 12, Math.Round(tip.Height) + 4), 4, 4); dc.DrawText(tip, new(Math.Round(bx) + 6.5, 2.5));
    }
    private IEnumerable<Knot[]> Runs(IReadOnlyList<(long T, float V)> l, Func<double, double> y)
    {
        var run = new List<(double, double)>(); var was = 0L;
        foreach (var p in l)
        {
            if (p.T < _from) continue; var cut = !float.IsFinite(p.V) || run.Count > 0 && p.T - was > _gap;
            if (cut && run.Count > 0) { yield return Smooth.Group(run, 5); run.Clear(); }
            if (float.IsFinite(p.V)) { run.Add((X(p.T), y(p.V))); was = p.T; }
        }
        if (run.Count > 0) yield return Smooth.Group(run, 5);
    }
    /// <summary>Mostra a dica num ponto, de 0 a 1. Só para a captura de conferência.</summary>
    internal void Peek(double part) { _at = part * ActualWidth; InvalidateVisual(); }
    protected override void OnMouseMove(MouseEventArgs e) { _at = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _at = -1; InvalidateVisual(); }
}
