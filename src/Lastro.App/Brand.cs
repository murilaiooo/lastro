using System;
using System.Windows;
using System.Windows.Media;

namespace Lastro;

/// <summary>A marca do Lastro: um L de duas barras, e o pé é a maré. O app, o instalador e tools/icone/icone.py usam as mesmas medidas.</summary>
internal static class Brand
{
    public const double Wide = 9, Tall = 10.7, Beat = 4;
    private static readonly Pen? None = null;
    /// <summary>Desenha a partir do canto de cima, com <paramref name="u"/> de escala. <paramref name="t"/> em segundos: uma volta inteira a cada <see cref="Beat"/>.</summary>
    public static void Draw(DrawingContext d, double u, Brush ink, bool dark, double t)
    {
        // Pequena, cada barra cai no pixel inteiro: o vão não vira borrão
        var small = u < 3; double h = small ? Math.Round(3.1 * u) / u : 3.1, gap = small ? 1 / u : .7, bar = small ? Math.Round(3.9 * u) / u : 3.9, r = small ? 0 : .3 * u;
        for (var i = 0; i < 2; i++) d.DrawRoundedRectangle(ink, None, new Rect(0, i * (h + gap) * u, bar * u, h * u), r, r);
        var top = 2 * (h + gap) * u; double phase = t / Beat, a = .42 * u;
        Color deep = dark ? Color.FromRgb(58, 128, 226) : Color.FromRgb(30, 98, 200), light = dark ? Color.FromRgb(94, 210, 226) : Color.FromRgb(24, 150, 196);
        var near = new LinearGradientBrush(light, dark ? Color.FromRgb(78, 173, 226) : Color.FromRgb(27, 127, 198), 20); near.Freeze(); var far = new SolidColorBrush(deep); far.Freeze();
        d.PushClip(new RectangleGeometry(new Rect(0, top - gap * u, Wide * u, (h + gap) * u), r, r));
        Wave(d, far, u, a, .45 - phase, top + a * .95, top + h * u); Wave(d, near, u, a * .9, phase, top + a * 2.1, top + h * u);
        d.Pop();
    }
    private static void Wave(DrawingContext d, Brush fill, double u, double tall, double phase, double level, double floor)
    {
        const int n = 36; var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, floor), true, true);
            for (var i = 0; i <= n; i++) { var q = (double)i / n; c.LineTo(new Point(Wide * u * q, level + tall * Math.Sin(2 * Math.PI * (q - phase))), false, false); }
            c.LineTo(new Point(Wide * u, floor), false, false);
        }
        g.Freeze(); d.DrawGeometry(fill, None, g);
    }
}
