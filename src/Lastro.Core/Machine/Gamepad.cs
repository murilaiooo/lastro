namespace Lastro.Core.Machine;

/// <summary>O que o controle informa neste instante. Alavancas de -1 a 1, com cima positivo. Gatilhos de 0 a 1.</summary>
/// <param name="Down">Os botões apertados, pelo lugar em <see cref="Names"/>.</param>
public sealed record PadState(double LeftX, double LeftY, double RightX, double RightY, double LeftTrigger, double RightTrigger, uint Down, string[] Names)
{
    public bool Is(int i) => (Down >> i & 1) != 0;
}

/// <summary>Contas do teste de controle. Não fala com nenhum aparelho.</summary>
public static class Gamepad
{
    /// <summary>Na ordem dos bits do XInput. Os dois que faltam não existem nele.</summary>
    public static readonly string[] Xbox = ["Cima", "Baixo", "Esquerda", "Direita", "Menu", "Exibir", "Alavanca esquerda", "Alavanca direita", "LB", "RB", "A", "B", "X", "Y"];
    /// <summary>Na ordem em que os controles da Sony numeram os botões no Windows. Os quatro últimos são o direcional.</summary>
    public static readonly string[] Sony = ["Quadrado", "Xis", "Bolinha", "Triângulo", "L1", "R1", "L2", "R2", "Create", "Options", "L3", "R3", "PS", "Touchpad", "Cima", "Baixo", "Esquerda", "Direita"];

    public static PadState FromXInput(ushort buttons, byte lt, byte rt, short lx, short ly, short rx, short ry) =>
        new(Axis(lx), Axis(ly), Axis(rx), Axis(ry), lt / 255d, rt / 255d, (uint)(buttons & 0x3FF | (buttons & 0xF000) >> 2), Xbox);
    private static double Axis(short v) => Math.Max(-1, v / 32767d);

    /// <summary>Controle sem XInput: o Windows entrega eixos de 0 a 65535, botões numerados e o direcional em centésimos de grau.</summary>
    /// <param name="hat">65535 é solto.</param>
    public static PadState FromJoystick(uint x, uint y, uint z, uint r, uint u, uint v, uint buttons, uint hat, bool sony, int count)
    {
        static double A(uint a) => Math.Clamp(a / 32767.5 - 1, -1, 1);
        var n = sony ? 14 : Math.Clamp(count, 1, 28); var names = sony ? Sony : [.. Enumerable.Range(1, n).Select(i => "Botão " + i), "Cima", "Baixo", "Esquerda", "Direita"];
        var down = buttons & (1u << n) - 1;
        if (hat < 36000) { var d = hat / 100d; if (d is > 292 or < 68) down |= 1u << n; if (d is > 112 and < 248) down |= 1u << n + 1; if (d is > 202 and < 338) down |= 1u << n + 2; if (d is > 22 and < 158) down |= 1u << n + 3; }
        return new(A(x), -A(y), A(z), -A(r), sony ? u / 65535d : 0, sony ? v / 65535d : 0, down, names);
    }

    /// <summary>Quanto a alavanca solta fica longe do centro, em %, pela maior das leituras.</summary>
    public static double Drift(IEnumerable<(double X, double Y)> rest) => rest.Select(p => Math.Min(100, Math.Sqrt(p.X * p.X + p.Y * p.Y) * 100)).DefaultIfEmpty(0).Max();
    /// <summary>A Microsoft recomenda que os jogos ignorem 24 % na alavanca esquerda e 27 % na direita. Vale a menor.</summary>
    public const double Dead = 24;
    public static string Verdict(double drift) => drift < 10 ? "Normal" : drift < Dead ? "Folga pequena" : "Folga grande";
}

/// <summary>Um ajuste dentro de um texto do registro no formato "nome=valor;nome=valor;". Os outros nomes passam intactos.</summary>
public static class Inside
{
    public static string? Get(string? all, string name) => (all ?? "").Split(';').Select(p => p.Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0].Trim() == name)?[1].Trim();
    /// <returns>Nulo quando não sobra nada: o valor inteiro sai do registro.</returns>
    public static string? Set(string? all, string name, string? value)
    {
        var l = (all ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList(); var at = l.FindIndex(p => p.Split('=', 2)[0].Trim() == name);
        if (value is null) { if (at >= 0) l.RemoveAt(at); } else if (at >= 0) l[at] = $"{name}={value}"; else l.Add($"{name}={value}");
        return l.Count == 0 ? null : string.Join(';', l) + ";";
    }
}
