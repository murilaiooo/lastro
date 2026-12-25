using System;
using System.Windows;
using System.Windows.Media;

namespace Lastro.Instalador;

/// <summary>A marca, com a maré se mexendo no ritmo da do app. Com animações desligadas no Windows, fica parada.</summary>
internal sealed class Emblem : FrameworkElement
{
    private static readonly Brush Light = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xF3));
    private TimeSpan _start, _last; private double _t; private readonly bool _still = !SystemParameters.ClientAreaAnimation;
    public Emblem(double tall)
    {
        Height = tall; Width = tall * Brand.Wide / Brand.Tall; IsHitTestVisible = false; if (_still) return;
        Loaded += (_, _) => CompositionTarget.Rendering += Move; Unloaded += (_, _) => CompositionTarget.Rendering -= Move;
    }
    private void Move(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; if (_start == default) _start = now; if ((now - _last).TotalSeconds < .03) return;
        _last = now; _t = (now - _start).TotalSeconds; InvalidateVisual();
    }
    protected override void OnRender(DrawingContext d) => Brand.Draw(d, Height / Brand.Tall, Light, true, _t);
}

/// <summary>A água do Lastro. Sobe conforme a instalação anda. Com animações desligadas no Windows, fica parada.</summary>
internal sealed class Sea : FrameworkElement
{
    private static readonly Color[] Ink = [Color.FromRgb(0, 150, 200), Color.FromRgb(0, 185, 150), Color.FromRgb(80, 110, 235)];
    private double _phase = 7, _level = .16; private TimeSpan _last; private readonly bool _still = !SystemParameters.ClientAreaAnimation;
    /// <summary>De 0 a 1: quanto da janela a água cobre.</summary>
    public double Level { get; set; } = .16;
    public double Rush { get; set; } = 1;

    public Sea()
    {
        IsHitTestVisible = false; ClipToBounds = true;
        Loaded += (_, _) => CompositionTarget.Rendering += Move; Unloaded += (_, _) => CompositionTarget.Rendering -= Move;
    }
    private void Move(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; var dt = (now - _last).TotalSeconds; if (dt < .03) return;
        _last = now; dt = Math.Min(dt, .1);
        var before = _level; _level += (Level - _level) * (_still ? 1 : 1 - Math.Exp(-dt / .9));
        if (_still && Math.Abs(before - _level) < 1e-6) return;
        if (!_still) _phase += dt * .7 * Rush;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 10 || h < 10) return;
        d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(10, 13, 18), Color.FromRgb(9, 24, 33), 60), null, new Rect(0, 0, w, h));
        const int n = 64;
        for (var k = 0; k < 6; k++)
        {
            double back = 1 - k / 5.0, level = h * (1.02 - _level - .09 * back), tall = h * (.022 + .03 * back); var c = Ink[k % 3];
            var at = new Point[n + 1]; var top = h;
            for (var i = 0; i <= n; i++)
            {
                var u = (double)i / n;
                var y = level + tall * (Math.Sin(u * (4.2 + k * .7) + _phase * (.55 + .12 * k) + k * 1.7) + .45 * Math.Sin(u * (9.5 - k * .6) - _phase * (.4 + .06 * k) + k));
                at[i] = new Point(u * w, y); top = Math.Min(top, y);
            }
            if (top >= h) continue;
            StreamGeometry body = new(), crest = new();
            using (var g = body.Open()) { g.BeginFigure(new Point(0, h + 2), true, true); g.PolyLineTo(at, false, true); g.LineTo(new Point(w, h + 2), false, false); }
            using (var g = crest.Open()) { g.BeginFigure(at[0], false, false); g.PolyLineTo(at, true, true); }
            body.Freeze(); crest.Freeze();
            var fill = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, top), EndPoint = new Point(0, h) };
            fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(78 - 34 * back), c.R, c.G, c.B), 0)); fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(14 - 6 * back), c.R, c.G, c.B), 1));
            byte Up(byte x) => (byte)(x + (255 - x) * .45);
            d.DrawGeometry(fill, null, body);
            d.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(230 - 140 * back), Up(c.R), Up(c.G), Up(c.B))), 2.2 - back), crest);
        }
        // O fundo escurece, como água de verdade, e o texto em cima dela continua legível
        var deep = Math.Min(h, Math.Max(0, h * (1.02 - _level))); var dark = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, deep), EndPoint = new Point(0, h) };
        dark.GradientStops.Add(new GradientStop(Color.FromArgb(0, 4, 12, 20), 0)); dark.GradientStops.Add(new GradientStop(Color.FromArgb(215, 4, 12, 20), 1)); d.DrawRectangle(dark, null, new Rect(0, deep, w, h - deep));
    }
}
