namespace Lastro.Core.Thermal;

/// <summary>Os registros do controlador embutido, um byte por vez. Quem implementa fala com a placa ou simula.</summary>
public interface IEcBus
{
    /// <summary>Reserva o barramento para uma conversa inteira. Outros programas de monitoramento respeitam a mesma trava.</summary>
    bool Enter(int ms);
    void Leave();
    byte Read(ushort address);
    void Write(ushort address, byte value);
    void Pause(int ms);
    long Ms { get; }
    /// <summary>Destranca a janela do chip outra vez, com o barramento já reservado. Falso onde não existe tranca.</summary>
    bool Reopen() => false;
}

/// <param name="Temps">°C. NaN quando o chip não tem aquela leitura.</param>
/// <param name="Rpm">−1 quando o medidor deu um valor impossível.</param>
/// <param name="Duty">O que sai no pino, de 0 a 255.</param>
/// <param name="Command">O último valor pedido por um programa. No modo da placa-mãe ele não vale nada.</param>
/// <param name="Manual">Um bit por canal: 1 é comandado por programa, 0 é a placa-mãe.</param>
/// <param name="DutyInAuto">Falso quando, no automático, o chip não diz a velocidade de agora.</param>
public sealed record EcReading(double[] Temps, int[] Rpm, byte[] Duty, byte[] Command, byte Manual, bool DutyInAuto = true);

/// <summary>Onde fica cada canal nos chips NCT668x. A conversa é a mesma; os endereços mudam com a variante.</summary>
/// <param name="Mode">Registro e bit que entregam o canal a um programa.</param>
public sealed record EcMap(string Id, string[] Names, ushort[] Fan, ushort[] Out, ushort[] Command, (ushort At, byte Bit)[] Mode, bool Proven, string? ReadOnly = null)
{
    private static ushort[] Run(int from, int step) => [.. Enumerable.Range(0, 8).Select(i => (ushort)(from + step * i))];
    private static (ushort, byte)[] Bits(ushort at) => [.. Enumerable.Range(0, 8).Select(i => (at, (byte)(1 << i)))];
    private static readonly string[] Msi = ["Processador", "Bomba", "Gabinete 1", "Gabinete 2", "Gabinete 3", "Gabinete 4", "Gabinete 5", "Gabinete 6"], Plain = [.. Enumerable.Range(1, 8).Select(i => $"Conector {i}")];
    /// <summary>A placa em que o mapa foi conferido, peça por peça.</summary>
    public static readonly EcMap Listed = new("nct6687d", Msi, Run(0x140, 2), Run(0x160, 1), Run(0xA28, 1), Bits(0xA00), true);
    /// <summary>MSI das séries 800: processador e bomba no lugar de sempre, e as de gabinete em outra parte do chip, de trás para a frente.</summary>
    private static readonly EcMap Series800 = new("nct6687dr", Msi, [0x140, 0x142, 0x15E, 0x15C, 0x15A, 0x158, 0x156, 0x154], [0x160, 0x161, 0xE05, 0xE04, 0xE03, 0xE02, 0xE01, 0xE00],
        [0xA28, 0xA29, 0x265, 0x264, 0x263, 0x262, 0x261, 0x260], [(0xA00, 1), (0xA00, 2), (0x80F, 0x80), (0x80F, 0x40), (0x80F, 0x20), (0x80F, 0x10), (0x80F, 8), (0x80F, 4)], false);

    public static EcMap Of(ChipModel m, string? maker, string? board)
    {
        if (Nct6687.Supported(maker, board)) return Listed;
        if (m.Id != Nct6687.ChipId || maker?.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase) != true)
            return Listed with { Id = m.Name, Names = Plain, Proven = false, ReadOnly = "Nesta placa o fabricante não documenta como devolver a ventoinha depois. O Lastro só mostra os números" };
        return new[] { "B840", "B850", "B860", "X870", "Z890" }.Any(x => board?.Contains(x, StringComparison.OrdinalIgnoreCase) == true) ? Series800 : Listed with { Proven = false };
    }
}

/// <summary>
/// Nuvoton NCT6687D e parentes. O mapa foi conferido em peça real só na MSI MAG B650 TOMAHAWK WIFI (MS-7D75).
/// A troca de velocidade é uma conversa: pede a configuração, espera o chip abrir, escreve, fecha e confere se ele aceitou.
/// Toda espera tem limite, e nada conta como feito sem reler o registro.
/// </summary>
public sealed class Nct6687(IEcBus bus, EcMap map) : IBoardChip
{
    public Nct6687(IEcBus bus) : this(bus, EcMap.Listed) { }
    public string Id => map.Id;
    int IBoardChip.Channels => Channels;
    public string[] FanNames => map.Names;
    public string[] TempNames { get; } = [CpuName, "Placa-mãe", "Reguladores (VRM)", "Chipset", "Soquete do processador", "Entrada 5 do chip (não confirmada)", "Conector M.2 1"];
    public bool Proven => map.Proven;
    public string? ReadOnly => map.ReadOnly;
    /// <summary>A curva da placa continua no chip, e limpar o bit basta para ela voltar: não há o que guardar.</summary>
    public string Undo { get => ""; set { } }
    public bool Remember(int channel) => true;
    public const int Channels = 8, Sensors = 7;
    /// <summary>A mesma peça medida pela placa-mãe, por outro barramento.</summary>
    public const string CpuName = "Processador (sensor da placa)";
    /// <summary>Identificação do chip nos registros 0x20 e 0x21.</summary>
    public const ushort ChipId = 0xD592;
    private const ushort Temp = 0x100, Monitor = 0x180, Mode = 0xA00, Request = 0xA01, Status = 0xCF8;
    private const byte Ask = 0x80, Done = 0x40, Phase = 0x08, Invalid = 0x10, Checked = 0x20, Locked = 0x40;
    public const int BusMs = 500, WaitMs = 1000;

    /// <summary>
    /// A placa em que este mapa foi conferido, peça por peça. Nas outras o comando também funciona, mas a tela diz que falta a prova.
    /// </summary>
    public static bool Supported(string? maker, string? board) =>
        maker?.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase) == true && board?.Contains("MS-7D75", StringComparison.OrdinalIgnoreCase) == true;

    public static byte ToByte(double pct) => (byte)Math.Round(Math.Clamp(pct, 0, 100) * 2.55, MidpointRounding.AwayFromZero);
    public static double ToPct(byte v) => Math.Round(v / 2.55, 1);

    private T Session<T>(Func<T> talk)
    {
        if (!bus.Enter(BusMs)) throw new TimeoutException("Outro programa está segurando o barramento da placa-mãe");
        try { return talk(); } finally { bus.Leave(); }
    }

    public EcReading Read() => Session(() =>
    {
        var manual = Hands();
        // Barramento solto responde tudo em 1. Nenhum estado normal do chip tem estes dois juntos.
        if (bus.Read(Mode) == 0xFF && bus.Read(Status) == 0xFF) throw new InvalidDataException("O chip da placa-mãe não respondeu");
        if ((bus.Read(Monitor) & 0x80) == 0) throw new InvalidDataException("O monitoramento do chip da placa-mãe está desligado");
        var t = new double[Sensors]; var rpm = new int[Channels]; var duty = new byte[Channels]; var cmd = new byte[Channels];
        for (var i = 0; i < Sensors; i++)
        {
            var whole = (sbyte)bus.Read((ushort)(Temp + 2 * i));
            var half = bus.Read((ushort)(Temp + 2 * i + 1)) >> 7;
            t[i] = whole is <= 0 or >= 127 ? double.NaN : whole + half * .5;
        }
        for (var i = 0; i < Channels; i++)
        {
            var v = bus.Read(map.Fan[i]) << 8 | bus.Read((ushort)(map.Fan[i] + 1));
            rpm[i] = v < 20_000 ? v : -1;
            duty[i] = bus.Read(map.Out[i]);
            cmd[i] = bus.Read(map.Command[i]);
        }
        return new EcReading(t, rpm, duty, cmd, manual);
    });

    /// <summary>
    /// Tensões, só leitura, numa conversa à parte: se falhar, as ventoinhas nem percebem. Só entram as linhas em que as fontes públicas concordam
    /// sobre o registro e o divisor. As demais existem no chip, mas ninguém confirma o que medem nesta placa.
    /// </summary>
    public static readonly (string Name, ushort At, int Times, double Least, double Most)[] Rails =
        [("Linha de 12 V", 0x120, 12, 9, 15), ("Linha de 5 V", 0x122, 5, 3.75, 6.25), ("Linha de 3,3 V", 0x130, 1, 2.5, 4.1), ("Núcleos do processador", 0x128, 1, .2, 2), ("Controlador de memória (SoC)", 0x124, 1, .2, 2), ("Memória", 0x126, 2, .8, 2)];
    /// <returns>Volts, na ordem de <see cref="Rails"/>. NaN quando o valor não faz sentido para a linha.</returns>
    public double[] Volts() => Session(() =>
    {
        if (bus.Read(Mode) == 0xFF && bus.Read(Status) == 0xFF) throw new InvalidDataException("O chip da placa-mãe não respondeu");
        return Rails.Select(r => { var v = (bus.Read(r.At) << 4 | bus.Read((ushort)(r.At + 1)) >> 4) * r.Times / 1000.0; return v >= r.Least && v <= r.Most ? v : double.NaN; }).ToArray();
    });

    private bool Until(Func<bool> ok)
    {
        var end = bus.Ms + WaitMs;
        while (!ok()) { if (bus.Ms >= end) return false; bus.Pause(1); }
        return true;
    }
    private bool IsOpen() => (bus.Read(Status) & (Phase | Locked)) == Phase;
    private bool Begin()
    {
        if (IsOpen()) return true;
        if (!Until(() => (bus.Read(Status) & Phase) == 0 && (bus.Read(Request) & Ask) == 0)) return false;
        bus.Write(Request, Ask);
        if (Until(IsOpen)) return true;
        bus.Write(Request, Done); // não deixa um pedido aberto para trás
        return false;
    }
    private bool Commit()
    {
        if (!IsOpen()) return false;
        bus.Write(Request, Done);
        byte s = 0;
        return Until(() => ((s = bus.Read(Status)) & Checked) != 0) && (s & Invalid) == 0 && (s & Locked) != 0;
    }

    /// <summary>Assume um canal e fixa a velocidade. Falso quando o chip não confirmou: aí é preciso devolver.</summary>
    public bool Set(int channel, byte value) => Session(() =>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        var (reg, bit) = map.Mode[channel]; var at = map.Command[channel];
        if (!Begin()) return false;
        // Nada disto vale até o fechamento: o canal não passa por um valor antigo no meio
        var mode = bus.Read(reg);
        if ((mode & bit) == 0) bus.Write(reg, (byte)(mode | bit));
        if (bus.Read(at) != value) bus.Write(at, value);
        return Commit() && (bus.Read(reg) & bit) != 0 && bus.Read(at) == value;
    });

    /// <summary>
    /// Devolve os canais à placa-mãe. Não depende de nada guardado, então serve também para limpar o que um programa morto deixou.
    /// Verdadeiro só quando o chip mostra os canais de volta no modo automático.
    /// </summary>
    public bool Release(byte channels) => channels == 0 || Session(() =>
    {
        var parts = Enumerable.Range(0, Channels).Where(i => (channels >> i & 1) != 0).GroupBy(i => map.Mode[i].At).Select(g => (At: g.Key, Bits: (byte)g.Sum(i => map.Mode[i].Bit))).ToArray();
        bool Free() => parts.All(p => (bus.Read(p.At) & p.Bits) == 0);
        bool Clear() { foreach (var (at, bits) in parts) { var m = bus.Read(at); if ((m & bits) != 0) bus.Write(at, (byte)(m & ~bits)); } return Free(); }
        if (Clear()) { bus.Pause(20); if (Free()) return true; }
        for (var i = 0; i < 2; i++)
        {
            if (!Begin()) continue;
            Clear();
            Commit();
            if (Free()) return true;
        }
        return false;
    });

    /// <summary>Barato: só os registros de modo.</summary>
    public byte Manual() => Session(Hands);
    private byte Hands()
    {
        byte all = 0; ushort at = 0; byte v = 0;
        for (var i = 0; i < Channels; i++) { if (map.Mode[i].At != at) v = bus.Read(at = map.Mode[i].At); if ((v & map.Mode[i].Bit) != 0) all |= (byte)(1 << i); }
        return all;
    }
}

/// <summary>Quem comanda um canal, pelo que o chip mostra e pelo que nós escrevemos.</summary>
public static class EcOwner
{
    /// <param name="wrote">O último valor que o Lastro escreveu e o chip confirmou. Nulo quando não é nosso.</param>
    public static ControlOwner Of(bool manual, byte command, byte? wrote) =>
        !manual ? ControlOwner.Firmware : wrote is { } w && w == command ? ControlOwner.Lastro : ControlOwner.Other;
}
