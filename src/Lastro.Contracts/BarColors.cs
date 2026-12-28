namespace Lastro.Contracts;

/// <summary>A cor de cada valor da barra de tarefas. Uma escala contínua: valores vizinhos têm cores vizinhas, sem degrau.</summary>
public static class BarColors
{
    // Temperatura: o nível vai de 20 a 100 °C. Bateria: de 0 a 100 %
    private static readonly (double At, uint Dark, uint Light)[] Heat =
        [(.15, 0x4FA8FF, 0x1F78DC), (.32, 0x35CFC4, 0x0A8F8A), (.48, 0x6FD66A, 0x2F8F2A), (.62, 0xF2D64B, 0xA88400), (.76, 0xFF9F43, 0xC76300), (.90, 0xFF5A52, 0xC42B1C)];
    private static readonly (double At, uint Dark, uint Light)[] Charge =
        [(.06, 0xFF5A52, 0xC42B1C), (.20, 0xFF9F43, 0xC76300), (.38, 0xF2D64B, 0xA88400), (.62, 0xA6DB5A, 0x5E8E14), (.85, 0x52D07A, 0x1E8A45)];

    // Internet: cores que não existem nas outras duas, porque aqui não há bom nem ruim
    private static readonly (double At, uint Dark, uint Light)[] Down = [(.05, 0x7F8CFF, 0x4350D0), (.9, 0xC09BFF, 0x7A3FD0)], Up = [(.05, 0xD08BFF, 0x8E35C4), (.9, 0xFF86C8, 0xC0307F)];

    public static bool Net(string kind) => kind is "baixa" or "envia";
    public static bool Hot(string kind) => kind is "cpu" or "gpu";

    // 1024 passos prontos por escala: a conta da mistura é cara para refazer a cada ponto do anel
    private static readonly uint[]?[] Ready = new uint[]?[8];
    public static uint Of(string kind, double level, bool light)
    {
        var (s, at) = kind == "baixa" ? (Down, 4) : kind == "envia" ? (Up, 6) : Hot(kind) ? (Heat, 2) : (Charge, 0);
        var t = Ready[at + (light ? 1 : 0)] ??= [.. Enumerable.Range(0, 1025).Select(i => Exact(s, i / 1024.0, light))];
        return t[(int)Math.Round(Math.Clamp(level, 0, 1) * 1024)];
    }
    private static uint Exact((double At, uint Dark, uint Light)[] s, double level, bool light)
    {
        if (level <= s[0].At) return light ? s[0].Light : s[0].Dark;
        for (var i = 1; i < s.Length; i++)
            if (level <= s[i].At) return Mix(light ? s[i - 1].Light : s[i - 1].Dark, light ? s[i].Light : s[i].Dark, (level - s[i - 1].At) / (s[i].At - s[i - 1].At));
        return light ? s[^1].Light : s[^1].Dark;
    }

    /// <summary>Quanto o número deve chamar atenção, de 0 a 1: perto de 85 °C, ou abaixo de 20 % de bateria.</summary>
    public static double Urgent(string kind, double level)
    {
        if (Net(kind)) return 0;
        var t = Math.Clamp(Hot(kind) ? (level - .72) / .12 : (.24 - level) / .12, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Mistura em OKLab: o meio do caminho entre duas cores não fica cinza nem escurece.</summary>
    public static uint Mix(uint a, uint b, double t)
    {
        if (t <= 0) return a; if (t >= 1) return b;
        var (l1, a1, b1) = Lab(a); var (l2, a2, b2) = Lab(b);
        return Rgb(l1 + (l2 - l1) * t, a1 + (a2 - a1) * t, b1 + (b2 - b1) * t);
    }
    private static double Line(uint v) { var c = (v & 0xff) / 255.0; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
    private static uint Byte(double c) => (uint)Math.Clamp(Math.Round(255 * (c <= .0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - .055)), 0, 255);
    private static (double, double, double) Lab(uint c)
    {
        double r = Line(c >> 16), g = Line(c >> 8), b = Line(c);
        double l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b), m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b), s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s, .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }
    private static uint Rgb(double L, double a, double b)
    {
        double l = Math.Pow(L + .3963377774 * a + .2158037573 * b, 3), m = Math.Pow(L - .1055613458 * a - .0638541728 * b, 3), s = Math.Pow(L - .0894841775 * a - 1.2914855480 * b, 3);
        return Byte(4.0767416621 * l - 3.3077115913 * m + .2309699292 * s) << 16 | Byte(-1.2684380046 * l + 2.6097574011 * m - .3413193965 * s) << 8 | Byte(-.0041960863 * l - .7034186147 * m + 1.7076147010 * s);
    }
}
