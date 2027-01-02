using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Contracts;

/// <param name="Percent">Nulo quando o receptor respondeu que o aparelho está dormindo ou desligado.</param>
public readonly record struct MouseSay(int? Percent, bool Charging = false)
{
    public static readonly MouseSay Away = new(null);
    public static MouseSay? Level(int v, bool charging) => v is >= 1 and <= 100 ? new(v, charging) : null;
}

/// <summary>
/// Como cada família de mouse sem fio pergunta e responde a bateria. Só contas, para poderem ser provadas sem aparelho.
/// Os formatos vêm de projetos abertos, citados em third_party/licencas. Todas as mensagens daqui só perguntam.
/// </summary>
public static class MouseTalk
{
    // Chip CompX: Kysona, VXE, ATK, Pulsar, Redragon e outros -------------------------------------
    public static readonly byte[] CompXHere = CompX(3), CompXLevel = CompX(4);
    private static byte[] CompX(byte what) { var b = new byte[17]; (b[0], b[1]) = (8, what); b[16] = (byte)(0x55 - 8 - what); return b; }
    private static readonly HashSet<int> CompXIds =
    [
        0x046A0330, 0x046A0332, 0x37105406, 0x37103414, 0x37103510, 0x37103527, 0x37105504, 0x37107507, 0x33E43854, 0x33671961, 0x14A5C009, 0x14A5C010, 0x35BBD3FB,
        0x391D1005, 0x391D1A05, 0x391D101D, 0x391D1A1A, 0x391D1032, 0x391D102D, 0x391D1034, 0x391D1A2F, 0x391D1035, 0x391D1A30, 0x391D1036, 0x391D1A31, 0x391D1038, 0x391D1A32, 0x391D1039, 0x391D1A33,
    ];
    /// <param name="twin">O aparelho também tem a segunda porta deste chip, a FF04.</param>
    /// <param name="split">A resposta sai por outra porta, a FF01.</param>
    public static bool IsCompX(int vid, int pid, bool twin, bool split) => vid == 0x3554 ? pid is not (0xFA09 or 0xFC0A) : vid is 0x373B or 0x25A7 or 0x260D or 0x379A ? twin || vid == 0x25A7 && split : CompXIds.Contains(vid << 16 | pid);
    /// <summary>Receptores que contam de 0 a 10 sem avisar.</summary>
    public static bool Tenths(int vid, int pid) => vid == 0x25A7 && pid is 0xFA3F or 0xFA07 or 0xFA08 or 0xFA4A or 0xFA55 or 0xFA56;
    /// <returns>Verdadeiro com o mouse acordado, falso quando o receptor não o alcança, nulo se a mensagem é outra.</returns>
    public static bool? CompXAwake(ReadOnlySpan<byte> f)
    {
        if (f.Length < 17 || f[0] is not (8 or 9) || f[1] != 3 || f[6] > 1) return null;
        var sum = 0; for (var i = 0; i < 17; i++) sum += f[i];
        return (byte)sum == 0x55 ? f[6] == 1 : null;
    }
    public static MouseSay? CompXSays(ReadOnlySpan<byte> f, bool tenths = false)
    {
        if (f.Length < 8 || f[1] != 4 || f[0] is not (8 or 9)) return null;
        var other = f[0] == 9; var v = other ? f[6] & 0x7F : f[6];
        if ((tenths || other && (f[5] == 1 || f[4] == 0x0A)) && v <= 10) v *= 10;
        // Cheio no cabo ele continua dizendo que carrega
        return MouseSay.Level(v, v < 100 && (f[7] == 1 || other && (f[6] & 0x80) != 0));
    }

    // Razer --------------------------------------------------------------------------------------
    private static readonly HashSet<int> RazerIds =
    [
        0x1F, 0x24, 0x25, 0x32, 0x3E, 0x3F, 0x44, 0x45, 0x59, 0x5A, 0x62, 0x6F, 0x70, 0x72, 0x73, 0x77, 0x7A, 0x7B, 0x7C, 0x7D, 0x80, 0x83, 0x86, 0x88, 0x8F, 0x90, 0x94, 0x95, 0x9A, 0x9C, 0x9E, 0x9F,
        0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xAA, 0xAB, 0xAF, 0xB0, 0xB3, 0xB4, 0xB6, 0xB7, 0xB8, 0xB9, 0xBE, 0xBF, 0xC0, 0xC1, 0xC2, 0xC3, 0xC4, 0xC5, 0xC7, 0xC8, 0xCC, 0xCD, 0xD0, 0xD1, 0xD3, 0xD4, 0xD6, 0xD7, 0xDA, 0xDB, 0xDE, 0xDF,
        0xE0, 0xE2, 0xE3, 0xE5, 0xE6, 0xE7, 0xE8, 0xEA, 0xEB, 0x258, 0x25A, 0x25C, 0x271, 0x290, 0x292, 0x296, 0x298, 0x2B9, 0x2BA, 0x2CD, 0x2D2, 0x2D4, 0x2D5, 0x2D7,
    ];
    public static bool IsRazer(int vid, int pid) => vid == 0x1532 && RazerIds.Contains(pid);
    private static byte RazerTag(int pid) => pid switch
    {
        0x59 or 0x5A or 0x72 or 0x73 or 0x7C or 0x7D or 0x25A => 0x3F,
        0x1F or 0x24 or 0x25 or 0x32 or 0x3E or 0x3F or 0x44 or 0x45 or 0x7A or 0x7B or 0x83 => 0xFF,
        0x25C or 0x271 or 0x290 or 0x296 or 0x2BA or 0x2D2 or 0x2D5 => 0x9F,
        _ => 0x1F,
    };
    /// <param name="what">0x80 pergunta a carga, 0x84 se está carregando.</param>
    public static byte[] RazerAsk(int pid, byte what)
    {
        var b = new byte[91]; (b[2], b[6], b[7], b[8]) = (RazerTag(pid), 2, 7, what);
        for (var i = 3; i < 89; i++) b[89] ^= b[i];
        return b;
    }
    /// <returns>O valor da resposta; nulo enquanto ela não chega ou quando é de outra pergunta.</returns>
    public static byte? RazerSays(ReadOnlySpan<byte> f, byte what) => f.Length >= 91 && f[1] == 2 && f[7] == 7 && f[8] == what ? f[10] : null;
    public static MouseSay RazerLevel(byte level, bool charging) => level == 0 ? MouseSay.Away : new(Math.Max(1, (int)Math.Round(level / 2.55)), charging && level < 255);

    // SteelSeries --------------------------------------------------------------------------------
    /// <returns>A pergunta e a porta. Nulo em modelo desconhecido.</returns>
    public static (byte[] Ask, int Mi)? Steel(int vid, int pid) => vid != 0x1038 ? null : pid switch
    {
        0x1830 or 0x1872 => ([0, 0xAA, 1], 3), 0x1726 or 0x172B => ([0, 0xAA, 1], 0),
        0x1838 or 0x1878 or 0x1852 or 0x185C or 0x1860 or 0x1858 or 0x1874 or 0x1840 or 0x1848 or 0x1890 => ([0, 0xD2], 3),
        0x183A or 0x187A or 0x1854 or 0x185E or 0x1862 or 0x185A or 0x1876 or 0x1842 or 0x184A or 0x1892 => ([0, 0x92], 3), 0x1880 => ([0, 0x92], 2),
        _ => null,
    };
    public static MouseSay? SteelSays(int pid, ReadOnlySpan<byte> f)
    {
        if (f.Length < 3) return null;
        if (f[0] == 0x40 && f[1] == 0xFF) return MouseSay.Away;
        if (pid is 0x1830 or 0x1872 or 0x1726 or 0x172B) return MouseSay.Level(f[0], f[2] != 0);
        if (Steel(0x1038, pid) is not { } s || f[0] != s.Ask[1]) return null;
        if (pid is 0x1890 or 0x1892 or 0x1880) return MouseSay.Level(f[2], pid != 0x1880 && f[1] == 1);
        return (f[1] & 0x7F) == 0 ? MouseSay.Away : MouseSay.Level(((f[1] & 0x7F) - 1) * 5, (f[1] & 0x80) != 0);
    }

    // ASUS ---------------------------------------------------------------------------------------
    private static readonly HashSet<int> AsusIds = [0x1A1A, 0x1A18, 0x18E5, 0x18E3, 0x197F, 0x197D, 0x1A70, 0x1A72, 0x1B0C, 0x1B0A, 0x1A94, 0x1A92, 0x1B67, 0x1B63, 0x1C69, 0x1B16, 0x1C0C, 0x1D4C, 0x1A68, 0x1A66, 0x1A24, 0x1CD3, 0x1CD5, 0x1979, 0x1977, 0x19F4, 0x1A8D, 0x1AF5, 0x1AF3, 0x1C57, 0x1C56, 0x1949, 0x1ACE, 0x1AD0];
    public static bool IsAsus(int vid, int pid) => vid == 0x0B05 && AsusIds.Contains(pid);
    public static byte[] AsusAsk(int pid) => pid is 0x1ACE or 0x1AD0 ? [3, 0x12, 7] : [0, 0x12, 7];
    public static MouseSay? AsusSays(int pid, ReadOnlySpan<byte> f)
    {
        if (f.Length > 0 && f[0] == 3) f = f[1..];
        if (f.Length >= 2 && f[0] == 0xFF && f[1] == 0xAA) return MouseSay.Away;
        if (f.Length < 10 || f[0] != 0x12 || f[1] != 7) return null;
        var v = f[4] * (pid is 0x18E5 or 0x18E3 or 0x1949 ? 25 : 1);
        return v is 0 or > 100 ? MouseSay.Away : new(v, f[9] != 0 && v < 100);
    }

    // SinoWealth: Glorious, LAMZU, WLmouse e MCHOSE -----------------------------------------------
    private static readonly HashSet<int> Glorious = [0x2011, 0x2022, 0x2013, 0x2024, 0x2012, 0x2023, 0x2014, 0x2025, 0x201B, 0x2035, 0x201C, 0x2036, 0x2019, 0x2033, 0x201A, 0x2034, 0x201D, 0x2039, 0x2018, 0x2031, 0x2015, 0x2027, 0x2017, 0x2029];
    public static bool IsSino(int vid, int pid) => vid == 0x258A ? Glorious.Contains(pid) : vid is 0x373E or 0x37B0 or 0x36A7 or 0x2023;
    public static byte[] SinoAsk() { var b = new byte[65]; (b[3], b[4], b[6]) = (2, 2, 0x83); return b; }
    public static MouseSay? SinoSays(ReadOnlySpan<byte> f) => f.Length < 9 || f[6] != 0x83 ? null : f[1] == 0xA4 ? MouseSay.Away : f[1] is 0xA1 or 0xA2 ? MouseSay.Level(f[8], f[7] == 1 && f[8] < 100) : null;

    // Beken: Attack Shark, Delux e outros. Não se pergunta: o receptor conta sozinho a cada 2 a 4 s ----
    public static bool IsBeken(int vid, int pid) => vid == 0x1D57 && pid is 0xFA60 or 0xFA61 or 0xFA55 or 0xFA65 or 0x2015 or 0x212C;
    public static MouseSay? BekenSays(int pid, ReadOnlySpan<byte> f)
    {
        if (f.Length < 5 || f[0] != 3 || f[2] is not (0x40 or 0x41)) return null;
        if (f[1] == 0 && f[2] == 0x40 && f[3] is 0x13 or 0x33 or 0x73 or 0xF3 or 0x17 or 0x37 or 0x77 or 0xF7) return new((f[3] >> 4) switch { 1 => 25, 3 => 50, 7 => 75, _ => 100 });
        if (pid == 0xFA65 && f[3] == 2) return new(100);
        return MouseSay.Level(pid is 0xFA60 or 0xFA61 && f[1] is 0x10 or 0x4D or 0x85 && f[4] <= 10 ? f[4] * 10 : f[4], f[3] == 3 || f[1] == 0x4E && f[3] == 2);
    }

    // HyperX -------------------------------------------------------------------------------------
    /// <returns>As perguntas, na ordem. Vazio em modelo desconhecido.</returns>
    public static byte[][] HyperX(int vid, int pid) => (vid, pid) switch { (0x03F0, 0x0F98 or 0x0AB5) => [[0, 0x52, 1], [0, 0x50, 2]], (0x03F0, 0x0D97) => [[0, 0x50, 2]], (0x0951, 0x16E1 or 0x16E2) => [[0, 0x51]], _ => [] };
    public static MouseSay? HyperXSays(int vid, ReadOnlySpan<byte> f)
    {
        if (f.Length < 6) return null;
        if (vid == 0x0951) return f[0] == 0x51 && f[1] == 0 && f[2] == 0 && f[3] == 3 ? MouseSay.Level(f[4], f[5] == 1) : null;
        return f[0] == 0x53 && f[1] == 1 && f[2] == 0 ? MouseSay.Away : f[0] == 0x51 && f[1] == 2 ? MouseSay.Level(f[2], f[3] == 1 && f[2] < 100) : null;
    }

    private static readonly string[] Air = ["wireless", "2.4g", "2.4 g", "receiver", "dongle", "nano", "sem fio", "lightspeed", "hyperspeed"];
    /// <summary>O nome que o aparelho dá a si mesmo diz que ele é sem fio.</summary>
    public static bool SaysWireless(string product) => Air.Any(a => product.Contains(a, StringComparison.OrdinalIgnoreCase));
    /// <summary>"2.4G Wireless Receiver" não diz de quem é: vira um nome que se entende.</summary>
    public static string Name(string product)
    {
        var left = product.Trim(); foreach (var a in Air.Concat(["mouse", "usb", "device", "compx", "gaming", "1k", "4k", "8k", "ghz"])) left = left.Replace(a, "", StringComparison.OrdinalIgnoreCase);
        return left.Count(char.IsLetter) >= 3 ? product.Trim() : "Mouse sem fio";
    }
}

/// <summary>
/// Mouse sem fio com receptor próprio. Pergunta a carga a quem se sabe perguntar. Quem não sabe responder também aparece, com um traço e o motivo: o Lastro nunca inventa o número.
/// </summary>
internal static class Mice
{
    /// <summary>Uma porta do aparelho. O mesmo receptor costuma abrir várias.</summary>
    private sealed record Door(string Path, int Vid, int Pid, int Mi, int Page, int Usage, int In, int Out, int Feature, string Product);
    private sealed class Seat(int vid, Door[] doors) { public readonly int Vid = vid; public readonly Door[] Doors = doors; public MouseSay? Said; public long At; public bool Away, Asked, Speaks; public string Name = "Mouse sem fio"; }
    private static readonly Lock Gate = new();
    private static Seat[] _seats = []; private static string _paths = "";
    private const int KeepMs = 30 * 60_000;

    private static string Paths() => string.Join('|', Wireless.HidPaths().Where(p => p.Contains("vid_", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal));
    /// <returns>O número depois da etiqueta no caminho do Windows; −1 sem ela.</returns>
    internal static int Hex(string path, string tag, int digits) => path.IndexOf(tag, StringComparison.OrdinalIgnoreCase) is >= 0 and var i && i + tag.Length + digits <= path.Length && int.TryParse(path.AsSpan(i + tag.Length, digits), System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : -1;

    private static Door? Look(string path)
    {
        using var h = Hid.Open(path, 0);
        if (h.IsInvalid) return null;
        var (usage, page, i, o, f) = Wireless.AllCaps(h);
        return page == 0 && usage == 0 ? null : new(path, Hex(path, "vid_", 4), Hex(path, "pid_", 4), Hex(path, "mi_", 2), page, usage, i, o, f, Hid.Product(h));
    }

    public static void Ask()
    {
        var paths = Paths();
        if (paths != _paths)
        {
            // Mesma marca no cabo e no receptor é o mesmo mouse: um lugar só, e vale quem responder
            var found = paths.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(Look).OfType<Door>().Where(d => d.Vid > 0).GroupBy(d => d.Vid)
                .Where(g => g.Any(d => Speaks(d, g)) || g.Any(d => d is { Page: 1, Usage: 2 } && (d.Vid == 0x3554 || MouseTalk.SaysWireless(d.Product)))).Select(g => new Seat(g.Key, [.. g])).ToArray();
            lock (Gate)
            {
                foreach (var s in found) if (_seats.FirstOrDefault(o => o.Vid == s.Vid) is { } was) (s.Said, s.At, s.Name) = (was.Said, was.At, was.Name);
                (_seats, _paths) = (found, paths);
            }
        }
        Seat[] all; lock (Gate) all = _seats;
        foreach (var s in all)
        {
            MouseSay? said = null; var away = false; Door? who = null; var speaks = false;
            foreach (var one in s.Doors.GroupBy(d => d.Pid))
            {
                var doors = one.ToArray(); if (!doors.Any(d => Speaks(d, doors))) continue;
                speaks = true;
                MouseSay? r = null;
                try { r = Talk(doors); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException) { }
                if (r is { Percent: null }) away = true; else if (r is not null) { (said, who) = (r, doors[0]); if (r.Value.Charging) break; }
            }
            lock (Gate)
            {
                (s.Asked, s.Away, s.Speaks) = (true, away && said is null, speaks);
                if (said is not null) (s.Said, s.At) = (said, Environment.TickCount64);
                var named = s.Doors.Where(d => who is null || d.Pid == who.Pid).Select(d => MouseTalk.Name(d.Product)).FirstOrDefault(n => n != "Mouse sem fio");
                if (named is not null) s.Name = named;
            }
        }
    }

    public static WirelessBattery[] Known(bool logitech, out string paths)
    {
        paths = Paths(); var here = paths.Split('|').ToHashSet(StringComparer.Ordinal); var now = Environment.TickCount64;
        lock (Gate)
            return [.. _seats.Where(s => s.Asked && !(s.Vid == 0x046D && logitech) && s.Doors.Any(d => here.Contains(d.Path))).Select(s =>
            {
                var id = $"mouse{s.Vid:X4}";
                if (s.Said is { } v && now - s.At < KeepMs) return new WirelessBattery(id, s.Name, "mouse", v.Percent, null, v.Charging, (int)((now - s.At) / 60_000));
                return new(id, s.Name, "mouse", null, null, false, Note: s.Away ? "dormindo ou desligado agora" : s.Speaks || s.Vid == 0x046D ? "sem resposta agora" : "este modelo não informa a bateria ao Windows");
            })];
    }
    private static bool Speaks(Door d, IEnumerable<Door> all) =>
        d is { Page: 0xFF02, Usage: 2 } && MouseTalk.IsCompX(d.Vid, d.Pid, all.Any(x => x.Pid == d.Pid && x is { Page: 0xFF04, Usage: 2 }), all.Any(x => x.Pid == d.Pid && x.Page == 0xFF01))
        || d.Feature == 91 && MouseTalk.IsRazer(d.Vid, d.Pid) || MouseTalk.Steel(d.Vid, d.Pid) is { } s && Vendor(d) && d.Mi == s.Mi || Vendor(d) && MouseTalk.IsAsus(d.Vid, d.Pid)
        || d is { Page: 0xFFFF, Feature: 65 } && MouseTalk.IsSino(d.Vid, d.Pid) || d.Page == 0x0A && d.In >= 5 && MouseTalk.IsBeken(d.Vid, d.Pid) || Vendor(d) && MouseTalk.HyperX(d.Vid, d.Pid).Length > 0;
    private static bool Vendor(Door d) => d is { Page: >= 0xFF00, In: >= 5, Out: >= 3 };

    private static MouseSay? Talk(Door[] doors)
    {
        MouseSay? last = null;
        foreach (var d in doors.Where(d => Speaks(d, doors)).OrderByDescending(d => d.Page == 0xFF01))
        {
            var said = d.Vid switch
            {
                0x1532 => Razer(d), 0x1038 => Simple(d, [MouseTalk.Steel(d.Vid, d.Pid)!.Value.Ask], f => MouseTalk.SteelSays(d.Pid, f)), 0x0B05 => Simple(d, [MouseTalk.AsusAsk(d.Pid)], f => MouseTalk.AsusSays(d.Pid, f)),
                0x03F0 or 0x0951 => Simple(d, MouseTalk.HyperX(d.Vid, d.Pid), f => MouseTalk.HyperXSays(d.Vid, f)), 0x1D57 => Beken(d),
                _ => d.Page == 0xFFFF ? Sino(d) : CompX(d, doors),
            };
            if (said is { Percent: not null }) return said;
            last ??= said;
        }
        return last;
    }

    private static MouseSay? Simple(Door d, byte[][] asks, Func<byte[], MouseSay?> read)
    {
        using var hid = Hid.Talk(d.Path, d.In); if (hid is null) return null;
        for (var n = 0; n < 2; n++)
            foreach (var ask in asks)
            {
                hid.Write(ask, d.Out); var end = Environment.TickCount64 + 700;
                while (hid.Read(end) is { } f) if (read(f) is { } said) return said;
            }
        return null;
    }
    private static MouseSay? Beken(Door d)
    {
        using var hid = Hid.Talk(d.Path, d.In, false); if (hid is null) return null;
        MouseSay? was = null; var end = Environment.TickCount64 + 5000;
        while (hid.Read(end) is { } f)
        {
            if (MouseTalk.BekenSays(d.Pid, f) is not { } said) continue;
            if (said == was || f[1] == 0x0E) return said; // um conta a cada 4 s; dos outros, vale o que se repete
            was = said;
        }
        return was is { Percent: < 100 } ? was : null; // logo que a ligação volta alguns mandam um 100 errado
    }
    private static MouseSay? Sino(Door d)
    {
        using var h = Hid.Open(d.Path, 0); if (h.IsInvalid || !Hid.Put(h, MouseTalk.SinoAsk())) return null;
        for (var n = 0; n < 6; n++) { Thread.Sleep(50); if (Hid.Get(h, 0, 65) is { } f && MouseTalk.SinoSays(f) is { } said) return said; }
        return null;
    }
    private static MouseSay? Razer(Door d)
    {
        using var h = Hid.Open(d.Path, 0); if (h.IsInvalid) return null;
        byte? One(byte what)
        {
            for (var t = 0; t < 2; t++)
            {
                if (!Hid.Put(h, MouseTalk.RazerAsk(d.Pid, what))) return null;
                for (var n = 0; n < 8; n++) { Thread.Sleep(40); if (Hid.Get(h, 0, 91) is { } f && MouseTalk.RazerSays(f, what) is { } v) return v; }
            }
            return null;
        }
        return One(0x80) is { } level ? MouseTalk.RazerLevel(level, level > 0 && One(0x84) is 1) : null;
    }

    /// <summary>
    /// Este chip às vezes ignora a primeira pergunta, então ela se repete a cada meio segundo. Antes da carga pergunta se o mouse está acordado:
    /// pedir a carga a quem dorme faria o receptor ficar procurando por ele.
    /// </summary>
    private static MouseSay? CompX(Door d, Door[] doors)
    {
        var tenths = MouseTalk.Tenths(d.Vid, d.Pid); var end = Environment.TickCount64 + 4000; var gone = 0;
        if (d is { In: >= 17, Out: >= 17 } || doors.Any(x => x.Page == 0xFF01 && x.In >= 8))
        {
            var apart = d.In < 17 ? doors.First(x => x.Page == 0xFF01 && x.In >= 8) : d;
            using var hid = Hid.Talk(apart.Path, apart.In, apart == d); if (hid is null) return null;
            using var way = apart == d ? null : Hid.Open(d.Path, d.Out >= 17 && d.Feature < 17 ? 0x40000000u : 0u);
            void Send(byte[] b) { if (way is null) hid.Write(b, d.Out); else if (d.Feature >= 17) Hid.Put(way, b); else Hid.Out(way, b, d.Out); }
            bool? awake = null;
            for (var n = 0; Environment.TickCount64 < end; n++)
            {
                Send(MouseTalk.CompXHere); if (awake == true || awake is null && n > 0) Send(MouseTalk.CompXLevel);
                var turn = Math.Min(end, Environment.TickCount64 + 500);
                while (hid.Read(turn) is { } f)
                {
                    if (MouseTalk.CompXSays(f, tenths) is { } said) return said;
                    if (MouseTalk.CompXAwake(f) is not { } a) continue;
                    if (a && awake != true) Send(MouseTalk.CompXLevel);
                    awake = a; gone = a ? 0 : gone + 1; if (gone >= 2) return MouseSay.Away;
                }
            }
            return null;
        }
        if (d.Feature < 17) return null;
        using var h = Hid.Open(d.Path, 0); if (h.IsInvalid) return null;
        byte[]? One(byte[] ask)
        {
            if (!Hid.Put(h, ask)) return null;
            for (var n = 0; n < 4; n++) { Thread.Sleep(100); if (Hid.Get(h, 8, 17) is { } f && !f.AsSpan().SequenceEqual(ask)) return f; }
            return null;
        }
        while (Environment.TickCount64 < end)
        {
            if (One(MouseTalk.CompXHere) is { } s && MouseTalk.CompXAwake(s) == false) { if (++gone >= 2) return MouseSay.Away; }
            else if (One(MouseTalk.CompXLevel) is { } f && MouseTalk.CompXSays(f, tenths) is { } said) return said;
            Thread.Sleep(200);
        }
        return null;
    }
}

/// <summary>Uma conversa com um aparelho HID. As mensagens daqui só perguntam.</summary>
internal sealed class Hid(FileStream io, int size) : IDisposable
{
    /// <summary>Com acesso 0 abre até a porta do próprio mouse, que o Windows guarda para si.</summary>
    public static SafeFileHandle Open(string path, uint access) => CreateFileW(path, access, 3, 0, 3, 0, 0);
    public static Hid? Talk(string path, int size, bool write = true)
    {
        var h = CreateFileW(path, write ? 0xC0000000 : 0x80000000, 3, 0, 3, 0x40000000, 0);
        if (h.IsInvalid) { h.Dispose(); return null; }
        try { return new(new FileStream(h, write ? FileAccess.ReadWrite : FileAccess.Read, 0, true), Math.Max(size, 8)); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { h.Dispose(); return null; }
    }
    public void Write(byte[] what, int size)
    {
        var b = new byte[Math.Max(size, what.Length)]; what.CopyTo(b, 0);
        using var stop = new CancellationTokenSource(1000);
        io.WriteAsync(b, stop.Token).AsTask().GetAwaiter().GetResult();
    }
    /// <returns>A próxima mensagem, sem o zero que o Windows põe na frente das que não têm número. Nulo no fim do prazo.</returns>
    public byte[]? Read(long until)
    {
        var left = until - Environment.TickCount64; if (left <= 0) return null;
        using var stop = new CancellationTokenSource((int)left); var b = new byte[size];
        try { var n = io.ReadAsync(b, stop.Token).AsTask().GetAwaiter().GetResult(); return n == 0 ? null : b[0] == 0 ? b[1..n] : b[..n]; }
        catch (OperationCanceledException) { return null; }
    }
    public static bool Put(SafeFileHandle h, byte[] b) => HidD_SetFeature(h, b, b.Length);
    public static bool Out(SafeFileHandle h, byte[] what, int size) { var b = new byte[Math.Max(size, what.Length)]; what.CopyTo(b, 0); return HidD_SetOutputReport(h, b, b.Length); }
    public static byte[]? Get(SafeFileHandle h, byte id, int size) { var b = new byte[size]; b[0] = id; return HidD_GetFeature(h, b, size) ? b : null; }
    public static string Product(SafeFileHandle h) { var b = new char[127]; return HidD_GetProductString(h, b, 254) ? new string(b).Split('\0')[0].Trim() : ""; }
    public void Dispose() { try { io.Dispose(); } catch (IOException) { } }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sa, uint mode, uint flags, nint template);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetFeature(SafeFileHandle h, [In, Out] byte[] b, int n);
    [DllImport("hid", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetProductString(SafeFileHandle h, [Out] char[] b, int n);
}

/// <summary>
/// Quando avisar sobre a bateria: uma vez ao chegar em 15 %, uma vez ao encher. Só fala de novo depois que a situação mudou de verdade. Leitura velha não avisa nada.
/// </summary>
public sealed class BatteryNotices
{
    public const int LowPct = 15, RestPct = 20, UsedPct = 95;
    private readonly Dictionary<string, (bool Low, bool Used)> _known = [];

    public (string Title, string Text)? Next(IEnumerable<WirelessBattery> now)
    {
        foreach (var b in now)
        {
            if (b.AgeMin >= 5 || b.Percent is null && b.Word is null) continue;
            var (told, used) = _known.GetValueOrDefault(b.Id);
            // Controle que só fala em faixas: "vazia" é a única abaixo dos 15 %
            var low = b.Percent is { } p ? p <= LowPct : b.Word == "vazia"; var rested = b.Percent is { } q ? q >= RestPct : b.Word is "média" or "cheia"; var full = b.Percent is { } f ? f >= 100 : b.Word == "cheia";
            if (low && !b.Charging && !told) { _known[b.Id] = (true, true); return ("Pouca bateria", $"{b.Name}: {b.Text}. Hora de carregar."); }
            if (full && used) { _known[b.Id] = (false, false); return ("Bateria cheia", $"{b.Name} já pode sair do carregador."); }
            _known[b.Id] = (told && !rested && !b.Charging, used || (b.Percent is { } u ? u <= UsedPct : b.Word is "vazia" or "baixa"));
        }
        return null;
    }
}
