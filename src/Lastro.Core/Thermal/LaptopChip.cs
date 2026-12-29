using System.Buffers.Binary;

namespace Lastro.Core.Thermal;

/// <summary>A porta que o fabricante do notebook deixou para falar com o firmware. Quem implementa fala com a peça ou simula.</summary>
public interface ILaptopPort
{
    /// <returns>Nulo quando o firmware não respondeu ou recusou.</returns>
    ulong? Ask(string method, uint a, uint b = 0);
    /// <returns>Nulo quando o firmware não respondeu ou recusou.</returns>
    byte[]? Talk(string method, byte[] data);
    long Ms { get; }
}

/// <summary>
/// Ventoinhas de notebook comandadas pela porta do próprio fabricante. Cada família sabe pedir uma velocidade e, sempre, devolver ao automático.
/// Os comandos vêm de documentação e projetos públicos, citados em NOTICE. Nenhum foi conferido num aparelho igual: o motor confere na hora se a ventoinha obedece.
/// </summary>
public abstract class LaptopChip(string id, string[] fans) : IBoardChip
{
    public const string Prefix = "laptop-";
    protected readonly byte?[] Asked = new byte?[fans.Length];
    public string Id { get; } = Prefix + id;
    public int Channels => fans.Length;
    public string[] FanNames => fans;
    public string[] TempNames => [];
    public bool Proven => false;
    public virtual bool Fitted => true;
    public virtual double MinPct => 20;
    public virtual string? ReadOnly => null;
    public virtual string Undo { get; set; } = "";

    /// <summary>Rotação de cada ventoinha. −1 onde não há medidor.</summary>
    protected abstract int[] Turns();
    /// <summary>Um bit por canal fora do automático. Onde o firmware não conta, vale o que o Lastro pediu.</summary>
    protected virtual byte Hands() => Mine;
    /// <summary>O que o canal faz agora, quando o firmware conta. Nulo: não dá para saber.</summary>
    protected virtual byte? Doing(int channel) => null;
    protected abstract bool Send(int channel, byte value);
    protected abstract bool Free(byte channels);
    protected virtual void Refresh() { }

    protected byte Mine { get { byte m = 0; for (var i = 0; i < Asked.Length; i++) if (Asked[i] is not null) m |= (byte)(1 << i); return m; } }
    protected static int Pct(byte v) => (int)Math.Round(v / 2.55);
    protected static int Sane(int? rpm) => rpm ?? -1;
    private protected virtual T Session<T>(Func<T> talk) => talk();

    public EcReading Read() => Session(() =>
    {
        Refresh();
        var hands = Hands(); var duty = new byte[Channels];
        for (var i = 0; i < Channels; i++) if ((hands >> i & 1) != 0) duty[i] = Doing(i) ?? Asked[i] ?? 0;
        return new EcReading([], Turns(), duty, duty, hands, false);
    });
    public byte Manual() => Session(Hands);
    public virtual bool Remember(int channel) => Session(() => Asked[channel] is not null || (Hands() >> channel & 1) == 0);
    public bool Set(int channel, byte value) => Session(() =>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        var was = Asked[channel]; Asked[channel] = value;
        if (Send(channel, value)) return true;
        Asked[channel] = was; return false;
    });
    public bool Release(byte channels) => channels == 0 || Session(() =>
    {
        var kept = (byte?[])Asked.Clone();
        for (var i = 0; i < Channels; i++) if ((channels >> i & 1) != 0) Asked[i] = null;
        if (Free(channels)) return true;
        kept.CopyTo(Asked, 0); return false;
    });
}

/// <summary>
/// Lenovo ThinkPad. O controlador embutido tem um registro só para a ventoinha: o bit 7 é o automático, e de 0 a 7 é a velocidade fixa.
/// Ela nunca fica no nível 0, que é parada.
/// </summary>
public sealed class ThinkPadFan(IEcBus bus, string? bios) : LaptopChip("thinkpad", ["Ventoinha"])
{
    public const byte Status = 0x2F, Select = 0x31, Low = 0x84, High = 0x85, Auto = 0x80, Full = 0x40;
    private readonly bool _two = Two.Contains(Series(bios));
    /// <summary>Modelos em que estes endereços querem dizer outra coisa, e modelos sem ventoinha.</summary>
    private static readonly string[] Other = ["R1F", "N2U", "R0R", "R15", "R10", "N2L", "R0T", "R1D", "R0V", "R0Q", "N1O", "N4C", "N4D", "8F"], Two = ["N1D", "N1E", "N1T", "N1U", "N2C", "N2N", "N2E", "N2O", "N30", "N37"];
    private static string Series(string? bios) => bios is { Length: >= 3 } b ? b[..3].ToUpperInvariant() : "";
    public static bool Known(string? bios) => Series(bios) is { Length: 3 } s && char.IsAsciiLetterOrDigit(s[2]) && s[..2] is not ("H3" or "J4") && !Other.Any(o => s.StartsWith(o, StringComparison.Ordinal));
    /// <summary>O nível 1 é o mais lento que ainda gira.</summary>
    public override double MinPct => 14;
    public static byte Level(byte v) => (byte)Math.Clamp((v * 7 + 254) / 255, 1, 7);

    private protected override T Session<T>(Func<T> talk)
    {
        if (!bus.Enter(Nct6687.BusMs)) throw new TimeoutException("Outro programa está segurando o controlador do notebook");
        try { return talk(); } finally { bus.Leave(); }
    }
    private byte Now() => bus.Read(Status) is var s && s != 0xFF ? s : throw new InvalidDataException("O controlador do notebook não respondeu");
    protected override byte Hands() => (byte)((Now() & Auto) == 0 ? 1 : 0);
    protected override byte? Doing(int channel)
    {
        var s = Now(); if ((s & Full) != 0) return 255;
        return Asked[0] is { } a && Level(a) == (s & 7) ? a : (byte)((s & 7) * 255 / 7);
    }
    protected override int[] Turns()
    {
        // O byte de cima pode virar entre as duas leituras
        for (var n = 0; n < 3; n++) { var h = bus.Read(High); var l = bus.Read(Low); if (bus.Read(High) == h) return [(h << 8 | l) is var r and <= 12_000 ? r : -1]; }
        return [-1];
    }
    private bool Put(byte v, Func<byte, bool> ok)
    {
        if (_two)
        {
            var s = bus.Read(Select); bus.Write(Select, (byte)(s | 1));
            try { bus.Write(Status, v); } finally { bus.Write(Select, (byte)(s & 0xFE)); }
        }
        for (var n = 0; n < 3; n++) { bus.Write(Status, v); if (ok(bus.Read(Status))) return true; bus.Pause(10); }
        return false;
    }
    protected override bool Send(int channel, byte value) => Put(Level(value), s => s == Level(value));
    // O 4 de baixo é o piso para o caso de o bit do automático ser ignorado
    protected override bool Free(byte channels) => Put(Auto | 4, s => s != 0xFF && (s & Auto) != 0);
}

/// <param name="Id">Número da ventoinha no firmware, a partir de 1.</param>
public sealed record LenovoFan(int Id, int Min, int Max);

/// <summary>Lenovo Legion e LOQ recentes: a rotação desejada vai direto ao firmware, dentro dos limites que ele mesmo informa. Zero é o automático.</summary>
public sealed class LenovoGaming(ILaptopPort port, LenovoFan[] fans) : LaptopChip("lenovo", [.. fans.Select((f, i) => i switch { 0 => "Processador", 1 => "Placa de vídeo", _ => $"Ventoinha {f.Id}" })])
{
    private long _at;
    public static uint Key(int id) => 0x04030000u | (uint)id;
    /// <param name="can">O que o firmware diz poder fazer com aquela ventoinha: existe, lê e aceita comando.</param>
    public static LenovoFan[] Fans(Func<uint, uint?> can, uint[]? ids, uint[]? min, uint[]? max) => ids is null || min is null || max is null ? [] :
        [.. ids.Select((id, i) => (Id: (int)id, Min: i < min.Length ? min[i] : 0, Max: i < max.Length ? max[i] : 0)).Where(f => f.Id is >= 1 and <= 4 && f.Max is > 1000 and <= 12_000 && f.Min < f.Max && can(Key(f.Id)) is { } c && (c & 7) == 7).Select(f => new LenovoFan(f.Id, (int)f.Min, (int)f.Max))];
    protected override int[] Turns() => [.. fans.Select(f => Sane(LaptopRpm.Lenovo(port.Ask("GetFeatureValue", Key(f.Id)))))];
    private bool Put(int i) => port.Ask("SetFeatureValue", Key(fans[i].Id), Asked[i] is { } v ? (uint)Rpm(fans[i], v) : 0) is not null;
    public static int Rpm(LenovoFan f, byte v) => Math.Clamp((int)Math.Round(v / 255.0 * f.Max / 100) * 100, (Math.Max(f.Min, 100) + 99) / 100 * 100, Math.Max(100, f.Max / 100 * 100));
    protected override bool Send(int channel, byte value) { _at = port.Ms; return Put(channel); }
    protected override bool Free(byte channels) { var ok = true; for (var i = 0; i < Channels; i++) if ((channels >> i & 1) != 0) ok &= Put(i); return ok; }
    // Trocar o modo pelo teclado apaga o pedido sem avisar
    protected override void Refresh() { if (Mine != 0 && port.Ms - _at > 30_000) { _at = port.Ms; for (var i = 0; i < Channels; i++) if (Asked[i] is not null) Put(i); } }
}

/// <summary>
/// ASUS ROG, TUF e parecidos: o firmware só aceita uma curva inteira. O Lastro manda uma reta na velocidade pedida, que sobe a 100 % quando o processador passa de 95 °C:
/// mesmo que tudo do lado do Windows pare, o notebook ainda se resfria. Repetir o modo de desempenho apaga a curva e volta ao automático.
/// </summary>
public sealed class AsusGaming(ILaptopPort port, int[] fans) : LaptopChip("asus", [.. fans.Select(i => new[] { "Processador", "Placa de vídeo", "Ventoinha do meio" }[i])])
{
    public const uint Mode = 0x00120075; private static readonly uint[] Curve = [0x00110024, 0x00110025, 0x00110032];
    private long _at; private byte? _mode;
    private byte? Current => port.Ask("DSTS", Mode) is { } v && v != 0xFFFFFFFE && (v & 0x10000) != 0 ? (byte)v : null;
    /// <summary>Quais ventoinhas aceitam curva: a curva de fábrica tem de vir inteira e fazer sentido.</summary>
    public static int[] Fans(ILaptopPort port) => port.Ask("DSTS", Mode) is { } m && m != 0xFFFFFFFE && (m & 0x10000) != 0 ? [.. Enumerable.Range(0, 3).Where(i => LaptopRpm.Asus(port.Ask("DSTS", LaptopRpm.AsusAsk[i])) is not null && Makes(port.Talk("DSTS", Bytes(Curve[i], new byte[4]))))] : [];
    private static bool Makes(byte[]? c)
    {
        if (c is not { Length: >= 16 } || c[0] == 0 || c[15] == 0) return false;
        for (var i = 0; i < 8; i++) if (c[i] > 120 || c[8 + i] > 100 || i > 0 && (c[i] < c[i - 1] || c[8 + i] < c[7 + i])) return false;
        return true;
    }
    private static byte[] Bytes(uint id, byte[] rest) { var b = new byte[4 + rest.Length]; BinaryPrimitives.WriteUInt32LittleEndian(b, id); rest.CopyTo(b, 4); return b; }
    private bool Put(uint id, byte[] rest) => port.Talk("DEVS", Bytes(id, rest)) is { Length: >= 4 } r && BinaryPrimitives.ReadUInt32LittleEndian(r) == 1;
    public static byte[] Flat(byte v) { var p = (byte)Math.Clamp(Pct(v), 1, 100); return [30, 40, 50, 60, 70, 80, 90, 100, p, p, p, p, p, p, Math.Max(p, (byte)80), 100]; }
    /// <summary>O modo de desempenho que estava ligado. É ele que se repete para devolver.</summary>
    public override string Undo { get => _mode is { } m ? $"{m:X2}" : ""; set { if (byte.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out var m)) _mode ??= m; } }
    public override bool Remember(int channel) => (_mode = Current ?? _mode) is not null;
    protected override int[] Turns() => [.. fans.Select(i => Sane(LaptopRpm.Asus(port.Ask("DSTS", LaptopRpm.AsusAsk[i]))))];
    private bool Again() { var ok = true; for (var i = 0; i < Channels; i++) if (Asked[i] is { } v) ok &= Put(Curve[fans[i]], Flat(v)); return ok; }
    protected override bool Send(int channel, byte value) => Put(Curve[fans[channel]], Flat(value));
    // O modo vale para todas de uma vez: as que continuam com o Lastro recebem a curva de novo
    protected override bool Free(byte channels) => (Current ?? _mode) is { } m && Put(Mode, [m, 0, 0, 0]) && Again();
    protected override void Refresh()
    {
        if (Mine == 0 || port.Ms - _at < 5000) return;
        var changed = Current is { } m && _mode is { } was && m != was; if (changed) _mode = Current;
        if (changed || port.Ms - _at > 60_000) Again();
        _at = port.Ms;
    }
}

/// <summary>Acer Predator e Nitro: cada ventoinha tem um modo (automático, máximo ou escolhido) e uma velocidade em %.</summary>
public sealed class AcerGaming(ILaptopPort port) : LaptopChip("acer", ["Processador", "Placa de vídeo"])
{
    private static readonly uint[] Bit = [1, 8], Number = [1, 4]; private static readonly int[] Put = [16, 22], Get = [8, 14]; private const uint Auto = 1, Custom = 3;
    private uint? Mode(int i) => port.Ask("GetGamingFanBehavior", Bit[i]) is { } r && (r & 0xFF) == 0 && (uint)(r >> Get[i] & 3) is >= 1 and var m ? m : null;
    public static bool Known(ILaptopPort port) => new AcerGaming(port) is var a && a.Mode(0) is not null && a.Mode(1) is not null && a.Turns()[0] >= 0;
    protected override int[] Turns() => [.. LaptopRpm.AcerAsk.Select(a => Sane(LaptopRpm.Acer(port.Ask("GetGamingSysInfo", a))))];
    protected override byte Hands() { byte h = 0; for (var i = 0; i < 2; i++) if ((Mode(i) ?? throw new InvalidDataException("O notebook não disse o modo da ventoinha")) != Auto) h |= (byte)(1 << i); return h; }
    private uint? Speed(int i) => port.Ask("GetGamingFanSpeed", Number[i]) is { } r && (r & 0xFF) == 0 ? (uint)(r >> 8 & 0xFF) : null;
    protected override byte? Doing(int i) => Mode(i) == 2 ? (byte)255 : Speed(i) is { } s ? Asked[i] is { } a && Math.Abs(Pct(a) - (int)s) <= 1 ? a : (byte)(Math.Min(s, 100) * 255 / 100) : null;
    private bool Turn(int i, uint mode) => port.Ask("SetGamingFanBehavior", Bit[i] | mode << Put[i]) is { } r && (r & 0xFF) == 0 && Mode(i) == mode;
    protected override bool Send(int i, byte value) => (Mode(i) == Custom || Turn(i, Custom)) && port.Ask("SetGamingFanSpeed", Number[i] | (uint)Pct(value) << 8) is { } r && (r & 0xFF) == 0;
    protected override bool Free(byte channels) { var ok = true; for (var i = 0; i < 2; i++) if ((channels >> i & 1) != 0) ok &= Turn(i, Auto); return ok; }
}

/// <summary>
/// HP OMEN e Victus. Só nas placas que os desenvolvedores do Linux já conferiram. O firmware volta sozinho ao automático dois minutos depois do último pedido,
/// então o Lastro repete o pedido a cada minuto.
/// </summary>
public sealed class HpGaming(ILaptopPort port, int min, int max) : LaptopChip("hp", ["Processador", "Placa de vídeo"])
{
    private static readonly string[] Boards = ["88D2", "8902", "8A44", "8A4D", "8BAA", "8BA9", "8BAB", "8B2F", "8BB3", "8BBE", "8BC2", "8BCA", "8BCD", "8BD4", "8BD5", "8C30", "8C76", "8C77", "8C78", "8C99", "8C9A", "8C9C", "8CC0", "8D24", "8D26", "8D3F", "8D40", "8D41", "8D42", "8D87", "8D88", "8DD0"];
    private long _at;
    public static bool Known(string? board) => board is not null && Boards.Contains(board.Trim(), StringComparer.OrdinalIgnoreCase);
    /// <summary>A tabela de fábrica: processador, vídeo e ruído em cada passo, em centenas de RPM.</summary>
    public static (int Min, int Max)? Range(byte[]? t)
    {
        if (t is not { Length: >= 5 } || t[0] == 0) return null;
        int lo = 255, hi = 0;
        for (var i = 2; i + 2 < t.Length && (t[i] | t[i + 1] | t[i + 2]) != 0; i += 3) (lo, hi) = (Math.Min(lo, t[i]), Math.Max(hi, t[i]));
        return hi is >= 15 and <= 120 && lo <= hi ? (lo, hi) : null;
    }
    public static HpGaming? Open(ILaptopPort port) => Range(port.Talk("2F", new byte[4])) is { } r ? new(port, r.Min, r.Max) : null;
    protected override int[] Turns() => port.Talk("2D", new byte[4]) is { Length: >= 2 } b ? [b[0] <= 120 ? b[0] * 100 : -1, b[1] <= 120 ? b[1] * 100 : -1] : throw new IOException("O notebook não respondeu");
    public byte Speed(byte v) => (byte)Math.Clamp((int)Math.Round(v / 255.0 * max), Math.Max(1, min), max);
    private bool Put()
    {
        _at = port.Ms;
        byte Of(int i) => Asked[i] is { } v ? Speed(v) : (byte)0;
        return port.Talk("10", new byte[4]) is not null && port.Talk("27", new byte[4]) is not null && port.Talk("2E", [Of(0), Of(1)]) is not null;
    }
    protected override bool Send(int channel, byte value) => Put();
    protected override bool Free(byte channels) => Put();
    protected override void Refresh() { if (Mine != 0 && port.Ms - _at > 60_000) Put(); }
}

/// <summary>
/// Alienware e Dell da linha G. O firmware não aceita velocidade, aceita reforço: o que ele já faria, mais uma parte do que falta para o máximo.
/// Por isso o Lastro nunca deixa a ventoinha mais lenta que o próprio notebook deixaria.
/// </summary>
public sealed class DellGaming(ILaptopPort port, byte[] ids) : LaptopChip("alienware", [.. ids.Select((id, i) => id switch { 0x32 or 0x3B => "Processador", 0x33 or 0x3C => "Placa de vídeo", _ => $"Ventoinha {i + 1}" } + (ids.Take(i).Any(x => x is 0x32 && id is 0x3B || x is 0x33 && id is 0x3C) ? " 2" : ""))])
{
    private static ulong? Ok(ulong? v) => v is { } x && (uint)x is not (0xFFFFFFFF or 0xFFFFFFFE) ? (uint)x : null;
    private static ulong? Tell(ILaptopPort p, uint op, uint arg = 0) => Ok(p.Ask("Thermal_Information", op | arg << 8));
    public static byte[] Fans(ILaptopPort port)
    {
        if (Tell(port, 2) is not { } s || (s & 0xFF) is 0 or > 8) return [];
        var ids = Enumerable.Range(0, (int)(s & 0xFF)).Select(i => Tell(port, 3, (uint)i)).ToArray();
        return ids.All(i => i is >= 0x32 and <= 0x63) && ids.All(i => Tell(port, 0x0C, (uint)i!) is not null && Tell(port, 5, (uint)i!) is not null) ? [.. ids.Select(i => (byte)i!.Value)] : [];
    }
    private byte Boost(int i) => Tell(port, 0x0C, ids[i]) is { } b ? (byte)Math.Min(b, 255) : throw new IOException("O notebook não respondeu");
    protected override int[] Turns() => [.. ids.Select(i => Tell(port, 5, i) is { } r and <= 12_000 ? (int)r : -1)];
    protected override byte Hands() { byte h = 0; for (var i = 0; i < Channels; i++) if (Boost(i) != 0) h |= (byte)(1 << i); return h; }
    protected override byte? Doing(int i) => Boost(i);
    private bool Put(int i, byte v) => Ok(port.Ask("Thermal_Control", 2u | (uint)ids[i] << 8 | (uint)v << 16)) is not null && Boost(i) == v;
    protected override bool Send(int channel, byte value) => Put(channel, value);
    protected override bool Free(byte channels) { var ok = true; for (var i = 0; i < Channels; i++) if ((channels >> i & 1) != 0) ok &= Put(i, 0); return ok; }
}

/// <summary>
/// Dell comum (Latitude, Precision, XPS). O firmware tem dois ou três degraus de velocidade e um código para tirar e pôr o automático, que muda com o modelo:
/// só os modelos em que esse código é conhecido entram.
/// </summary>
public sealed class DellSteps(ILaptopPort port, uint auto, int[] fans, int[] top, int mult) : LaptopChip("dell", [.. fans.Select(f => f switch { 0 => "Processador", 1 => "Placa de vídeo", _ => $"Ventoinha {f + 1}" })])
{
    private static readonly Dictionary<string, uint> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["G5 5505"] = 0x35A3, ["Latitude 5420"] = 0x31A3, ["Latitude 5480"] = 0x35A3, ["Latitude 7320"] = 0x31A3, ["Latitude 7530"] = 0x31A3, ["Latitude E6440"] = 0x35A3, ["Latitude E7440"] = 0x35A3,
        ["Precision 5530"] = 0x35A3, ["Precision 7510"] = 0x35A3, ["Precision 7540"] = 0x35A3,
    };
    private static uint? Smm(ILaptopPort p, uint code, uint arg = 0) => p.Ask("smm", code, arg) is { } r && (r & 0xFFFF) != 0xFFFF && (uint)r != code ? (uint)r : null;
    public static bool Known(string? model) => model is not null && Codes.ContainsKey(model.Trim());
    public static DellSteps? Open(ILaptopPort port, string model)
    {
        var fans = new List<int>(); var top = new List<int>(); var mult = 30;
        for (uint f = 0; f < 3; f++)
        {
            if (Smm(port, 0x02A3, f) is null || Smm(port, 0x00A3, f) is null) continue;
            var steps = 0; for (uint s = 1; s <= 3; s++) if (Smm(port, 0x04A3, f | s << 8) is { } rpm && (rpm & 0xFFFF) is > 0 and var n) { steps = (int)s; if (n > 1000) mult = 1; }
            fans.Add((int)f); top.Add(steps is 2 or 3 ? steps : 2);
        }
        return fans.Count == 0 ? null : new(port, Codes[model.Trim()], [.. fans], [.. top], mult);
    }
    public static uint Step(byte v, int top) => (uint)Math.Clamp((v * top + 254) / 255, 1, top);
    protected override int[] Turns() => [.. fans.Select(f => Smm(port, 0x02A3, (uint)f) is { } r && (r & 0xFFFF) * mult is <= 12_000 and var n ? (int)n : -1)];
    private uint? State(int i) => Smm(port, 0x00A3, (uint)fans[i]) & 0xFF;
    protected override byte? Doing(int i) => State(i) is { } s ? Asked[i] is { } a && Step(a, top[i]) == s ? a : (byte)(Math.Min(s, (uint)top[i]) * 255 / top[i]) : null;
    protected override bool Send(int i, byte value) => Smm(port, auto - 0x100) is not null && Smm(port, 0x01A3, (uint)fans[i] | Step(value, top[i]) << 8) is not null && State(i) == Step(value, top[i]);
    // O automático volta para todas ao mesmo tempo. As que continuam com o Lastro são pedidas de novo
    protected override bool Free(byte channels)
    {
        if (Smm(port, auto) is null) return false;
        for (var i = 0; i < Channels; i++) if (Asked[i] is { } v) Send(i, v);
        return true;
    }
}

/// <summary>
/// MSI. O firmware guarda uma tabela de velocidades por ventoinha e uma chave que diz se ela vale. O Lastro guarda a tabela de fábrica antes de mexer,
/// escreve a velocidade pedida nos primeiros pontos, deixa o último nunca abaixo do de fábrica e, para devolver, repõe tudo.
/// </summary>
public sealed class MsiLaptop(ILaptopPort port) : LaptopChip("msi", ["Processador", "Placa de vídeo"])
{
    private const byte On = 0x80; private byte _flags; private readonly byte[]?[] _was = new byte[2][];
    // Os quatro medidores respondem zero tanto parados quanto ausentes
    public override bool Fitted => false;
    private static byte[] Pack(byte what) { var b = new byte[32]; b[0] = what; return b; }
    private byte[]? Table(int i) => port.Talk("Get_Fan", Pack((byte)(i + 1))) is { Length: 32 } t && t[0] != 0 ? t : null;
    private byte[]? Flags() => port.Talk("Get_AP", Pack(1)) is { Length: 32 } t && t[0] != 0 ? t : null;
    private static bool Makes(byte[]? t) { if (t is null || t[6] == 0) return false; for (var i = 1; i <= 6; i++) if (t[i] > 150 || i > 1 && t[i] < t[i - 1]) return false; return true; }
    public static bool Known(ILaptopPort port) => port.Talk("Get_WMI", Pack(0)) is { Length: 32 } v && v[0] != 0 && v[1] == 2 && new MsiLaptop(port) is var m && m.Flags() is not null && Makes(m.Table(0)) && Makes(m.Table(1));

    public override string Undo
    {
        get => _was[0] is { } a && _was[1] is { } b ? $"{_flags:X2}:{Convert.ToHexString(a)}:{Convert.ToHexString(b)}" : "";
        set
        {
            if (value.Split(':') is not [{ Length: 2 } f, { Length: 64 } a, { Length: 64 } b] || !value.Replace(":", "").All(char.IsAsciiHexDigit)) return;
            (_flags, _was[0], _was[1]) = (Convert.FromHexString(f)[0], Convert.FromHexString(a), Convert.FromHexString(b));
        }
    }
    public override bool Remember(int channel)
    {
        if (_was[0] is not null) return true;
        if (Flags() is not { } f || (f[1] & On) != 0 || Table(0) is not { } a || Table(1) is not { } b || !Makes(a) || !Makes(b)) return false;
        (_flags, _was[0], _was[1]) = (f[1], a, b); return true;
    }
    protected override int[] Turns() => LaptopRpm.Msi(port.Talk("Get_Fan", Pack(0))) is { Length: >= 2 } r ? [Sane(r[0]), Sane(r[1])] : throw new IOException("O notebook não respondeu");
    protected override byte Hands() => Flags() is { } f ? (f[1] & On) == 0 ? (byte)0 : Mine != 0 ? Mine : (byte)3 : throw new IOException("O notebook não respondeu");
    protected override byte? Doing(int i) => Table(i) is { } t ? Asked[i] is { } a && t[1] == Pct(a) ? a : (byte)(Math.Min((int)t[1], 100) * 255 / 100) : null;
    private bool Write(string method, byte what, byte[] body) { var b = (byte[])body.Clone(); b[0] = what; return port.Talk(method, b) is { Length: 32 } r && r[0] != 0; }
    private bool Key(bool on) => Flags() is { } f && (((f[1] & On) != 0) == on || Write("Set_AP", 1, [0, (byte)(on ? f[1] | On : f[1] & ~On), .. f[2..]]) && Flags() is { } g && (g[1] & On) != 0 == on);
    protected override bool Send(int i, byte value)
    {
        if (_was[i] is not { } was) return false;
        var t = (byte[])was.Clone(); var p = (byte)Pct(value);
        for (var n = 1; n <= 5; n++) t[n] = p;
        t[6] = Math.Max(p, was[6]);
        return Write("Set_Fan", (byte)(i + 1), t) && Table(i) is { } now && now.AsSpan(1, 6).SequenceEqual(t.AsSpan(1, 6)) && Key(true);
    }
    protected override bool Free(byte channels)
    {
        // Primeiro a chave: sem ela o firmware já manda, com qualquer tabela
        var ok = Mine != 0 || Key((_flags & On) != 0);
        for (var i = 0; i < 2; i++) if ((channels >> i & 1) != 0 && _was[i] is { } was) ok &= Write("Set_Fan", (byte)(i + 1), was) && Table(i) is { } now && now.AsSpan(1, 6).SequenceEqual(was.AsSpan(1, 6));
        if (ok && Mine == 0) (_was[0], _was[1]) = (null, null);
        return ok;
    }
}
