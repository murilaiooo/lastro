using System.Runtime.InteropServices;

namespace Lastro.Overlay;

/// <summary>
/// Desenho em memória para janela em camadas: pixels BGRA pré-multiplicados.
/// O texto sai do GDI em tons de cinza (sem ClearType, que mancharia a transparência) e vira cobertura da cor escolhida.
/// Nada de biblioteca de fora: GDI e user32, que já estão no Windows.
/// </summary>
internal sealed unsafe class Surface : IDisposable
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public nint Dc { get; }
    private nint _bmp, _old;
    private uint* _px;
    private readonly Dictionary<(int Px, int Weight, string Face), nint> _fonts = [];

    public Surface() { Dc = CreateCompatibleDC(0); }

    public void Resize(int w, int h)
    {
        if (w == Width && h == Height && _bmp != 0) return;
        if (_bmp != 0) { SelectObject(Dc, _old); DeleteObject(_bmp); }
        var bi = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
        _bmp = CreateDIBSection(Dc, ref bi, 0, out var bits, 0, 0);
        _px = (uint*)bits;
        _old = SelectObject(Dc, _bmp);
        (Width, Height) = (w, h);
    }

    public uint Pixel(int x, int y) => _px[y * Width + x];

    public void Clear() => new Span<uint>(_px, Width * Height).Clear();

    /// <summary>Retângulo de cantos redondos, com borda suavizada.</summary>
    public void FillRound(int x0, int y0, int w, int h, float r, uint rgb, byte alpha)
    {
        for (var y = Math.Max(0, y0); y < Math.Min(Height, y0 + h); y++)
            for (var x = Math.Max(0, x0); x < Math.Min(Width, x0 + w); x++)
            {
                // Distância até o canto arredondado: cobertura de 0 a 1 na borda
                var dx = Math.Max(Math.Max(x0 + r - (x + 0.5f), x + 0.5f - (x0 + w - r)), 0);
                var dy = Math.Max(Math.Max(y0 + r - (y + 0.5f), y + 0.5f - (y0 + h - r)), 0);
                var cover = Math.Clamp(r + 0.5f - MathF.Sqrt(dx * dx + dy * dy), 0, 1);
                if (cover > 0) Blend(x, y, rgb, (byte)(alpha * cover));
            }
    }

    /// <summary>Anel que começa no alto e gira no sentido do relógio, com pontas redondas e borda suavizada.</summary>
    /// <param name="part">Quanto do anel, de 0 a 1.</param>
    /// <param name="color">A cor em cada ponto do trecho aceso, de 0, o começo, a 1, a ponta.</param>
    public void Ring(float cx, float cy, float r, float thick, double part, Func<double, uint> color, byte alpha)
    {
        if (part <= 0) return;
        var end = Math.Min(1, part) * 2 * Math.PI; var half = thick / 2;
        float inner = Math.Max(0, r - half - 1), outer = r + half + 1; (inner, outer) = (inner * inner, outer * outer);
        (float X, float Y) tip = (cx + r * (float)Math.Sin(end), cy - r * (float)Math.Cos(end));
        for (var y = Math.Max(0, (int)(cy - r - thick)); y < Math.Min(Height, (int)(cy + r + thick) + 1); y++)
            for (var x = Math.Max(0, (int)(cx - r - thick)); x < Math.Min(Width, (int)(cx + r + thick) + 1); x++)
            {
                float px = x + .5f - cx, py = y + .5f - cy; var near = px * px + py * py;
                if (near < inner || near > outer) continue; // o miolo e os cantos não custam nada
                var angle = Math.Atan2(px, -py); if (angle < 0) angle += 2 * Math.PI;
                var d = Math.Abs(MathF.Sqrt(near) - r);
                if (part < 1 && angle > end) d = Math.Min(Dist(px, py + r), Dist(px - (tip.X - cx), py - (tip.Y - cy)));
                var cover = Math.Clamp(half + .5f - d, 0, 1);
                if (cover > 0) Blend(x, y, color(angle <= end ? angle / end : angle > end + (2 * Math.PI - end) / 2 ? 0 : 1), (byte)(alpha * cover));
            }
        static float Dist(float a, float b) => MathF.Sqrt(a * a + b * b);
    }

    public void Fill(int x0, int y0, int w, int h, uint rgb, byte alpha)
    {
        for (var y = Math.Max(0, y0); y < Math.Min(Height, y0 + h); y++)
            for (var x = Math.Max(0, x0); x < Math.Min(Width, x0 + w); x++) Blend(x, y, rgb, alpha);
    }

    private void Blend(int x, int y, uint rgb, byte a)
    {
        if (a == 0) return;
        ref var d = ref _px[y * Width + x];
        uint inv = (uint)(255 - a);
        uint sb = (rgb & 0xff) * a / 255, sg = (rgb >> 8 & 0xff) * a / 255, sr = (rgb >> 16 & 0xff) * a / 255;
        uint db = d & 0xff, dg = d >> 8 & 0xff, dr = d >> 16 & 0xff, da = d >> 24;
        d = (sb + db * inv / 255) | (sg + dg * inv / 255) << 8 | (sr + dr * inv / 255) << 16 | (a + da * inv / 255) << 24;
    }

    public nint Font(int px, int weight, string face = "Segoe UI")
    {
        if (_fonts.TryGetValue((px, weight, face), out var f)) return f;
        // Segoe UI tem algarismos de largura igual: o número muda sem a linha tremer
        f = CreateFontW(-px, 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 4 /* ANTIALIASED_QUALITY */, 0, face);
        return _fonts[(px, weight, face)] = f;
    }

    public (int W, int H) Measure(string text, nint font)
    {
        var old = SelectObject(Dc, font);
        GetTextExtentPoint32W(Dc, text, text.Length, out var size);
        SelectObject(Dc, old);
        return (size.Cx, size.Cy);
    }

    /// <summary>Escreve em branco num trecho limpo e converte a cobertura na cor pedida, por cima do que já está desenhado.</summary>
    public void Text(string text, nint font, int x, int y, uint rgb)
    {
        var (w, h) = Measure(text, font);
        if (w <= 0) return;
        var x0 = Math.Max(0, x); var y0 = Math.Max(0, y); var x1 = Math.Min(Width, x + w + 2); var y1 = Math.Min(Height, y + h);
        if (x1 <= x0 || y1 <= y0) return;
        // Guarda o fundo, escreve num trecho preto, lê a cobertura e devolve o fundo misturado com a cor
        var saved = new uint[(x1 - x0) * (y1 - y0)];
        for (var j = y0; j < y1; j++) for (var i = x0; i < x1; i++) { saved[(j - y0) * (x1 - x0) + i - x0] = _px[j * Width + i]; _px[j * Width + i] = 0; }
        var old = SelectObject(Dc, font);
        SetBkMode(Dc, 1); SetTextColor(Dc, 0xFFFFFF);
        TextOutW(Dc, x, y, text, text.Length);
        SelectObject(Dc, old);
        GdiFlush();
        for (var j = y0; j < y1; j++)
            for (var i = x0; i < x1; i++)
            {
                var cover = (byte)(_px[j * Width + i] >> 8 & 0xff);
                _px[j * Width + i] = saved[(j - y0) * (x1 - x0) + i - x0];
                Blend(i, j, rgb, cover);
            }
    }

    private const int Fine = 4;
    private Surface? _fine;
    private readonly Dictionary<(string, int, int, string), double> _widths = [];
    private readonly Dictionary<(string, int, int, string, int, int), (byte[] Cover, int W, int H)> _soft = [];
    public double SoftWidth(string text, double px, int weight, string face)
    {
        var key = (text, (int)Math.Round(px * Fine), weight, face);
        if (_widths.TryGetValue(key, out var w)) return w;
        if (_widths.Count > 500) _widths.Clear();
        return _widths[key] = (_fine ??= new()).Measure(text, _fine.Font(key.Item2, weight, face)).W / (double)Fine;
    }

    /// <summary>Texto desenhado quatro vezes maior e reduzido: em tamanho pequeno, letras e ícones saem com o traço por igual. O resultado fica guardado.</summary>
    /// <param name="cy">O meio da linha. A posição aceita fração de pixel.</param>
    public void Soft(string text, double px, int weight, string face, double x, double cy, uint rgb)
    {
        var size = (int)Math.Round(px * Fine); var big = _fine ??= new(); var font = big.Font(size, weight, face); var (tw, th) = big.Measure(text, font);
        if (tw <= 0) return;
        int x0 = (int)Math.Floor(x), dx = (int)((x - x0) * Fine); double top = cy - th / 2.0 / Fine; int y0 = (int)Math.Floor(top), dy = (int)((top - y0) * Fine);
        var key = (text, size, weight, face, dx, dy);
        if (!_soft.TryGetValue(key, out var m))
        {
            int w = (tw + dx) / Fine + 2, h = (th + dy) / Fine + 1; var cover = new byte[w * h];
            big.Resize(w * Fine, h * Fine); big.Clear(); big.Text(text, font, dx, dy, 0xFFFFFF);
            for (var j = 0; j < h; j++)
                for (var i = 0; i < w; i++)
                {
                    uint sum = 0; for (var b = 0; b < Fine; b++) for (var a = 0; a < Fine; a++) sum += big.Pixel(i * Fine + a, j * Fine + b) >> 24;
                    cover[j * w + i] = (byte)(sum / (Fine * Fine));
                }
            if (_soft.Count > 200) _soft.Clear();
            _soft[key] = m = (cover, w, h);
        }
        for (var j = Math.Max(0, -y0); j < m.H && y0 + j < Height; j++)
            for (var i = Math.Max(0, -x0); i < m.W && x0 + i < Width; i++) Blend(x0 + i, y0 + j, rgb, m.Cover[j * m.W + i]);
    }

    public void Dispose()
    {
        _fine?.Dispose();
        foreach (var f in _fonts.Values) DeleteObject(f);
        if (_bmp != 0) { SelectObject(Dc, _old); DeleteObject(_bmp); }
        DeleteDC(Dc);
    }

    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, XPels, YPels, Used, Important; public uint Color0; }
    [StructLayout(LayoutKind.Sequential)] private struct SizeStruct { public int Cx, Cy; }
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo bi, int usage, out nint bits, nint section, int offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint o);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string s, int n, out SizeStruct size);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool TextOutW(nint dc, int x, int y, string s, int n);
    [DllImport("gdi32")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32")] private static extern bool GdiFlush();
}
