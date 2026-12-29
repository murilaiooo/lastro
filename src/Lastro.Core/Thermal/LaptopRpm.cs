namespace Lastro.Core.Thermal;

/// <summary>Como cada fabricante de notebook escreve a rotação na resposta do firmware. Só contas; quem pergunta é o componente de sensores.</summary>
public static class LaptopRpm
{
    /// <summary>Rotação que uma ventoinha de notebook pode ter. Fora disto a resposta quer dizer outra coisa.</summary>
    private static int? Sane(long rpm) => rpm is >= 0 and <= 12_000 ? (int)rpm : null;

    /// <summary>Lenovo Legion, LOQ e IdeaPad Gaming: a pergunta leva a peça, o assunto e o número da ventoinha; a resposta já é a rotação.</summary>
    public static uint LenovoAsk(int fan) => 0x04030000u | (uint)(fan + 1);
    public static int? Lenovo(ulong? v) => v is { } x ? Sane((long)Math.Min(x, int.MaxValue)) : null;

    /// <summary>ASUS: processador, placa de vídeo e a do meio. A resposta vem em centenas, com um bit que diz que a peça existe.</summary>
    public static readonly uint[] AsusAsk = [0x00110013, 0x00110014, 0x00110031];
    public static int? Asus(ulong? v) => v is { } x && (x & 0x10000) != 0 && x != 0xFFFFFFFE ? Sane((long)(x & 0xFFFF) * 100) : null;

    /// <summary>Acer Predator e Nitro: a pergunta é "ler sensor" com o número dele. O primeiro byte da resposta é o erro.</summary>
    public static readonly uint[] AcerAsk = [0x0201, 0x0601];
    public static int? Acer(ulong? v) => v is { } x && (x & 0xFF) == 0 ? Sane((long)(x >> 8 & 0xFFFF)) : null;

    /// <summary>MSI: um contador por ventoinha, em 16 bits. O primeiro byte diz se deu certo.</summary>
    public static int?[] Msi(byte[]? b)
    {
        if (b is not { Length: >= 9 } || b[0] == 0) return [];
        return [.. Enumerable.Range(0, 4).Select(i => b[2 * i + 1] << 8 | b[2 * i + 2]).Select(n => n == 0 ? 0 : Sane(480_000 / n))];
    }

    /// <summary>Dell: uma lista de tipo e rotação, que termina em 0xFF.</summary>
    public static int?[] Dell(byte[]? b)
    {
        var l = new List<int?>();
        for (var i = 0; b is not null && i + 2 < b.Length && b[i] != 0xFF && l.Count < 8; i += 3) l.Add(Sane(b[i + 1] | b[i + 2] << 8));
        return [.. l];
    }

    /// <summary>HP: rotação nos bytes 2 e 3 da resposta.</summary>
    public static int? Hp(byte[]? b) => b is { Length: >= 4 } ? Sane(b[2] << 8 | b[3]) : null;
}
