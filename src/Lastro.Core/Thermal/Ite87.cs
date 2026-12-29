namespace Lastro.Core.Thermal;

/// <summary>
/// ITE IT8620E a IT8696E, comuns em placas Gigabyte. No registro de cada canal, o bit 7 diz quem manda: ligado é a curva da placa.
/// Os outros bits escolhem de que sensor a curva da placa depende, então são guardados e repostos inteiros.
/// Placas Gigabyte mais novas têm um segundo controlador que pode desfazer o comando. O Lastro não o desliga: percebe que a ventoinha não obedece e sai.
/// </summary>
public sealed class Ite87(IEcBus bus, ChipModel model) : IBoardChip
{
    private const byte Config = 0x00, Bank = 0x06, Vendor = 0x58, Wide = 0x0C, Main = 0x13, Auto = 0x80;
    private static readonly byte[] Low = [0x0D, 0x0E, 0x0F, 0x80, 0x82, 0x4C], High = [0x18, 0x19, 0x1A, 0x81, 0x83, 0x4D], Control = [0x15, 0x16, 0x17, 0x7F, 0xA7, 0xAF], Duty = [0x63, 0x6B, 0x73, 0x7B, 0xA3, 0xAB];
    private readonly bool _banks = model.Id is 0x8689 or 0x8696;
    private readonly UndoNotes _undo = new(3);
    public string Id => model.Name;
    public int Channels => model.Fans;
    public string[] FanNames { get; } = [.. Enumerable.Range(1, model.Fans).Select(i => $"Conector {i}")];
    public string[] TempNames { get; } = ["Placa-mãe, sensor 1 (não confirmada)", "Placa-mãe, sensor 2 (não confirmada)", "Placa-mãe, sensor 3 (não confirmada)"];
    public bool Proven => false;
    public string? ReadOnly => null;
    public string Undo { get => _undo.Text; set => _undo.Text = value; }

    private T Session<T>(Func<T> talk)
    {
        if (!bus.Enter(Nct6687.BusMs)) throw new TimeoutException("Outro programa está segurando o barramento da placa-mãe");
        try
        {
            if (_banks && bus.Read(Bank) is var b && b != 0xFF && (b & 0x60) != 0) bus.Write(Bank, (byte)(b & 0x9F));
            if (bus.Read(Vendor) is not (0x90 or 0x7F) || (bus.Read(Config) & 0x10) == 0) throw new InvalidDataException("O chip da placa-mãe não respondeu");
            return talk();
        }
        finally { bus.Leave(); }
    }
    /// <summary>Os três primeiros canais ainda têm uma chave geral: desligada, a ventoinha fica direto no máximo.</summary>
    private bool ByHand(int i) => (bus.Read(Control[i]) & Auto) == 0;
    private byte Hands() { byte m = 0; for (var i = 0; i < Channels; i++) if (ByHand(i)) m |= (byte)(1 << i); return m; }
    public static int Rpm(byte high, byte low) { var n = high << 8 | low; return n == 0xFFFF ? 0 : n <= 0x3F ? -1 : (int)Math.Round(675_000.0 / n); }

    public EcReading Read() => Session(() =>
    {
        var t = new double[3]; var rpm = new int[Channels]; var duty = new byte[Channels];
        for (var i = 0; i < 3; i++) t[i] = (sbyte)bus.Read((ushort)(0x29 + i)) is > 4 and < 120 and var c ? c : double.NaN;
        var wide = bus.Read(Wide);
        for (var i = 0; i < Channels; i++)
        {
            // Do quarto em diante o medidor só vale se a placa o ligou
            var on = i < 3 || (wide >> (i == 5 ? 2 : i + 1) & 1) != 0;
            rpm[i] = on ? Rpm(bus.Read(High[i]), bus.Read(Low[i])) : 0;
            duty[i] = bus.Read(Duty[i]);
        }
        // No automático, este registro não diz a velocidade de agora
        return new EcReading(t, rpm, duty, duty, Hands(), false);
    });
    public byte Manual() => Session(Hands);

    public bool Remember(int channel) => Session(() =>
    {
        if (_undo[channel] is not null) return true;
        var c = bus.Read(Control[channel]);
        if ((c & Auto) == 0 || c == 0xFF) return false;
        _undo.Keep(channel, c, bus.Read(Duty[channel]), (byte)(bus.Read(Main) & 1 << channel & 7));
        return true;
    });

    public bool Set(int channel, byte value) => Session(() =>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        if (_undo[channel] is not { } was) return false;
        var hand = model.Id == 0x8689 ? (byte)0x7F : (byte)(was[0] & 0x7F);
        if (bus.Read(Duty[channel]) != value) bus.Write(Duty[channel], value);
        if (bus.Read(Control[channel]) != hand) bus.Write(Control[channel], hand);
        if (bus.Read(Duty[channel]) != value) bus.Write(Duty[channel], value); // trocar de modo pode ter reposto o valor da placa
        if (channel < 3 && bus.Read(Main) is var m && (m >> channel & 1) == 0) bus.Write(Main, (byte)(m | 1 << channel));
        return ByHand(channel) && bus.Read(Duty[channel]) == value;
    });

    public bool Release(byte channels) => channels == 0 || Session(() =>
    {
        var ok = true;
        for (var i = 0; i < Channels; i++)
        {
            if ((channels >> i & 1) == 0) continue;
            if (!ByHand(i)) { _undo.Drop(i); continue; }
            var was = _undo[i];
            for (var n = 0; n < 3 && ByHand(i); n++) { bus.Write(Control[i], was?[0] ?? (byte)(bus.Read(Control[i]) | Auto)); bus.Pause(5); }
            if (was is not null)
            {
                bus.Write(Duty[i], was[1]);
                if (i < 3 && bus.Read(Main) is var m && (m & 1 << i) != was[2]) bus.Write(Main, (byte)(m & ~(1 << i) | was[2]));
            }
            if (!ByHand(i)) _undo.Drop(i); else ok = false;
        }
        return ok;
    });
}
