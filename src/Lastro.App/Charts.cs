using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lastro.Contracts;
using Lastro.Core;

namespace Lastro.App;

/// <param name="Ink">Chave da cor no tema.</param>
/// <param name="Area">Preenche até a base, com cor lisa e fraca.</param>
/// <param name="Also">Segundo valor do mesmo ponto, só na dica.</param>
internal sealed record Line(string Name, string Ink, float[] V, bool Faint = false, bool Area = false, float[]? Also = null, string AlsoName = "");

/// <summary>Base dos desenhos: texto, cores do tema e traço no pixel exato.</summary>
internal abstract class Drawn : FrameworkElement
{
    protected void Announce(string status)
    {
        AutomationProperties.SetItemStatus(this, status);
        UIElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, status, "leitura");
    }
    protected static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    protected static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    protected static Brush B(string key) => (Brush)Application.Current.Resources[key];
    protected FormattedText T(string s, string ink = "Ink2", double size = 12, bool bold = false) => new(Lang.Show(s), Time.Pt, FlowDirection.LeftToRight, bold ? Bold : Face, size, B(ink), VisualTreeHelper.GetDpi(this).PixelsPerDip);
    protected static void H(DrawingContext dc, Brush b, double y, double x0, double x1) => dc.DrawRectangle(b, null, new(x0, Math.Round(y), Math.Max(0, x1 - x0), 1));
    protected static void V(DrawingContext dc, Brush b, double x, double y0, double y1, double w = 1) => dc.DrawRectangle(b, null, new(Math.Round(x), y0, w, Math.Max(0, y1 - y0)));

    /// <summary>A cor da área, forte em cima e sumindo na base.</summary>
    protected static Brush Fade(string ink, double top, double y0, double y1, double foot = .02)
    {
        var c = ((SolidColorBrush)B(ink)).Color; if (!Theme.Dark) top *= .8; var b = new LinearGradientBrush(Color.FromArgb((byte)(top * 255), c.R, c.G, c.B), Color.FromArgb((byte)(foot * 255), c.R, c.G, c.B), new Point(0, y0), new(0, y1)) { MappingMode = BrushMappingMode.Absolute }; b.Freeze(); return b;
    }
    /// <summary>
    /// O traço de todos os gráficos: curva que passa pelas leituras sem ultrapassá-las, com a cor descendo até a base.
    /// Quando há mais leituras que pontos na tela, a faixa clara em volta vai da menor à maior de cada grupo.
    /// </summary>
    protected static void Flow(DrawingContext dc, IEnumerable<Knot[]> runs, string ink, double fill, double head, double foot, double thick = 2)
    {
        StreamGeometry line = new(), area = new(), band = new(); var wide = false; var high = foot;
        using (var g = line.Open()) using (var a = area.Open()) using (var e = band.Open())
            foreach (var k in runs)
            {
                if (k.Length == 0) continue; foreach (var q in k) high = Math.Min(high, Math.Min(q.Y, q.Low));
                Point first = new(k[0].X, k[0].Y); g.BeginFigure(first, false, false);
                if (k.Length == 1) { g.LineTo(new(first.X + 1.5, first.Y), true, false); continue; } // leitura isolada também aparece
                double[] x = [.. k.Select(q => q.X)], y = [.. k.Select(q => q.Y)]; var to = Bend(x, y); g.PolyBezierTo(to, true, true);
                if (fill > 0) { a.BeginFigure(new(first.X, foot), true, true); a.LineTo(first, false, false); a.PolyBezierTo(to, false, true); a.LineTo(new(x[^1], foot), false, false); }
                if (k.All(q => Math.Abs(q.High - q.Low) < 3)) continue; wide = true;
                double[] back = [.. x.Reverse().Select(v => -v)], low = [.. k.Select(q => q.Low)], up = [.. k.Reverse().Select(q => q.High)];
                e.BeginFigure(new(x[0], low[0]), true, true); e.PolyBezierTo(Bend(x, low), false, true); e.LineTo(new(x[^1], up[0]), false, true); e.PolyBezierTo([.. Bend(back, up).Select(p => new Point(-p.X, p.Y))], false, true);
            }
        line.Freeze(); area.Freeze(); band.Freeze();
        if (fill > 0) dc.DrawGeometry(Fade(ink, fill, Math.Max(head, high), foot), null, area);
        if (wide && thick > 1) { var c = ((SolidColorBrush)B(ink)).Color; var soft = new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)); soft.Freeze(); dc.DrawGeometry(soft, null, band); }
        dc.DrawGeometry(null, new Pen(B(ink), thick) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
    }
    private static Point[] Bend(double[] x, double[] y)
    {
        var m = Smooth.Slopes(x, y); var to = new Point[(x.Length - 1) * 3];
        for (var i = 0; i < x.Length - 1; i++) { var h = (x[i + 1] - x[i]) / 3; (to[i * 3], to[i * 3 + 1], to[i * 3 + 2]) = (new(x[i] + h, y[i] + m[i] * h), new(x[i + 1] - h, y[i + 1] - m[i + 1] * h), new(x[i + 1], y[i + 1])); }
        return to;
    }
    /// <summary>Entrada: o desenho sobe da base uma vez. Quem anima é a composição do Windows, sem redesenhar.</summary>
    protected void Rise(ScaleTransform s)
    {
        if (!Moving.On || !IsVisible) return;
        s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.0, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    protected static IEnumerable<(DateTime At, string Text)> Ticks(long from, long to, double width)
    {
        DateTime a = Time.Local(from), b = Time.Local(to);
        var seconds = (to - from) / 1000.0;
        var most = Math.Max(2, width / 84);
        int[] steps = [60, 120, 300, 600, 1800, 3600, 7200, 14_400, 21_600, 43_200];
        if (steps.FirstOrDefault(s => seconds / s <= most) is > 0 and var step && seconds <= 2.5 * 86_400)
        {
            for (var t = a.Date; t <= b; t = t.AddSeconds(step)) if (t >= a) yield return (t, t.TimeOfDay == default && t != a ? t.ToString(Time.F("d MMM"), Time.Pt) : t.ToString("HH:mm"));
            yield break;
        }
        var days = seconds / 86_400;
        if (days <= 100)
        {
            var d = new[] { 1, 2, 5, 7, 14 }.First(x => days / x <= most || x == 14);
            for (var t = a.Date; t <= b; t = t.AddDays(d)) if (t >= a) yield return (t, t.ToString(days <= 8 ? Time.F("ddd d") : Time.F("d MMM"), Time.Pt));
            yield break;
        }
        var m = new[] { 1, 2, 3, 6, 12 }.First(x => days / 30.4 / x <= most || x == 12);
        for (var t = new DateTime(a.Year, 1, 1); t <= b; t = t.AddMonths(m)) if (t >= a) yield return (t, t.ToString(t.Month == 1 ? "yyyy" : "MMM", Time.Pt));
    }
}

/// <summary>Linha no tempo, com lacunas visíveis. Arrastar escolhe um trecho, e a página inteira passa a falar dele.</summary>
internal sealed class TimeChart : Drawn
{
    private long _from, _to;
    private Line[] _lines = [];
    private byte[] _ground = [];
    private double[] _events = [];
    private readonly DrawingVisual _hover = new();
    private double _cursor = -1, _down = -1, _anchor = -1;
    private double _max = 1, _min; private readonly ScaleTransform _rise = new();

    public string Unit { get; set; } = "W";
    /// <summary>Faixa baixa sem eixo, usada em pilha na tela de Saúde.</summary>
    public bool Lane { get; init; }
    public bool ShowTimes { get; init; } = true;
    public double? FixedMax { get; init; }
    /// <summary>O eixo acompanha os valores em vez de partir do zero. Para temperatura, em que zero não é ausência de calor.</summary>
    public bool Fit { get; init; }
    /// <summary>Outro gráfico do mesmo período: o cursor anda nos dois.</summary>
    public TimeChart[] Twins { get; set; } = [];
    public (long From, long To)? Selection { get; set; }
    public long? Moment { get; set; }
    public event Action<(long From, long To)?>? Selected;

    /// <summary>Escolhendo um trecho pelo teclado.</summary>
    public bool Marking => _anchor >= 0;
    /// <summary>No meio de uma escolha: dados novos não podem apagar o trecho.</summary>
    public bool Busy => _down >= 0 || Marking;

    public TimeChart() { AddVisualChild(_hover); ClipToBounds = true; Focusable = true; MinHeight = 40; FocusVisualStyle = null; }
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int i) => _hover;
    protected override HitTestResult HitTestCore(PointHitTestParameters h) => new PointHitTestResult(this, h.HitPoint);
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    private double L => Lane ? 0 : 44;
    private double Bottom => ActualHeight - (ShowTimes ? 24 : 1);
    private double W => Math.Max(1, ActualWidth - L - 1);
    private double X(double ms) => L + (ms - _from) / (_to - _from) * W;
    private long At(double x) => _from + (long)(Math.Clamp((x - L) / W, 0, 1) * (_to - _from));

    public void Show(long from, long to, byte[] ground, double[] events, params Line[] lines)
    {
        // Período novo: a curva sobe da base. Atualização do mesmo período não repete a entrada
        if (Math.Abs(from - _from) > (to - from) / 10 || Math.Abs((to - from) - (_to - _from)) > (to - from) / 10) Rise(_rise);
        (_from, _to, _ground, _events, _lines) = (from, Math.Max(from + 1, to), ground, events, lines);
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        if (Fit || FixedMax is null)
            foreach (var line in lines)
                foreach (var value in line.V)
                {
                    if (!float.IsFinite(value)) continue;
                    if (value > high) high = value;
                    if (value < low) low = value;
                }
        var top = FixedMax ?? (float.IsFinite(high) ? high : 0);
        _max = FixedMax ?? Nice(top * 1.04) * 4;
        _min = 0;
        if (Fit && float.IsFinite(low))
        {
            var step = new[] { 2.5, 5, 10, 20, 25, 50 }.First(s => Math.Floor(low / s) * s + 4 * s >= top || s == 50);
            (_min, _max) = (Math.Floor(low / step) * step, Math.Floor(low / step) * step + 4 * step);
        }
        InvalidateVisual();
        DrawHover();
    }

    private static double Nice(double max)
    {
        if (max <= 0) return 1;
        var raw = max / 4;
        var p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        return new[] { 1, 2, 2.5, 4, 5, 8, 10 }.First(m => m * p >= raw * .9999) * p;
    }

    private double Y(double v) => Bottom - Math.Clamp((v - _min) / (_max - _min), 0, 1) * (Bottom - 4);

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 60 || _to == 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        Brush rule = B("Rule"), gap = B("Back"), tick = B("Ctl");

        // Lacunas antes da grade, para a grade não sumir embaixo delas
        var n = _ground.Length;
        var notes = new List<(FormattedText, Point)>();
        static bool Hole(byte g) => (GroundKind)g is GroundKind.Off or GroundKind.Void or GroundKind.Lost;
        for (int i = 0, a = 0; i <= n && n > 0; i++)
        {
            if (i < n && _ground[i] == _ground[a]) continue;
            if (Hole(_ground[a]))
            {
                double x0 = L + (double)a / n * W, x1 = L + (double)i / n * W;
                dc.DrawRectangle(gap, null, new(x0, 4, Math.Max(1.5, x1 - x0), Bottom - 4));
                if ((GroundKind)_ground[a] != GroundKind.Off && x1 - x0 > 5)
                    for (var y = 6.0; y < Bottom; y += 7) { dc.DrawRectangle(tick, null, new(x0, y, 4, 1)); dc.DrawRectangle(tick, null, new(x1 - 4, y, 4, 1)); }
                if (!Lane && x1 - x0 > 24 &&
                    T((GroundKind)_ground[a] == GroundKind.Off ? "desligado" : "sem leitura") is var t &&
                    x1 - x0 >= t.Width + 24 && Bottom >= t.Height + 8)
                {
                    Point p = new((x0 + x1 - t.Width) / 2, (Bottom - t.Height) / 2);
                    notes.Add((t, p));
                }
            }
            a = i;
        }

        if (Lane) { H(dc, rule, 3, 0, ActualWidth); H(dc, rule, Bottom, 0, ActualWidth); }
        else
        {
            for (var i = 0; i <= 4; i += Bottom < 80 ? 2 : 1)
            {
                var v = _min + (_max - _min) * i / 4;
                H(dc, rule, Y(v), L, L + W);
                var t = T(v.ToString(_max < 4 ? "0.##" : _max < 40 ? "0.#" : "N0", Time.Pt));
                dc.DrawText(t, new(L - 9 - t.Width, Y(v) - t.Height / 2));
            }
        }
        if (ShowTimes)
        {
            if (!Lane && !string.IsNullOrWhiteSpace(Unit))
            {
                var unit = T(Unit, "Ink2", 12, true);
                if (unit.Width <= L - 9) dc.DrawText(unit, new(L - 9 - unit.Width, Bottom + 7));
            }
            var edge = double.MinValue;
            foreach (var (at, text) in Ticks(_from, _to, W))
            {
                var x = X(Time.Utc(at));
                var t = T(text);
                if (!Lane && x > L + 1) V(dc, rule, x, Bottom, Bottom + 4);
                var tx = Math.Clamp(x - (x <= L + 1 ? 0 : t.Width / 2), L, ActualWidth - t.Width);
                if (tx < edge + 10) continue;
                dc.DrawText(t, new(tx, Bottom + 7));
                edge = tx + t.Width;
            }
        }

        foreach (var (t, p) in notes) { dc.DrawRectangle(gap, null, new(p.X - 6, p.Y - 1, t.Width + 12, t.Height + 2)); dc.DrawText(t, p); } // a grade não risca o texto
        dc.PushClip(new RectangleGeometry(new(L, 0, W + 1, Bottom))); dc.PushTransform(_rise); _rise.CenterY = Bottom;
        var few = _lines.Count(l => !l.Faint) <= 2;
        foreach (var l in _lines.OrderBy(l => !l.Area).ThenBy(l => !l.Faint)) Flow(dc, Runs(l), l.Ink, l.Faint ? 0 : l.Area ? .42 : few && !Lane ? .16 : 0, 4, Bottom, l.Faint ? 1 : 2);
        dc.Pop(); dc.Pop();
        foreach (var e in _events) if (e >= _from && e <= _to) V(dc, B("Warn"), X(e), 4, Bottom, 1.5);
        if (Moment is { } m && m >= _from && m <= _to) V(dc, B("Warn"), X(m), 0, Bottom, 1.5);
        if (Selection is { } s)
        {
            double a = X(Math.Max(s.From, _from)), b = X(Math.Min(s.To, _to));
            dc.PushOpacity(.55);
            dc.DrawRectangle(B("Plot"), null, new(L + 1, 4, Math.Max(0, a - L - 1), Bottom - 4));
            dc.DrawRectangle(B("Plot"), null, new(b, 4, Math.Max(0, L + W - b), Bottom - 4));
            dc.Pop();
            V(dc, B("Warn"), a, 4, Bottom); V(dc, B("Warn"), b, 4, Bottom);
        }
        if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(B("Focus"), 2), new(1, 1, ActualWidth - 2, ActualHeight - 2), 4, 4);
    }

    /// <summary>Os trechos com leitura. Onde não houve, a curva se interrompe.</summary>
    private IEnumerable<Knot[]> Runs(Line l)
    {
        var run = new List<(double, double)>(); var n = l.V.Length;
        for (var i = 0; i <= n; i++)
        {
            if (i < n && float.IsFinite(l.V[i])) { run.Add((L + (i + .5) / n * W, Y(l.V[i]))); continue; }
            if (run.Count > 0) yield return Smooth.Group(run, 5); run.Clear();
        }
    }

    private static string Short(float v) => v.ToString(v < 10 ? "0.##" : "N0", Time.Pt);

    private void DrawHover()
    {
        using var dc = _hover.RenderOpen();
        if (_cursor < 0 || _lines.Length == 0 || _to == 0) return;
        var x = Math.Clamp(_cursor, L, L + W - 1);
        V(dc, B("Ink2"), x, 4, Bottom);
        var i = (int)((x - L) / W * _lines[0].V.Length);
        var hole = i < _ground.Length ? (GroundKind)_ground[i] : GroundKind.On;
        var when = Time.Local(At(x));
        var rows = new List<(FormattedText Text, string? Ink)> { (T(when.ToString(_to - _from <= 3_600_000 ? "HH:mm:ss" : _to - _from <= 2 * 86_400_000L ? "HH:mm" : _to - _from <= 60 * 86_400_000L ? Time.F("ddd, d MMM, HH:mm") : Time.F("d MMM yyyy"), Time.Pt), "Ink2"), null) };
        if (_following) rows.Clear(); // a hora já está no gráfico sob o mouse
        foreach (var l in _lines)
        {
            var v = i < l.V.Length ? l.V[i] : float.NaN;
            if (float.IsNaN(v) && l.Faint) continue;
            rows.Add((T($"{(_lines.Length > 1 ? l.Name + "  " : "")}{(float.IsNaN(v) ? hole == GroundKind.Off ? "desligado" : "sem leitura" : $"{Short(v)} {Unit}")}{(l.Also is { } also && i < also.Length && float.IsFinite(also[i]) && !float.IsNaN(v) && Math.Abs(also[i] - v) > .05f * Math.Max(v, also[i]) ? $"  {l.AlsoName} {Short(also[i])}" : "")}", "Ink", 12.5, true), l.Ink));
            if (!float.IsNaN(v)) { dc.DrawEllipse(B("Plot"), null, new(x + .5, Y(v)), 5, 5); dc.DrawEllipse(B(l.Ink), null, new(x + .5, Y(v)), 3.5, 3.5); }
        }
        if (rows.Count == 0) return;
        double w = rows.Max(r => r.Text.Width + (r.Ink is null ? 0 : 12)) + 20, h = rows.Sum(r => r.Text.Height + 2) + 12;
        var bx = x + 12 + w > ActualWidth ? x - 12 - w : x + 12;
        var by = Math.Min(10, Math.Max(0, ActualHeight - h));
        dc.DrawRoundedRectangle(B("Back"), new Pen(B("Ctl"), 1), new(Math.Round(bx) + .5, by + .5, Math.Round(w), Math.Round(h)), 5, 5);
        var y = by + 6;
        foreach (var (t, ink) in rows)
        {
            if (ink is not null) dc.DrawEllipse(B(ink), null, new(bx + 13, y + t.Height / 2), 3.5, 3.5);
            dc.DrawText(t, new(bx + 10 + (ink is null ? 0 : 12), y));
            y += t.Height + 2;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _cursor = e.GetPosition(this).X;
        if (_down >= 0 && Math.Abs(_cursor - _down) >= 4 && Selected is not null) { Selection = (At(Math.Min(_down, _cursor)), At(Math.Max(_down, _cursor))); InvalidateVisual(); }
        DrawHover();
        foreach (var t in Twins) t.Follow(_cursor);
    }
    private bool _following;
    private void Follow(double x) { (_cursor, _following) = (x, true); DrawHover(); _following = false; }
    protected override void OnMouseLeave(MouseEventArgs e) { if (_down < 0) { _cursor = -1; DrawHover(); foreach (var t in Twins) t.Follow(-1); } }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); _down = e.GetPosition(this).X; CaptureMouse(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => _down = -1;
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_down < 0) return;
        var drag = Math.Abs(e.GetPosition(this).X - _down) >= 4;
        _down = -1;
        ReleaseMouseCapture();
        if (Selected is null) return;
        if (!drag) { if (Selection is null) return; Selection = null; InvalidateVisual(); }
        Selected(Selection);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Enter marca o começo, as setas levam até o fim, Enter confirma
        if (e.Key is Key.Enter or Key.Space && Selected is not null && _cursor >= 0)
        {
            e.Handled = true;
            if (_anchor < 0) { _anchor = _cursor; Say("Começo do trecho marcado. Use as setas e confirme com Enter"); return; }
            if (Math.Abs(_cursor - _anchor) >= 1) Selection = (At(Math.Min(_anchor, _cursor)), At(Math.Max(_anchor, _cursor)));
            _anchor = -1;
            if (Selection is { } done && done.To > done.From) Selected(done);
            return;
        }
        if (e.Key == Key.Escape && _anchor >= 0) { e.Handled = true; _anchor = -1; Selection = null; InvalidateVisual(); return; }
        if (e.Key is not (Key.Left or Key.Right)) return;
        e.Handled = true;
        _cursor = Math.Clamp((_cursor < 0 ? L + W / 2 : _cursor) + (e.Key == Key.Left ? -1 : 1) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 20 : Math.Max(1, W / Math.Max(1, _ground.Length))), L, L + W - 1);
        if (_anchor >= 0) { Selection = (At(Math.Min(_anchor, _cursor)), At(Math.Max(_anchor, _cursor))); InvalidateVisual(); }
        DrawHover();
        if (_lines.Length > 0 && (int)((_cursor - L) / W * _lines[0].V.Length) is var i)
        {
            var missing = i < _ground.Length && (GroundKind)_ground[i] == GroundKind.Off ? "desligado" : "sem leitura";
            Say(Time.Local(At(_cursor)).ToString(Time.F("dd/MM/yyyy HH:mm:ss"), Time.Pt) + ". " +
                string.Join(", ", _lines.Where(l => i < l.V.Length).Select(l =>
                    !float.IsFinite(l.V[i]) ? $"{l.Name} {missing}" : $"{l.Name} {Short(l.V[i])} {Unit}")));
        }
    }
    private void Say(string s) => Announce(s);
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); _cursor = _anchor = -1; DrawHover(); }
}

/// <summary>Trilhas de estado: ligado, em uso, sem ninguém.</summary>
internal sealed class Lanes : Drawn
{
    private SeriesReply? _s;
    private long _from, _to;
    private const double L = 108;
    public bool ShowTimes { get; init; }
    private int _point;
    public Lanes()
    {
        Height = 76;
        Focusable = true;
        AutomationProperties.SetName(this, "Linha do tempo de atividade");
        AutomationProperties.SetHelpText(this, "Use as setas esquerda e direita para ler o estado em cada instante.");
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => ReadPoint();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End) || _s is not { N: > 0 } s) return;
        _point = e.Key switch { Key.Home => 0, Key.End => s.N - 1, Key.Left => _point - 1, _ => _point + 1 };
        ReadPoint();
        e.Handled = true;
    }
    private void ReadPoint()
    {
        if (_s is not { N: > 0 } s) return;
        _point = Math.Clamp(_point, 0, s.N - 1);
        var at = Time.Local(_from + (long)((_to - _from) * ((double)_point / s.N)));
        var state = (GroundKind)s.Ground[_point] switch
        {
            GroundKind.Off => "desligado",
            GroundKind.On when s.Use[_point] == 1 => "em uso",
            GroundKind.On when s.Use[_point] >= 2 => "sem ninguém",
            GroundKind.On or GroundKind.Void => "ligado, uso desconhecido",
            _ => "sem leitura"
        };
        Announce($"{at.ToString(Time.F("dd/MM/yyyy HH:mm:ss"), Time.Pt)}, {state}");
        InvalidateVisual();
    }
    public void Show(SeriesReply s, long from, long to) { (_s, _from, _to) = (s, from, to); Height = ShowTimes ? 102 : 76; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        if (_s is not { } s || ActualWidth < L + 20) return;
        var w = ActualWidth - L;
        (string, string, Func<int, bool>)[] rows =
        [
            ("Ligado", "Idle", i => (GroundKind)s.Ground[i] is GroundKind.On or GroundKind.Void),
            ("Em uso", "Acc", i => s.Use[i] == 1),
            ("Sem ninguém", "Idle", i => s.Use[i] >= 2),
        ];
        for (var r = 0; r < 3; r++)
        {
            var (name, ink, on) = rows[r];
            var y = r * 26.0;
            dc.DrawText(T(name, size: 12.5), new(0, y));
            dc.DrawRoundedRectangle(B("Back"), null, new(L, y + 2, w, 15), 2, 2);
            for (int i = 0, a = -1; i <= s.N; i++)
            {
                var v = i < s.N && on(i);
                if (v && a < 0) a = i;
                if (!v && a >= 0) { double x0 = L + (double)a / s.N * w, x1 = L + (double)i / s.N * w; dc.DrawRoundedRectangle(B(ink), null, new(x0, y + 2, Math.Max(1.5, x1 - x0), 15), 2, 2); a = -1; }
            }
        }
        if (IsKeyboardFocused && s.N > 0)
            V(dc, B("Focus"), L + (Math.Min(_point, s.N - 1) + .5) * (w - 2) / s.N, 0, 72, 2);
        if (!ShowTimes) return;
        foreach (var (at, text) in Ticks(_from, _to, w))
        {
            var t = T(text);
            dc.DrawText(t, new(Math.Clamp(L + (double)(Time.Utc(at) - _from) / (_to - _from) * w - t.Width / 2, L, ActualWidth - t.Width), 80));
        }
    }
}

/// <summary>Uso por hora nos últimos 7 dias. A força da cor é a parte da hora com alguém usando.</summary>
internal sealed class Heat : Drawn
{
    private SeriesReply? _s;
    private DateTime _first;
    private int _slot;
    public Heat()
    {
        MinHeight = 190;
        Focusable = true;
        AutomationProperties.SetName(this, "Uso por hora, últimos sete dias");
        AutomationProperties.SetHelpText(this, "Setas esquerda e direita mudam a hora. Setas para cima e para baixo mudam o dia.");
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => ReadSlot();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int move = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -24, Key.Down => 24, _ => 0 };
        if (move == 0) return;
        if (_slot + move is >= 0 and < 168) _slot += move;
        ReadSlot();
        e.Handled = true;
    }
    private void ReadSlot()
    {
        if (_s is not { } s) return;
        var (used, known) = Count(s, _slot);
        var status = known == 0 ? "sem registro" : $"{used} intervalos com uso, {known} com registro, de seis intervalos de dez minutos";
        Announce($"{_first.AddHours(_slot).ToString(Time.F("dd/MM HH:mm"), Time.Pt)}, {status}");
        InvalidateVisual();
    }
    private static (int Used, int Known) Count(SeriesReply s, int slot)
    {
        int used = 0, known = 0;
        for (int i = slot * 6; i < (slot + 1) * 6 && i < s.N; i++)
        {
            if (s.Use[i] == 1) used++;
            if ((GroundKind)s.Ground[i] is GroundKind.On or GroundKind.Off) known++;
        }
        return (used, known);
    }
    /// <param name="s">7 dias em passos de 10 min, a partir da meia-noite.</param>
    public void Show(SeriesReply s, DateTime first) { (_s, _first) = (s, first); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        if (_s is not { } s || ActualWidth < 200) return;
        const double l = 72;
        double w = (ActualWidth - l) / 24, h = Math.Clamp((ActualHeight - 22) / 7, 20, 36);
        for (var d = 0; d < 7; d++)
        {
            var day = _first.AddDays(d);
            var label = T(day == DateTime.Today ? "Hoje" : day.ToString(Time.F("ddd d"), Time.Pt), size: 12.5);
            dc.DrawText(label, new(0, d * h + (h - 3 - label.Height) / 2));
            for (var k = 0; k < 24; k++)
            {
                var (used, known) = Count(s, d * 24 + k);
                var r = new Rect(l + k * w, d * h, Math.Max(1, w - 3), h - 3);
                dc.DrawRoundedRectangle(known > 0 ? B("Back") : null, known > 0 ? null : new Pen(B("Rule"), 1), r, 3, 3);
                if (IsKeyboardFocused && d * 24 + k == _slot)
                    dc.DrawRoundedRectangle(null, new Pen(B("Focus"), 2), r, 3, 3);
                if (used == 0) continue;
                dc.PushOpacity(.25 + .75 * used / 6);
                dc.DrawRoundedRectangle(B("Acc"), null, r, 3, 3);
                dc.Pop();
            }
        }
        for (var k = 0; k < 24; k += 3) dc.DrawText(T($"{k:00}:00"), new(l + k * w, 7 * h + 3));
    }
}
