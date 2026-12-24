namespace Lastro.Core.Thermal;

/// <summary>O que o processo vigia sabe: quais canais estão com o Lastro e quando foi o último sinal de vida.</summary>
/// <param name="Board">Um bit por canal da placa-mãe.</param>
/// <param name="Gpu">Um bit por ventoinha da placa de vídeo.</param>
public readonly record struct Held(byte Board, byte Gpu)
{
    public bool None => Board == 0 && Gpu == 0;
    public string Text => $"{Board:X2}{Gpu:X2}";
    public static Held? Parse(string? s) =>
        s is { Length: 4 } && byte.TryParse(s.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out var b) && byte.TryParse(s.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g) ? new(b, g) : null;
}

public enum WatchVerdict { Wait, Rescue, Leave }

/// <summary>
/// A decisão do vigia, sem processo nem hardware. Silêncio ou canal fechado com ventoinha emprestada: devolver.
/// Canal fechado sem nada emprestado: ir embora.
/// </summary>
public sealed class WatchRule(long now, int silenceMs = WatchRule.SilenceMs)
{
    /// <summary>Maior que a pior conversa com o chip (cerca de 3 s) e curto o bastante para a peça não esquentar.</summary>
    public const int SilenceMs = 6000;
    private long _last = now;
    public Held Held { get; private set; }
    public void Beat(Held held, long at) => (Held, _last) = (held, at);
    /// <param name="closed">O outro lado fechou o canal ou o processo terminou.</param>
    public WatchVerdict Decide(long at, bool closed) =>
        closed ? Held.None ? WatchVerdict.Leave : WatchVerdict.Rescue : !Held.None && at - _last >= silenceMs ? WatchVerdict.Rescue : WatchVerdict.Wait;
}
