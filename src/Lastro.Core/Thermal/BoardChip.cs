namespace Lastro.Core.Thermal;

/// <summary>Um chip de ventoinhas de placa-mãe. A conversa muda de família para família; o que o resto do Lastro precisa é sempre isto.</summary>
public interface IBoardChip
{
    /// <summary>Entra na chave dos sensores e na impressão das peças: não muda entre versões.</summary>
    string Id { get; }
    int Channels { get; }
    string[] FanNames { get; }
    string[] TempNames { get; }
    /// <summary>Já comandou ventoinha de verdade, numa peça real. Falso: o mapa vem de fontes públicas, e a tela diz isso.</summary>
    bool Proven { get; }
    /// <summary>Por que o Lastro só lê este chip. Nulo quando pode comandar.</summary>
    string? ReadOnly { get; }
    /// <summary>A menor velocidade que o Lastro pede numa peça nunca conferida.</summary>
    double MinPct => 30;
    /// <summary>O chip garante que as ventoinhas existem, mesmo paradas. Falso: conector que nunca girou pode estar vazio.</summary>
    bool Fitted => false;
    EcReading Read();
    byte Manual();
    /// <summary>Guarda como a placa deixou o canal, antes do primeiro comando. Falso: a placa já o tem fixo, e não há automático para devolver.</summary>
    bool Remember(int channel);
    /// <summary>O que <see cref="Remember"/> guardou, em texto. Vai ao disco, para outro processo poder devolver.</summary>
    string Undo { get; set; }
    bool Set(int channel, byte value);
    /// <returns>Verdadeiro só quando o chip mostra os canais de volta no automático.</returns>
    bool Release(byte channels);
}

/// <summary>Como a placa deixou cada canal: até quatro bytes por canal, em texto "canal=bytes".</summary>
public sealed class UndoNotes(int size)
{
    private readonly SortedDictionary<int, byte[]> _by = [];
    public byte[]? this[int channel] => _by.GetValueOrDefault(channel);
    public void Keep(int channel, params byte[] was) => _by.TryAdd(channel, was);
    public void Drop(int channel) => _by.Remove(channel);
    public string Text
    {
        get => string.Join(' ', _by.Select(x => $"{x.Key}={Convert.ToHexString(x.Value)}"));
        set
        {
            _by.Clear();
            foreach (var one in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (one.Split('=') is [var c, var h] && int.TryParse(c, out var i) && i is >= 0 and < 8 && h.Length == 2 * size && h.All(char.IsAsciiHexDigit)) _by[i] = Convert.FromHexString(h);
        }
    }
}

public enum ChipFamily { Unknown, NuvotonEc, NuvotonBank, Ite }

/// <param name="Port">Como se chega aos registros.</param>
/// <param name="Locked">O chip nasce com a janela de leitura trancada, e é preciso destrancar antes.</param>
public sealed record ChipModel(ushort Id, string Name, ChipFamily Port, int Fans, bool Locked = false);

/// <summary>
/// Os chips que o Lastro reconhece. Os números de identificação e os mapas vêm de documentação e projetos públicos, citados em NOTICE.
/// Chip fora daqui não é tocado.
/// </summary>
public static class BoardChips
{
    private static readonly ChipModel[] Known =
    [
        new(0xC732, "nct6683d", ChipFamily.NuvotonEc, 8), new(0xD440, "nct6686d", ChipFamily.NuvotonEc, 8), new(0xD441, "nct6686d", ChipFamily.NuvotonEc, 8), new(Nct6687.ChipId, "nct6687d", ChipFamily.NuvotonEc, 8),
        new(0xC803, "nct6791d", ChipFamily.NuvotonBank, 6, true), new(0xC911, "nct6792d", ChipFamily.NuvotonBank, 6, true), new(0xC913, "nct6792da", ChipFamily.NuvotonBank, 6, true),
        new(0xD121, "nct6793d", ChipFamily.NuvotonBank, 6, true), new(0xD352, "nct6795d", ChipFamily.NuvotonBank, 6, true), new(0xD423, "nct6796d", ChipFamily.NuvotonBank, 6, true),
        new(0xD42A, "nct6796dr", ChipFamily.NuvotonBank, 7, true), new(0xD42B, "nct6798d", ChipFamily.NuvotonBank, 7, true), new(0xD451, "nct6797d", ChipFamily.NuvotonBank, 7, true),
        new(0xD802, "nct6799d", ChipFamily.NuvotonBank, 7, true), new(0xD806, "nct6701d", ChipFamily.NuvotonBank, 7, true),
        new(0x8620, "it8620e", ChipFamily.Ite, 5), new(0x8628, "it8628e", ChipFamily.Ite, 6), new(0x8686, "it8686e", ChipFamily.Ite, 5), new(0x8688, "it8688e", ChipFamily.Ite, 5),
        new(0x8689, "it8689e", ChipFamily.Ite, 6), new(0x8696, "it8696e", ChipFamily.Ite, 6), new(0x8728, "it8728f", ChipFamily.Ite, 3),
    ];
    public static ChipModel? Of(int id) => (id & 0xFFF0) == 0xC560 ? new((ushort)id, "nct6779d", ChipFamily.NuvotonBank, 5) : Known.FirstOrDefault(c => c.Id == id);

    public static IBoardChip Open(ChipModel m, IEcBus bus, string? maker, string? board) => m.Port switch
    {
        ChipFamily.NuvotonEc => new Nct6687(bus, EcMap.Of(m, maker, board)),
        ChipFamily.NuvotonBank => new Nct679x(bus, m),
        ChipFamily.Ite => new Ite87(bus, m),
        _ => throw new NotSupportedException("Chip desconhecido"),
    };
}
