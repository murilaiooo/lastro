using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Lastro.ChartProbe;

/// <summary>Cores de DESIGN_SYSTEM.md.</summary>
internal sealed class Palette(bool dark)
{
    private static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    public readonly Brush Plot = B(dark ? "#1D1E20" : "#FAFAFA"), Chrome = B(dark ? "#292A2D" : "#E8E9EA"),
        Ink = B(dark ? "#E6E7E9" : "#1A1B1D"), Ink2 = B(dark ? "#B0B3B8" : "#53565B"), Rule = B(dark ? "#43464B" : "#C9CBCE"),
        Ctl = B(dark ? "#80848B" : "#74787E"), Acc = B(dark ? "#78A9F5" : "#1F5FBF"), En = B(dark ? "#D0952A" : "#956300"),
        Net = B(dark ? "#25937F" : "#00665C"), Use = B(dark ? "#C86FAD" : "#B9479A"), Maq = B(dark ? "#B9BCC1" : "#4C4F54"),
        Crit = B(dark ? "#FF7D70" : "#B3261E"), Off = B(dark ? "#161719" : "#E8E9EA"), Void = B(dark ? "#333539" : "#D9DADC"),
        VoidLine = B(dark ? "#70747A" : "#9A9DA2");
}

internal enum LaneKind { Events, Use, Line, Mirror }
internal enum Ground : byte { On, Off, Lost, Void, Future }

internal sealed record Trace(Func<long, float> Avg, Func<long, float>? Lo, Func<long, float>? Hi, Func<Palette, Brush> Color);
internal sealed record Mark(double Unit, char Kind, string Text);
internal sealed record Lane(string Name, LaneKind Kind, double Height, string Unit, double Min, double Max, double[] Grid, Trace[] Traces)
{
    public string? Note { get; init; }
}

/// <summary>Um degrau da escada: quantos segundos vale 1 px e de onde vêm os dados. Índice = número inteiro de px desde a origem.</summary>
internal sealed record Step(int SecondsPerPx, string Label, Lane[] Lanes, Func<long, Ground> Ground, Func<long, byte> Use, Mark[] Marks, long Count);

internal sealed class RulerChart : FrameworkElement
{
    public const int Head = 160, RulerH = 40;
    private readonly VisualCollection _v;
    private const int Margem = 800; // px desenhados além de cada borda: arrastar só desloca
    private readonly DrawingVisual _back = new(), _ruler = new(), _cursor = new(), _head = new();
    private readonly ContainerVisual _clip = new(), _move = new();
    private long _base, _u0;
    private int _w;
    private const double X0 = Head - Margem;
    private DrawingVisual[] _lanes = [];
    private Palette _p = new(false);
    private Step _step = null!;
    private long _left;
    private double _dpi = 1;
    private int _cursorX = -1;
    private readonly DateTime _origin;

    public RulerChart(DateTime origin)
    {
        _origin = origin;
        _clip.Children.Add(_move);
        _move.Children.Add(_ruler);
        _v = new(this) { _back, _clip, _head, _cursor };
        Focusable = true;
        ClipToBounds = true;
    }

    public double LastDrawMs { get; private set; }
    public long Left { get => _left; set { if (value == _left) return; _left = value; if (Math.Abs(_left - _base) <= Margem) Slide(); else DrawAll(); } }
    public int PlotWidth => Math.Max(0, (int)ActualWidth - Head);
    public Step Step => _step;

    public void Show(Step s, long left, bool dark)
    {
        _p = new(dark);
        if (_lanes.Length != s.Lanes.Length)
        {
            foreach (var l in _lanes) _move.Children.Remove(l);
            _lanes = [.. s.Lanes.Select(l => { var d = new DrawingVisual(); if (l.Kind is LaneKind.Mirror or LaneKind.Use) RenderOptions.SetEdgeMode(d, EdgeMode.Aliased); return d; })];
            foreach (var l in _lanes) _move.Children.Add(l);
        }
        (_step, _left) = (s, left);
        DrawAll();
    }

    protected override int VisualChildrenCount => _v.Count;
    protected override Visual GetVisualChild(int i) => _v[i];
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); if (_step is not null) DrawAll(); }
    protected override HitTestResult HitTestCore(PointHitTestParameters h) => new PointHitTestResult(this, h.HitPoint);
    protected override void OnMouseMove(MouseEventArgs e) => MoveCursor((int)e.GetPosition(this).X - Head);
    protected override void OnMouseLeave(MouseEventArgs e) => MoveCursor(-1);

    public event Action<long>? CursorMoved;

    /// <summary>Só o visual do cursor é refeito. As trilhas não.</summary>
    public void MoveCursor(int x)
    {
        if (x < 0 || x >= PlotWidth) x = -1;
        if (x == _cursorX) return;
        _cursorX = x;
        using (var dc = _cursor.RenderOpen())
            if (x >= 0)
            {
                VLine(dc, _p.Ink, Head + x, RulerH - 16, ActualHeight);
                var u = _left + x;
                var t = _origin.AddSeconds((double)u * _step.SecondsPerPx);
                var label = Text(t.ToString(_step.SecondsPerPx < 60 ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture), _p.Ink, true);
                var lx = Math.Min(Head + x + 5, ActualWidth - label.Width - 2);
                dc.DrawRectangle(_p.Plot, null, new(lx - 2, 2, label.Width + 4, 16));
                dc.DrawText(label, new(lx, 2));
                double y = RulerH;
                foreach (var l in _step.Lanes)
                {
                    if (l.Traces.Length > 0)
                    {
                        var val = l.Traces[0].Avg(u);
                        var s = Text(float.IsNaN(val) ? _step.Ground(u) switch { Ground.Off or Ground.Lost => "desligado", Ground.Future => "", _ => "sem leitura" } : $"{val.ToString("N0", Pt)} {l.Unit}", _p.Ink, true);
                        dc.DrawRectangle(_p.Chrome, null, new(16, y + 24, 80, 16));
                        dc.DrawText(s, new(16, y + 24));
                    }
                    y += l.Height;
                }
            }
        if (x >= 0) CursorMoved?.Invoke(_left + x);
    }

    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly Typeface Num = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Ui = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private FormattedText Text(string s, Brush b, bool num, double size = 12, bool bold = false) =>
        new(s, Pt, FlowDirection.LeftToRight, num ? Num : bold ? UiBold : Ui, size, b, null, TextFormattingMode.Display, _dpi);

    // Um pixel físico exato, em qualquer escala de monitor.
    private double Snap(double v) => Math.Round(v * _dpi) / _dpi;
    private void VLine(DrawingContext dc, Brush b, double x, double y0, double y1, double w = 1) => dc.DrawRectangle(b, null, new(Snap(x), Snap(y0), w, Math.Max(0, Snap(y1) - Snap(y0))));
    private void HLine(DrawingContext dc, Brush b, double y, double x0, double x1) => dc.DrawRectangle(b, null, new(x0, Snap(y), Math.Max(0, x1 - x0), 1 / _dpi));

    private void DrawAll()
    {
        if (ActualWidth < Head + 1) return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        using (var dc = _back.RenderOpen())
        {
            dc.DrawRectangle(_p.Chrome, null, new(0, 0, Head, ActualHeight));
            dc.DrawRectangle(_p.Plot, null, new(Head, 0, PlotWidth, ActualHeight));
        }
        // Sem cache, o WPF rasteriza todas as linhas de novo a cada quadro em que algo se move por cima delas.
        if (_move.CacheMode is not BitmapCache bc || bc.RenderAtScale != _dpi) _move.CacheMode = new BitmapCache(_dpi) { SnapsToDevicePixels = true };
        (_base, _u0, _w) = (_left, _left - Margem, PlotWidth + 2 * Margem);
        _clip.Clip = new RectangleGeometry(new(Head, 0, PlotWidth, ActualHeight));
        DrawRuler();
        double y = RulerH;
        for (var i = 0; i < _lanes.Length; i++) { DrawLane(_lanes[i], _step.Lanes[i], y); y += _step.Lanes[i].Height; }
        DrawHead();
        Slide();
        LastDrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    private void Slide()
    {
        _move.Offset = new(Snap(_base - _left), 0);
        DrawDate();
        var c = _cursorX; _cursorX = -2; MoveCursor(c);
    }

    private string _date = "";
    private void DrawDate()
    {
        var d = _origin.AddSeconds((_left + PlotWidth / 2.0) * _step.SecondsPerPx).ToString("ddd, d MMM", Pt);
        if (d != _date) { _date = d; DrawHead(); }
    }

    private static double Y(Lane l, double top, double val) => top + l.Height - 8 - (val - l.Min) / (l.Max - l.Min) * (l.Height - 24);
    private static double Mid(Lane l, double top) => top + Math.Round(l.Height * .78);
    private static double Root(Lane l, double val) => Math.Sqrt(Math.Min(1, val / l.Max)) * (l.Height * .78 - 14);
    private static double GridY(Lane l, double top, double val) => l.Kind == LaneKind.Mirror ? Mid(l, top) - Root(l, val) : Y(l, top, val);

    private void DrawHead()
    {
        using var dc = _head.RenderOpen();
        dc.DrawText(Text(_date, _p.Ink, false, 13, true), new(16, 4));
        dc.DrawText(Text(_step.Label, _p.Ink2, true), new(16, 22));
        HLine(dc, _p.Ctl, RulerH - 1, 0, ActualWidth);
        double top = RulerH;
        foreach (var l in _step.Lanes)
        {
            dc.DrawText(Text(l.Name, _p.Ink, false, 13, true), new(16, top + 6));
            if (l.Note is not null) dc.DrawText(Text(l.Note, _p.Ink2, false), new(16, top + l.Height - 20));
            for (var i = 0; i < l.Grid.Length; i++)
            {
                var t = Text(l.Grid[i].ToString("N0", Pt) + (i == l.Grid.Length - 1 ? " " + l.Unit : ""), _p.Ink2, true);
                dc.DrawText(t, new(Head - 6 - t.Width, GridY(l, top, l.Grid[i]) - 8));
            }
            top += l.Height;
            HLine(dc, _p.Rule, top - 1, 0, ActualWidth);
        }
    }

    private void DrawRuler()
    {
        using var dc = _ruler.RenderOpen();
        int sp = _step.SecondsPerPx;
        // traço menor, médio, maior e rótulo, em px
        var (minor, major, label) = sp switch { 1 => (10, 60, 120), 5 => (12, 60, 120), 15 => (20, 40, 120), 60 => (10, 60, 120), 420 => (0, 0, 0), _ => (0, 0, 0) };
        var firstDay = _origin.AddSeconds((double)_u0 * sp).Date;
        if (minor > 0)
            for (var u = _u0 - Mod(_u0, minor); u < _u0 + _w; u += minor)
            {
                var x = X0 + (u - _u0);
                var big = Mod(u, label) == 0;
                VLine(dc, big || Mod(u, major) == 0 ? _p.Ink2 : _p.VoidLine, x, RulerH - (big ? 14 : Mod(u, major) == 0 ? 8 : 4), RulerH);
                if (big) dc.DrawText(Text(_origin.AddSeconds((double)u * sp).ToString("HH:mm", Pt), _p.Ink2, true), new(x + 4, RulerH - 26));
            }
        else
            for (var d = firstDay; d < firstDay.AddSeconds((_w + 400.0) * sp); d = d.AddDays(1))
            {
                var x = X0 + Math.Round((d - _origin).TotalSeconds / sp) - _u0;
                VLine(dc, _p.Ink2, x, RulerH - 14, RulerH);
                dc.DrawText(Text(d.ToString(sp > 600 ? "%d" : "ddd d", Pt), _p.Ink2, true), new(x + 4, RulerH - 26));
            }
    }

    private static long Mod(long a, long b) => ((a % b) + b) % b;

    private void DrawLane(DrawingVisual v, Lane l, double top)
    {
        using var dc = v.RenderOpen();
        double h = l.Height, w = _w;
        var sp = _step;
        double Y(double val) => RulerChart.Y(l, top, val);
        var mid = Mid(l, top);
        double Root(double val) => RulerChart.Root(l, val);
        foreach (var g in l.Grid) HLine(dc, _p.Rule, GridY(l, top, g), X0, X0 + w);

        // Fundo: desligado, sem leitura, futuro
        for (long x = 0, x0 = 0; x <= (long)w; x++)
        {
            if (x < (long)w && sp.Ground(_u0 + x) == sp.Ground(_u0 + x0)) continue;
            var g = sp.Ground(_u0 + x0);
            var r = new Rect(X0 + x0, top, x - x0, h);
            if (g is Ground.Off or Ground.Lost)
            {
                dc.DrawRectangle(_p.Off, null, r);
                if (x0 > 0) VLine(dc, g == Ground.Lost ? _p.Crit : _p.Ctl, X0 + x0, top, top + h, g == Ground.Lost ? 2 : 1);
            }
            if (g == Ground.Void) { dc.DrawRectangle(_p.Void, null, r); Hatch(dc, r); VLine(dc, _p.Ctl, X0 + x0, top, top + h); VLine(dc, _p.Ctl, X0 + x - 1, top, top + h); }
            x0 = x;
        }

        switch (l.Kind)
        {
            case LaneKind.Use: DrawUse(dc, top, w); break;
            case LaneKind.Line: foreach (var t in l.Traces) DrawTrace(dc, t, Y, (int)w); break;
            case LaneKind.Mirror:
                dc.DrawGeometry(l.Traces[0].Color(_p), null, Bars((int)w, u => l.Traces[0].Avg(u), mid, u => -Root(u)));
                dc.PushOpacity(.6);
                dc.DrawGeometry(l.Traces[1].Color(_p), null, Bars((int)w, u => l.Traces[1].Avg(u), mid + 1, Root));
                dc.Pop();
                HLine(dc, _p.Ctl, mid, X0, X0 + w);
                break;
            case LaneKind.Events:
                foreach (var m in sp.Marks)
                {
                    var x = X0 + m.Unit - _u0;
                    if (x < X0 - 200 || x > X0 + w + 200) continue;
                    var cy = top + h / 2;
                    if (m.Kind == 'x') { dc.DrawRectangle(_p.Crit, null, new(x - 5, cy - 5, 10, 10)); var pen = new Pen(_p.Plot, 1.5); dc.DrawLine(pen, new(x - 2.5, cy - 2.5), new(x + 2.5, cy + 2.5)); dc.DrawLine(pen, new(x + 2.5, cy - 2.5), new(x - 2.5, cy + 2.5)); }
                    else if (m.Kind == 'w') { var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(x, cy - 6), true, true); c.LineTo(new(x + 6, cy + 5), false, false); c.LineTo(new(x - 6, cy + 5), false, false); } dc.DrawGeometry(_p.Ink, null, g); }
                    else VLine(dc, _p.Ink2, x, cy - 5, cy + 5);
                    var text = Text(m.Text, m.Kind == 'x' ? _p.Ink : _p.Ink2, true);
                    // Rótulo à direita se couber antes do próximo evento, senão à esquerda
                    var crowded = sp.Marks.Any(o => o.Unit > m.Unit && o.Unit - m.Unit < text.Width + 24);
                    dc.DrawText(text, new(crowded ? x - 10 - text.Width : x + 10, cy - 8));
                }
                break;
        }
    }

    private void Hatch(DrawingContext dc, Rect r)
    {
        var pen = new Pen(_p.VoidLine, 1.1); pen.Freeze();
        dc.PushClip(new RectangleGeometry(r));
        for (var x = r.Left - r.Height; x < r.Right; x += 11) dc.DrawLine(pen, new(x, r.Top), new(x + r.Height, r.Bottom));
        dc.Pop();
    }

    private void DrawUse(DrawingContext dc, double top, double w)
    {
        for (long x = 0, x0 = 0; x <= (long)w; x++)
        {
            if (x < (long)w && _step.Use(_u0 + x) == _step.Use(_u0 + x0)) continue;
            var k = _step.Use(_u0 + x0);
            if (k == 1) dc.DrawRectangle(_p.Use, null, new(X0 + x0, top + 23, x - x0, 14));
            if (k == 2 && x - x0 > 1) dc.DrawRectangle(null, new Pen(_p.Use, 1), new(X0 + x0 + .5, top + 27.5, x - x0 - 1, 5));
            if (k == 3) HLine(dc, _p.Use, top + 30, X0 + x0, X0 + x);
            x0 = x;
        }
    }

    private StreamGeometry Bars(int w, Func<long, float> val, double y0, Func<double, double> dy)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
            for (var x = 0; x < w;)
            {
                if (float.IsNaN(val(_u0 + x))) { x++; continue; }
                c.BeginFigure(new(X0 + x, y0), true, true);
                for (; x < w; x++)
                {
                    var a = val(_u0 + x);
                    if (float.IsNaN(a)) break;
                    var y = Math.Round(y0 + dy(a));
                    c.LineTo(new(X0 + x, y), false, false);
                    c.LineTo(new(X0 + x + 1, y), false, false);
                }
                c.LineTo(new(X0 + x, y0), false, false);
            }
        g.Freeze();
        return g;
    }

    private void DrawTrace(DrawingContext dc, Trace t, Func<double, double> y, int w)
    {
        var line = new StreamGeometry();
        var band = new StreamGeometry();
        using (var c = line.Open())
        using (var b = band.Open())
            for (var x = 0; x < w;)
            {
                if (float.IsNaN(t.Avg(_u0 + x))) { x++; continue; }
                var start = x;
                for (var first = true; x < w; x++, first = false)
                {
                    var a = t.Avg(_u0 + x);
                    if (float.IsNaN(a)) break;
                    var p = new Point(X0 + x + .5, y(a));
                    if (first) c.BeginFigure(p, false, false); else c.LineTo(p, true, false);
                }
                if (t.Lo is null || t.Hi is null) continue;
                b.BeginFigure(new(X0 + start + .5, y(t.Hi(_u0 + start))), true, true);
                for (var i = start + 1; i < x; i++) b.LineTo(new(X0 + i + .5, y(t.Hi(_u0 + i))), false, false);
                for (var i = x - 1; i >= start; i--) b.LineTo(new(X0 + i + .5, y(t.Lo(_u0 + i))), false, false);
            }
        line.Freeze(); band.Freeze();
        if (t.Lo is not null) { dc.PushOpacity(.3); dc.DrawGeometry(t.Color(_p), null, band); dc.Pop(); }
        var pen = new Pen(t.Color(_p), 1.5) { LineJoin = PenLineJoin.Bevel }; pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}
