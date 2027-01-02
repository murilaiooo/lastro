using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Uma tela de jogo de mentira com os números de verdade por cima: a pessoa vê o que vai aparecer, e clica no canto em que quer.</summary>
internal sealed class GameScene : Moving
{
    private static readonly FramesLive Frames = new(true, null, null, 144, 118, 6.9, [.. Enumerable.Range(0, 48).Select(i => 6.9 + Math.Sin(i * .7) * .5 + (i == 31 ? 4 : 0))], "Hardware: Independent Flip", null);
    private static readonly LiveReply Numbers = new(0, 88, 214, 64, 12.4, 1.8, 38, 96, 14_600, 0, null, GpuMhz: 2700, VramMib: 6900, CpuGhz: 5.2);
    private static readonly Brush Sun = Light(255, 214, 150), Far = Light(74, 58, 104), Mid = Light(46, 38, 74), Close = Light(20, 18, 34), Plate = Light(8, 9, 12, 200), Ink = Light(240, 240, 236), Soft = Light(178, 180, 174);
    private static readonly Brush Dusk = Fall(Color.FromRgb(32, 26, 66), Color.FromRgb(140, 70, 110), Color.FromRgb(238, 142, 96));
    private readonly Action<string> _pick; private string? _over;
    public GameScene(Action<string> pick) : base(20)
    {
        (_pick, Height, ClipToBounds, Cursor, ToolTip) = (pick, 250, true, Cursors.Hand, "Clique no canto em que os números devem ficar"); AutomationProperties.SetName(this, "Exemplo dos números por cima do jogo");
    }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
    private static Brush Light(byte r, byte g, byte b, byte a = 255) { var s = new SolidColorBrush(Color.FromArgb(a, r, g, b)); s.Freeze(); return s; }
    private static Brush Fall(Color a, Color b, Color c) { var g = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1), GradientStops = { new(a, 0), new(b, .45), new(c, .75) } }; g.Freeze(); return g; }

    private string Corner(Point p) => OverlayPrefs.Corners[(p.Y > ActualHeight / 2 ? 2 : 0) + (p.X > ActualWidth / 2 ? 1 : 0)];
    protected override void OnMouseMove(MouseEventArgs e) { var c = Corner(e.GetPosition(this)); if (c != _over) { _over = c; InvalidateVisual(); } }
    protected override void OnMouseLeave(MouseEventArgs e) { _over = null; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => _pick(Corner(e.GetPosition(this)));

    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 40 || h < 40) return; var all = new Rect(0, 0, w, h); var clip = new RectangleGeometry(all, 12, 12); clip.Freeze(); d.PushClip(clip);
        d.DrawRectangle(Dusk, null, all); d.DrawEllipse(Sun, null, new(w * .63, h * .52), h * .13, h * .13);
        Hills(Far, .60, .10, 3, 210, 1.1); Hills(Mid, .72, .09, 7, 150, 4.2); Hills(Close, .88, .06, 16, 110, 2.3);
        var o = UserPrefs.Now.OverlayNow;
        if (_over is { } c && c != o.Corner) { var (l, t) = Side(c); d.DrawRoundedRectangle(null, new Pen(Ink, 1.5) { DashStyle = DashStyles.Dash }, new(l ? 14 : w - 134, t ? 14 : h - 74, 120, 60), 6, 6); }
        if (o.On) Panel(o); d.Pop();

        void Hills(Brush b, double top, double tall, double speed, double wide, double seed)
        {
            var g = new StreamGeometry(); using (var x = g.Open())
            {
                x.BeginFigure(new(0, h), true, true); var at = T * speed;
                for (var i = 0.0; i <= w + 8; i += 8) { var u = (i + at) / wide + seed; x.LineTo(new(i, h * (top - tall * (Math.Sin(u) * .6 + Math.Sin(u * 2.3 + seed) * .4))), false, true); }
                x.LineTo(new(w + 8, h), false, false);
            }
            g.Freeze(); d.DrawGeometry(b, null, g);
        }
        static (bool Left, bool Top) Side(string c) => (c.EndsWith("esquerdo", StringComparison.Ordinal), c.StartsWith("Superior", StringComparison.Ordinal));
        void Panel(OverlayPrefs o)
        {
            // O exemplo não tem sensores: estes quatro entram à mão
            string Fill(string label) => Lang.Show("Temp. CPU") == label ? Say.C(58) : Lang.Show("Memória GPU") == label ? Say.C(72) : label == Lang.Show("Fan GPU 1") || label == Lang.Show("Fan GPU 2") ? "1450 RPM" : "-";
            var rows = OverlayText.Rows(Frames, Numbers, o, fahrenheit: UserPrefs.Now.Fahrenheit).Select(r => r.Value == "-" ? r with { Value = Fill(r.Label) } : r).ToList(); if (rows.Count == 0) return; var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var units = rows.Sum(r => r.Kind == "fps" ? 1.9 : r.Kind == "grafico" ? 1.8 : 1); var line = Math.Min(17, (h - 44) / units); var size = line * .72; double wide = Math.Max(rows.Count == 1 ? 92 : 128, line * 9.2), tall = units * line + 14;
            var (left, top) = Side(o.Corner); double x = left ? 14 : w - wide - 14, y = top ? 14 : h - tall - 14; var accent = o.Palette switch { "Branco" => Ink, "Azul" => Light(0x80, 0xB8, 0xFF), "Âmbar" => Light(0xFF, 0xD1, 0x8A), _ => Light(0x6E, 0xE0, 0xB0) };
            d.DrawRoundedRectangle(Plate, null, new(x, y, wide, tall), 6, 6); y += 7;
            FormattedText Ink1(string s, double z, Brush b) => new(s, Time.Pt, FlowDirection.LeftToRight, new Typeface(o.Font), z, b, dpi);
            foreach (var r in rows)
            {
                if (r.Kind == "fps") { var n = Ink1(r.Value, line * 1.5, accent); d.DrawText(n, new(x + 10, y - 1)); var u = Ink1("FPS", size, Soft); d.DrawText(u, new(x + 16 + n.Width, y + n.Baseline - u.Baseline - 1)); y += line * 1.9; continue; }
                if (r.Kind == "grafico")
                {
                    var g = new StreamGeometry(); using (var p = g.Open()) for (var i = 0; i < Frames.Graph.Length; i++) { var q = new Point(x + 10 + (wide - 20) * i / (Frames.Graph.Length - 1), y + line * 1.5 - (Frames.Graph[i] - 6) * line * .24); if (i == 0) p.BeginFigure(q, false, false); else p.LineTo(q, true, true); }
                    g.Freeze(); d.DrawGeometry(null, new Pen(accent, 1.4), g); y += line * 1.8; continue;
                }
                d.DrawText(Ink1(r.Label, size, Soft), new(x + 10, y)); var v = Ink1(r.Value, size, Ink); d.DrawText(v, new(x + wide - 10 - v.Width, y)); y += line;
            }
        }
    }
}
