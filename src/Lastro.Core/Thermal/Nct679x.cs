namespace Lastro.Core.Thermal;

/// <summary>
/// Nuvoton NCT6779D a NCT6799D e NCT6701D, comuns em placas ASUS e ASRock. Registros em bancos: o byte alto do endereço é o banco.
/// Cada canal tem um registro de modo. Os quatro bits de cima dizem quem manda: zero é um programa, o resto é a curva da placa.
/// O Lastro só troca esses bits e a velocidade pedida. A curva gravada pela BIOS não é tocada, então devolver é só repor o modo.
/// </summary>
public sealed class Nct679x(IEcBus bus, ChipModel model) : IBoardChip
{
    private const byte SmartFan = 0x40;
    private static readonly ushort[] Count = [0x4B0, 0x4B2, 0x4B4, 0x4B6, 0x4B8, 0x4BA, 0x4CC], Mode = [0x102, 0x202, 0x302, 0x802, 0x902, 0xA02, 0xB02], Command = [0x109, 0x209, 0x309, 0x809, 0x909, 0xA09, 0xB09];
    // Do NCT6797D em diante os dois últimos canais mostram a saída no próprio registro de pedido
    private readonly ushort[] _out = [0x001, 0x003, 0x011, 0x013, 0x015, .. model.Id is 0xD451 or 0xD42B or 0xD802 ? new ushort[] { 0xA09, 0xB09 } : [0x017, 0x029]];
    private readonly UndoNotes _undo = new(2);
    public string Id => model.Name;
    public int Channels => model.Fans;
    public string[] FanNames { get; } = [.. Enumerable.Range(1, model.Fans).Select(i => $"Conector {i}")];
    // O sensor do soquete sai errado em parte das placas, e as outras entradas costumam estar soltas
    public string[] TempNames { get; } = ["Placa-mãe", "Soquete do processador (não confirmada)"];
    public bool Proven => false;
    public string? ReadOnly => null;
    public string Undo { get => _undo.Text; set => _undo.Text = value; }

    private T Session<T>(Func<T> talk)
    {
        if (!bus.Enter(Nct6687.BusMs)) throw new TimeoutException("Outro programa está segurando o barramento da placa-mãe");
        try
        {
            // Dormir e acordar pode trancar a janela de novo. A assinatura do fabricante diz se estamos mesmo falando com o chip
            if (!Here() && !(bus.Reopen() && Here())) throw new InvalidDataException("O chip da placa-mãe não respondeu");
            return talk();
        }
        finally { bus.Leave(); }
    }
    private bool Here() => bus.Read(0x804F) == 0x5C && bus.Read(0x004F) == 0xA3;
    private static bool ByHand(byte mode) => (mode & 0xF0) == 0;
    /// <summary>O contador tem 13 bits. Cheio quer dizer parada; perto de zero, pino solto.</summary>
    public static int Rpm(byte high, byte low) { var n = high << 5 | low & 0x1F; return n == 0x1FFF ? 0 : n < 0x15 ? -1 : (int)Math.Round(1_350_000.0 / n); }

    public EcReading Read() => Session(() =>
    {
        var t = new double[2]; var rpm = new int[Channels]; var duty = new byte[Channels]; var cmd = new byte[Channels]; byte manual = 0;
        for (var i = 0; i < 2; i++) t[i] = (sbyte)bus.Read((ushort)(0x490 + i)) is > 4 and < 120 and var c ? c : double.NaN;
        for (var i = 0; i < Channels; i++)
        {
            rpm[i] = Rpm(bus.Read(Count[i]), bus.Read((ushort)(Count[i] + 1)));
            (duty[i], cmd[i]) = (bus.Read(_out[i]), bus.Read(Command[i]));
            if (ByHand(bus.Read(Mode[i]))) manual |= (byte)(1 << i);
        }
        return new EcReading(t, rpm, duty, cmd, manual);
    });
    public byte Manual() => Session(() => { byte m = 0; for (var i = 0; i < Channels; i++) if (ByHand(bus.Read(Mode[i]))) m |= (byte)(1 << i); return m; });

    public bool Remember(int channel) => Session(() =>
    {
        if (_undo[channel] is not null) return true;
        var mode = bus.Read(Mode[channel]);
        if (ByHand(mode) || mode == 0xFF) return false;
        _undo.Keep(channel, mode, bus.Read(Command[channel]));
        return true;
    });

    public bool Set(int channel, byte value) => Session(() =>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        if (_undo[channel] is not { } was) return false; // sem saber como estava, não mexe
        var hand = (byte)(was[0] & 0x0F);
        // O pedido vai antes do modo: ao assumir, o canal não passa por um valor antigo
        if (bus.Read(Command[channel]) != value) bus.Write(Command[channel], value);
        if (bus.Read(Mode[channel]) != hand) bus.Write(Mode[channel], hand);
        if (bus.Read(Command[channel]) != value) bus.Write(Command[channel], value);
        return bus.Read(Mode[channel]) == hand && bus.Read(Command[channel]) == value;
    });

    public bool Release(byte channels) => channels == 0 || Session(() =>
    {
        var ok = true;
        for (var i = 0; i < Channels; i++)
        {
            if ((channels >> i & 1) == 0) continue;
            var now = bus.Read(Mode[i]);
            // O PC reiniciou, ou a BIOS já retomou: não há o que devolver
            if (!ByHand(now)) { _undo.Drop(i); continue; }
            var was = _undo[i];
            var mode = was?[0] ?? (byte)(SmartFan | now & 0x0F);
            for (var n = 0; n < 3 && bus.Read(Mode[i]) != mode; n++) { bus.Write(Mode[i], mode); bus.Pause(5); }
            if (was is not null) bus.Write(Command[i], was[1]);
            if (bus.Read(Mode[i]) == mode) _undo.Drop(i); else ok = false;
        }
        return ok;
    });
}
