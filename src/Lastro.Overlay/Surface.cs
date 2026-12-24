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

    public void Dispose()
    {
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
