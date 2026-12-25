using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>
/// O fundo vivo do Início. A cor é a das luzes de agora, ou a da temperatura quando não há luzes. A força e a pressa seguem o uso do PC.
/// Não mostra número nenhum: quem informa é o texto por cima.
/// </summary>
internal sealed class Sky : Moving
{
    public const string Sea = "Maré", Aurora = "Aurora";
    private const int W = 224, H = 64, Points = 56;
    private readonly WriteableBitmap _b = new(W, H, 96, 96, PixelFormats.Bgr32, null); private readonly byte[] _px = new byte[W * H * 4];
    private readonly double[,] _ink = { { 0, 120, 160 }, { 0, 150, 130 }, { 40, 70, 160 } }, _to = { { 0, 120, 160 }, { 0, 150, 130 }, { 40, 70, 160 } };
    private double _phase, _before = double.NaN, _cpu = .1, _gpu = .1, _asked = -9;
    /// <summary>De 0 a 1.</summary>
    public double Cpu { get; set; } = .1; public double Gpu { get; set; } = .1;
    public static string Kind => UserPrefs.Now.Sky == Aurora ? Aurora : Sea;
    /// <summary>As luzes acesas agora. Nulo usa <see cref="Tint"/>.</summary>
    public LightSetup? Lights { get; set; }
    public FanSpot[] Spots { get; set; } = LightArt.Home;
    public (byte R, byte G, byte B)[] Tint { get; set; } = [(0, 120, 160), (0, 150, 130), (40, 70, 160)];

    public Sky() : base(24) { IsHitTestVisible = false; ClipToBounds = true; AutomationProperties.SetName(this, "Fundo em movimento"); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

    /// <summary>Três cores vivas. Uma luz apagada ou quase preta não apaga a tela: fica um cinza azulado.</summary>
    private void Colors_(double t)
    {
        if (t - _asked is < .5 and >= 0) return; _asked = t;
        (byte R, byte G, byte B)[] now;
        if (Lights is { } s && s.Effect != 0)
        {
            var frame = LightArt.Is(s.Effect) ? LightArt.Frame(s, t, Spots, 6) : [LightPreview.Frame(s, t, 6)];
            var all = frame.SelectMany(f => f).OrderByDescending(c => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))).ToArray(); now = [all[0], all[all.Length / 3], all[all.Length * 2 / 3]];
        }
        else now = Lights is null ? Tint : [(70, 84, 100), (60, 72, 90), (50, 60, 80)];
        for (var k = 0; k < 3; k++)
        {
            var (r, g, b) = now[k % now.Length]; double top = Math.Max(r, Math.Max(g, b)); if (top < 40) (r, g, b, top) = (54, 66, 84, 84);
            var gain = Math.Clamp(235 / top, .8, 3.4); (_to[k, 0], _to[k, 1], _to[k, 2]) = (Math.Min(255, r * gain), Math.Min(255, g * gain), Math.Min(255, b * gain));
        }
    }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 80 || h < 60) return;
        var t = T; var dt = double.IsFinite(_before) && t > _before ? Math.Min(.25, t - _before) : 0; var first = !double.IsFinite(_before); _before = t; Colors_(t);
        // Nada salta: cor, altura e pressa chegam ao valor novo em alguns segundos
        var ease = first ? 1 : 1 - Math.Exp(-dt / 1.6); _cpu += (Math.Clamp(Cpu, 0, 1) - _cpu) * ease; _gpu += (Math.Clamp(Gpu, 0, 1) - _gpu) * ease;
        for (var k = 0; k < 3; k++) for (var c = 0; c < 3; c++) _ink[k, c] += (_to[k, c] - _ink[k, c]) * ease;
        _phase += first ? 7 : dt * (.35 + .9 * Math.Max(_cpu, _gpu));
        d.PushClip(new RectangleGeometry(new(0, 0, w, h), 12, 12));
        Glow(Kind == Aurora); d.DrawImage(_b, new(-w * .01, -h * .02, w * 1.02, h * 1.04));
        if (Kind == Sea) Waves(d, w, h, _ink, _phase, _cpu, _gpu);
        d.Pop();
    }
    /// <summary>A imagem é pequena e cresce com suavização: o desenho não tem detalhe fino, então nada se perde e quase nada custa.</summary>
    private void Glow(bool aurora)
    {
        var p = _phase; Span<double> edge = stackalloc double[4], force = stackalloc double[4]; var use = Math.Max(_cpu, _gpu);
        for (var x = 0; x < W; x++)
        {
            var u = (double)x / W;
            for (var k = 0; k < 4; k++)
            {
                edge[k] = aurora ? .62 + .13 * k - .16 * Math.Sin(u * (3.1 + k * .9) + p * (.32 + k * .07) + k * 2.1) - .07 * Math.Sin(u * 9.3 - p * .5 + k * 1.3) : 1.05;
                force[k] = aurora ? (.62 + .38 * Math.Sin(u * (21 + 7 * k) + 2.2 * Math.Sin(u * 5 + p * .42) + p * (.5 + .2 * k))) * (.55 + .45 * Math.Sin(u * 4.4 - p * .27 + k * 1.9)) * (.62 + .5 * use) : (.55 + .45 * Math.Sin(u * (2.6 + k) + p * .21 + k * 2)) * .42;
            }
            for (var y = 0; y < H; y++)
            {
                double v = (double)y / H, r = 9, g = 11, b = 15;
                for (var k = 0; k < 4; k++)
                {
                    // Borda de baixo nítida e a luz subindo até sumir, como cortina
                    var f = edge[k] - v; var a = f >= 0 ? Math.Exp(-f * (aurora ? 2.6 : 2.1)) : Math.Exp(f * 16); a *= Math.Max(0, force[k]); var c = k % 3;
                    r += _ink[c, 0] * a; g += _ink[c, 1] * a; b += _ink[c, 2] * a;
                }
                var o = (y * W + x) * 4; var grain = ((x * 13 + y * 29) & 7) / 8.0; // esconde os degraus do escuro
                (_px[o], _px[o + 1], _px[o + 2]) = (Tone(b + grain), Tone(g + grain), Tone(r + grain));
            }
        }
        _b.WritePixels(new(0, 0, W, H), _px, W * 4, 0);
        static byte Tone(double x) => (byte)(255 * (1 - Math.Exp(-x / 165))); // luz somada clareia sem estourar
    }
    internal static void Waves(DrawingContext d, double w, double h, double[,] _ink, double _phase, double _cpu, double _gpu)
    {
        for (var k = 0; k < 6; k++)
        {
            double back = 1 - k / 5.0, use = k % 2 == 0 ? _cpu : _gpu, level = h * (.94 - .13 * back * 2.1 - .3 * use), tall = h * (.045 + .05 * back + .07 * use);
            var c = k % 3; var ink = Color.FromRgb((byte)_ink[c, 0], (byte)_ink[c, 1], (byte)_ink[c, 2]); var at = new Point[Points + 1]; var top = h;
            for (var i = 0; i <= Points; i++)
            {
                var u = (double)i / Points; var y = level + tall * (Math.Sin(u * (4.2 + k * .7) + _phase * (.55 + .12 * k) + k * 1.7) + .45 * Math.Sin(u * (9.5 - k * .6) - _phase * (.4 + .06 * k) + k)); at[i] = new(u * w, y); top = Math.Min(top, y);
            }
            StreamGeometry body = new(), crest = new();
            using (var g = body.Open()) { g.BeginFigure(new(0, h + 2), true, true); g.LineTo(at[0], false, false); g.PolyLineTo(at.Skip(1).ToArray(), false, true); g.LineTo(new(w, h + 2), false, false); }
            using (var g = crest.Open()) { g.BeginFigure(at[0], false, false); g.PolyLineTo(at.Skip(1).ToArray(), true, true); }
            body.Freeze(); crest.Freeze();
            var fill = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, top), EndPoint = new(0, h), GradientStops = { new(Color.FromArgb((byte)(165 - 80 * back), ink.R, ink.G, ink.B), 0), new(Color.FromArgb((byte)(70 - 30 * back), (byte)(ink.R * .35), (byte)(ink.G * .35), (byte)(ink.B * .4)), 1) } }; fill.Freeze();
            byte Up(byte x) => (byte)(x + (255 - x) * .45); var line = new Pen(Disc.Solid(Up(ink.R), Up(ink.G), Up(ink.B), (byte)(245 - 140 * back)), 2.2 - 1 * back); line.Freeze();
            d.DrawGeometry(fill, null, body); d.DrawGeometry(null, line, crest);
        }
    }
}

/// <summary>A marca na barra de cima, com a maré se mexendo. Para junto com as outras animações.</summary>
internal sealed class Emblem : Moving
{
    public Emblem(double tall) : base(15) { (Height, Width) = (tall, tall * Brand.Wide / Brand.Tall); IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext d) => Brand.Draw(d, Height / Brand.Tall, (Brush)FindResource("Ink"), Theme.Dark, T);
}

/// <summary>A mesma água do Início, mais baixa e na cor da área, atrás do título de cada tela. É só vetor, sem imagem recalculada.</summary>
internal sealed class Crest : Moving
{
    private readonly string[] _keys; private readonly double _seed; private double[,]? _ink; private Brush? _back;
    public Crest(double seed, params string[] inks) : base(15) { (_seed, _keys) = (seed, inks); IsHitTestVisible = false; ClipToBounds = true; }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 80 || h < 30) return;
        if (_ink is null)
        {
            _ink = new double[3, 3];
            for (var k = 0; k < 3; k++) { var c = (TryFindResource(_keys[k % _keys.Length]) as SolidColorBrush)?.Color ?? Colors.SlateGray; var dim = k >= _keys.Length ? .72 : 1; (_ink[k, 0], _ink[k, 1], _ink[k, 2]) = (c.R * dim, c.G * dim, c.B * dim); }
            Color Soft(int k, double by) => Color.FromRgb((byte)(8 + _ink[k, 0] * by), (byte)(9 + _ink[k, 1] * by), (byte)(12 + _ink[k, 2] * by));
            _back = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, .6), GradientStops = { new(Soft(0, .02), .2), new(Soft(0, .26), .75), new(Soft(1, .34), 1) } }; _back.Freeze();
        }
        d.PushClip(new RectangleGeometry(new(0, 0, w, h), 12, 12)); d.DrawRectangle(_back, null, new(0, 0, w, h)); Sky.Waves(d, w, h, _ink, _seed + T * .4, .22, .16); d.Pop();
    }
}
