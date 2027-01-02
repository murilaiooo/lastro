using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Contracts;

/// <summary>Bateria de um aparelho sem fio. Sem leitura não há número: ou vem a porcentagem, ou só a palavra que o aparelho informa.</summary>
/// <param name="Kind">mouse, teclado, fone, controle ou outro.</param>
/// <param name="AgeMin">Minutos desde a leitura. Aparelho dormindo não responde, e a tela diz a idade do número.</param>
/// <param name="Detail">Cada parte, quando há mais de uma: fone esquerdo, direito e estojo.</param>
/// <param name="Word">Quando o aparelho só informa faixas: vazia, baixa, média ou cheia.</param>
/// <param name="Note">Por que não há número, quando não há.</param>
public sealed record WirelessBattery(string Id, string Name, string Kind, int? Percent, string? Word, bool Charging, int AgeMin = 0, string? Detail = null, string? Note = null)
{
    public string Full => (Detail ?? Text) + (Charging ? ", carregando" : "") + (AgeMin >= 5 ? $", lida há {AgeMin} min" : "");
    public string Text => Percent is { } p ? $"{p} %" : Word ?? Note ?? "sem leitura";
}

/// <summary>
/// Bateria de mouse, teclado, fone e controle sem fio. Só pergunta, nunca muda nada no aparelho. Três fontes públicas:
/// o que o próprio Windows sabe dos aparelhos Bluetooth, o protocolo HID++ 2.0 documentado pela Logitech e o XInput.
/// Nome e número ficam na memória: nada é gravado nem enviado.
/// </summary>
public static class Wireless
{
    private static readonly Lock Gate = new();

    /// <summary>Pergunta a todos, inclusive aos que demoram a responder. Leva de 4 a 15 s.</summary>
    public static WirelessBattery[] Read() { Ask(); return Now(out _); }

    /// <summary>Só a parte demorada: aparelhos com receptor próprio e fones da Apple.</summary>
    public static void Ask()
    {
        lock (Gate)
        {
            Logitech.Ask(); Mice.Ask();
            foreach (var model in Bluetooth(false, out _).Select(b => b.Model).Where(m => m > 0).Distinct())
                if (AppleBuds.Listen(model, 8000) is { Percent: not null } note) lock (Buds) Buds[model] = (note, Environment.TickCount64);
        }
    }

    /// <summary>Quem está ligado neste instante, em poucos milésimos: quem liga ou desliga aparece e some logo. Os demorados entram com a última resposta.</summary>
    /// <param name="who">Muda quando um aparelho chega ou sai: é a hora de perguntar de novo.</param>
    public static WirelessBattery[] Now(out string who)
    {
            var near = Bluetooth(true, out var away); var lg = Logitech.Known(away);
            var known = Join(near.Where(n => n.Value is not null).Select(n => n.Value!), lg);
            var all = known.Concat(Mice.Known(lg.Length > 0 || known.Any(k => k.Kind == "mouse"), out var paths));
            var pads = known.All(k => k.Kind != "controle") ? Pads() : [];
            who = string.Join('|', near.Select(n => n.Id).Concat(pads.Select(p => p.Id)).Order()) + "|" + paths;
            return [.. all.Concat(pads).OrderBy(b => Array.IndexOf(Order, b.Kind) is >= 0 and var i ? i : 9).ThenBy(b => b.Name, StringComparer.CurrentCulture)];
    }
    /// <summary>O mesmo aparelho Bluetooth pode responder ao Windows e ao Lastro: fica um só. Quem diz o que ele é, é o próprio aparelho; o número é o mais novo.</summary>
    public static WirelessBattery[] Join(IEnumerable<WirelessBattery> windows, IEnumerable<WirelessBattery> own)
    {
        var mine = own.ToDictionary(o => o.Id); var l = new List<WirelessBattery>();
        foreach (var w in windows)
        {
            if (!mine.Remove(w.Id, out var o)) { l.Add(w); continue; }
            var b = o.Percent is null && o.Word is null && w.Percent is not null || o.AgeMin >= 5 && w.Percent is not null ? w with { Charging = o.Charging && o.AgeMin < 5 } : o;
            l.Add(b with { Name = w.Name, Kind = o.Kind == "outro" ? w.Kind : o.Kind });
        }
        return [.. l, .. mine.Values];
    }
    private static readonly Dictionary<int, (AppleBuds.Note Note, long At)> Buds = [];
    private static readonly string[] Order = ["mouse", "teclado", "fone", "controle"];

    // Bluetooth -----------------------------------------------------------------------------
    private static readonly PropKey Battery = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2), Connected = new("83DA6326-97A6-4088-9453-A1923F573B29", 15),
        Container = new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2), Friendly = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14), Class = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 9), Hardware = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 3),
        Sort = new("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A", 10);

    private sealed record Near(string Id, int Model, WirelessBattery? Value);
    /// <param name="away">Os que o Windows diz que estão desconectados agora.</param>
    private static Near[] Bluetooth(bool values, out HashSet<string> away)
    {
        away = [];
        var nodes = new List<(string Id, uint Node, Guid Box)>();
        foreach (var bus in new[] { "BTHLE", "BTHLEDEVICE", "BTHENUM", "HID" })
            foreach (var id in Ids(bus))
                if (CM_Locate_DevNodeW(out var n, id, 0) == 0 && Prop(n, Container) is { Length: 16 } g) nodes.Add((id, n, new(g)));
        var found = new List<Near>();
        foreach (var box in nodes.GroupBy(n => n.Box))
        {
            // O Windows guarda o último número de quem já saiu: só vale conectado
            var root = box.FirstOrDefault(n => n.Id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase) || n.Id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase));
            if (root.Id is null) continue;
            var id = "bt" + box.Key.ToString("N"); var ids = box.Select(n => n.Id).ToArray(); var input = ids.Any(i => i.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase));
            // Há aparelho em que o Windows não diz se está conectado. Num mouse ou teclado isso não pode esconder a bateria
            var on = Prop(root.Node, Connected);
            if (on is { Length: > 0 } ? on[0] == 0 : !input) { away.Add(id); continue; }
            var name = Str(Prop(root.Node, Friendly)) is { Length: > 0 } s ? s : "Aparelho Bluetooth";
            if (box.Select(n => Prop(n.Node, Battery)).FirstOrDefault(b => b is { Length: 1 } && b[0] <= 100) is { } level)
            {
                if (!values) { found.Add(new(id, 0, null)); continue; }
                var kind = Kind(ids, [.. box.Select(n => Str(Prop(n.Node, Hardware)))], [.. box.Select(n => Str(Prop(n.Node, Class)))], name, box.Select(n => Prop(n.Node, Sort)).FirstOrDefault(b => b is { Length: 4 }) is { } s4 ? BitConverter.ToInt32(s4) : null);
                if (kind is not null) found.Add(new(id, 0, new(id, name, kind, level[0], null, false)));
            }
            else if (box.Any(n => Str(Prop(n.Node, Class)) == "Mouse")) found.Add(new(id, 0, values ? new(id, name, "mouse", null, null, false, Note: ids.Any(HidPp.Ours) ? "sem resposta agora" : "este modelo não informa a bateria ao Windows") : null));
            else if (ids.Any(HidPp.Ours)) found.Add(new(id, 0, null)); // chegou um Logitech: é a hora de perguntar a ele
            else if (box.Select(n => Model(n.Id)).FirstOrDefault(m => m > 0) is > 0 and var model)
            {
                (AppleBuds.Note Note, long At) l; bool heard; lock (Buds) heard = Buds.TryGetValue(model, out l);
                var age = Environment.TickCount64 - l.At;
                found.Add(new(id, model, heard && age < 30 * 60_000 ? new(id, name, "fone", l.Note.Percent, null, l.Note.Charging, (int)(age / 60_000), l.Note.Detail) : null));
            }
        }
        return [.. found];
    }

    /// <summary>Modelo de um fone da Apple, pelo número de fabricante (004C) que o Windows põe no caminho do aparelho.</summary>
    public static int Model(string id) => id.IndexOf("VID&0001004C_PID&", StringComparison.OrdinalIgnoreCase) is >= 0 and var at && id.Length >= at + 21
        && int.TryParse(id.AsSpan(at + 17, 4), System.Globalization.NumberStyles.HexNumber, null, out var m) ? m : 0;

    /// <summary>O que é um aparelho Bluetooth, pelo que o Windows montou para ele. Nulo em celular, relógio, outro computador e tudo que não é de entrada nem de som: a bateria deles não interessa aqui.</summary>
    /// <param name="sort">A classe que o aparelho Bluetooth clássico anuncia. Nula nos de baixa energia.</param>
    public static string? Kind(string[] ids, string[] hardware, string[] classes, string name, int? sort)
    {
        bool Id(string what) => ids.Any(i => i.Contains(what, StringComparison.OrdinalIgnoreCase));
        bool Hard(string what) => hardware.Any(h => h.Contains(what, StringComparison.OrdinalIgnoreCase));
        var major = sort >> 8 & 0x1F; // 1 computador, 2 telefone, 3 rede, 4 som, 5 entrada, 6 imagem, 7 relógio, 8 brinquedo, 9 saúde
        if (major is 1 or 2 or 3 or 6 or 7 or 8 or 9) return null;
        // Agenda, mensagens e o lado de quem faz a ligação só existem em telefone; som que só sai dele, também
        if (major is null && (Id("{0000111F-") || Id("{00001112-") || Id("{0000112F-") || Id("{00001132-") || Id("{0000110A-") && !Id("{0000110B-"))) return null;
        if (Hard("HID_DEVICE_SYSTEM_GAME") || Hard("IG_00") || Hard("UP:0001_U:0005")) return "controle";
        bool mouse = classes.Contains("Mouse"), keys = classes.Contains("Keyboard");
        // Mouse com botões programáveis também se apresenta como teclado, e teclado com roda também como mouse: aí o nome desempata
        if (mouse && keys) return new[] { "key", "teclado", "tastatur", "clavier" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)) ? "teclado" : "mouse";
        return mouse ? "mouse" : keys ? "teclado" : major == 4 || classes.Contains("MEDIA") ? "fone" : ids.Any(i => i.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase)) ? "outro" : null;
    }

    /// <summary>O aparelho Bluetooth dono desta porta, com o mesmo nome que ele tem na lista do Windows. Nulo fora do Bluetooth.</summary>
    internal static string? Owner(string path) => HidPp.Direct(path) && CM_Locate_DevNodeW(out var n, HidPp.Instance(path), 0) == 0 && Prop(n, Container) is { Length: 16 } g ? "bt" + new Guid(g).ToString("N") : null;

    private static string[] Ids(string bus)
    {
        if (CM_Get_Device_ID_List_SizeW(out var n, bus, 0x101) != 0 || n < 2) return []; // por barramento, só os presentes
        var l = new char[n];
        return CM_Get_Device_ID_ListW(bus, l, n, 0x101) == 0 ? new string(l).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    }
    private static byte[]? Prop(uint node, PropKey key)
    {
        var n = 0; var k = key;
        if (CM_Get_DevNode_PropertyW(node, ref k, out _, null, ref n, 0) != 26 || n is <= 0 or > 65536) return null;
        var b = new byte[n];
        return CM_Get_DevNode_PropertyW(node, ref k, out _, b, ref n, 0) == 0 ? b : null;
    }
    private static string Str(byte[]? b) => b is null ? "" : System.Text.Encoding.Unicode.GetString(b).TrimEnd('\0');

    // Controles com receptor próprio: só faixas -----------------------------------------------
    private static WirelessBattery[] Pads()
    {
        var l = new List<WirelessBattery>();
        try
        {
            for (var i = 0; i < 4; i++)
                if (XInputGetBatteryInformation(i, 0, out var b) == 0 && b.Type is 2 or 3 && b.Level <= 3)
                    l.Add(new("x" + i, i == 0 ? "Controle" : $"Controle {i + 1}", "controle", null, new[] { "vazia", "baixa", "média", "cheia" }[b.Level], false));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return [.. l];
    }

    internal static string[] HidPaths()
    {
        HidD_GetHidGuid(out var g);
        if (CM_Get_Device_Interface_List_SizeW(out var n, ref g, null, 0) != 0 || n < 2) return [];
        var l = new char[n];
        return CM_Get_Device_Interface_ListW(ref g, null, l, n, 0) == 0 ? new string(l).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    }
    /// <returns>Página de uso, tamanho da entrada e da saída, em bytes.</returns>
    internal static (int Page, int In, int Out) Caps(SafeFileHandle h)
    {
        if (!HidD_GetPreparsedData(h, out var p)) return default;
        var c = new ushort[32]; var ok = HidP_GetCaps(p, c) == 0x110000; HidD_FreePreparsedData(p);
        return ok ? (c[1], c[2], c[3]) : default;
    }
    internal static (int Usage, int Page, int In, int Out, int Feature) AllCaps(SafeFileHandle h)
    {
        if (!HidD_GetPreparsedData(h, out var p)) return default;
        var c = new ushort[32]; var ok = HidP_GetCaps(p, c) == 0x110000; HidD_FreePreparsedData(p);
        return ok ? (c[0], c[1], c[2], c[3], c[4]) : default;
    }
    internal static SafeFileHandle Open(string path) => CreateFileW(path, 0xC0000000, 3, 0, 3, 0x40000000, 0);

    [StructLayout(LayoutKind.Sequential)] private struct PropKey(string id, uint pid) { public Guid Id = new(id); public uint Pid = pid; }
    [StructLayout(LayoutKind.Sequential)] private struct PadBattery { public byte Type, Level; }
    [DllImport("xinput1_4")] private static extern int XInputGetBatteryInformation(int user, byte device, out PadBattery b);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out int n, string filter, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] b, int n, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint node, string id, int flags);
    [DllImport("cfgmgr32")] private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropKey key, out uint type, [Out] byte[]? b, ref int n, int flags);
    [DllImport("hid")] private static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out nint p);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint p);
    [DllImport("hid")] private static extern int HidP_GetCaps(nint p, [Out] ushort[] caps);
    [DllImport("cfgmgr32")] private static extern int CM_Get_Device_Interface_List_SizeW(out int n, ref Guid g, [MarshalAs(UnmanagedType.LPWStr)] string? id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid g, string? id, [Out] char[] b, int n, int flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sa, uint mode, uint flags, nint template);
}

/// <summary>As contas do HID++ 2.0, sem aparelho nenhum, para poderem ser provadas.</summary>
public static class HidPp
{
    public const byte Long = 0x11, Mine = 0x0B; // Mine marca as nossas perguntas: outro programa pode conversar com o mesmo receptor
    public const int Root = 0x0000, NameType = 0x0005, Level = 0x1000, Voltage = 0x1001, Unified = 0x1004;

    public static byte[] Ask(byte device, byte feature, byte function, params byte[] args)
    {
        var b = new byte[20];
        (b[0], b[1], b[2], b[3]) = (Long, device, feature, (byte)(function << 4 | Mine));
        args.CopyTo(b, 4);
        return b;
    }
    /// <returns>Os 16 bytes da resposta; vazio quando o aparelho recusou; nulo quando a mensagem é de outra conversa.</returns>
    public static byte[]? Answer(ReadOnlySpan<byte> got, ReadOnlySpan<byte> asked)
    {
        // No Bluetooth a pergunta vai para FF, e alguns aparelhos respondem como 00
        if (got.Length < 20 || got[0] != Long || got[1] != asked[1] && (asked[1] != 0xFF || got[1] != 0)) return null;
        if (got[2] == 0xFF && got[3] == asked[2] && got[4] == asked[3]) return [];
        return got[2] == asked[2] && got[3] == asked[3] ? got[4..20].ToArray() : null;
    }
    public static (int? Percent, string? Word, bool Charging)? Reading(int feature, byte[] r) => feature switch
    {
        // Carregando, muitos respondem zero, que não é um número. Cheio, eles dizem
        Unified or Level when r.Length >= 3 && r[0] == 0 && r[2] == 3 => (100, null, true),
        Unified when r.Length >= 3 => (r[0] is > 0 and <= 100 ? r[0] : null, (r[1] & 8) != 0 ? "cheia" : (r[1] & 4) != 0 ? "média" : (r[1] & 2) != 0 ? "baixa" : (r[1] & 1) != 0 ? "vazia" : null, r[2] is 1 or 2 or 3),
        Level when r.Length >= 3 => (r[0] is > 0 and <= 100 ? r[0] : null, null, r[2] is 1 or 2 or 3 or 4),
        _ => null,
    };
    /// <summary>A porta é de um aparelho da Logitech. No cabo e no receptor o Windows escreve VID_046D; no Bluetooth, VID&02046D ou VID&0002046D.</summary>
    public static bool Ours(string path) => path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase) || Direct(path);
    /// <summary>Ligado por Bluetooth, sem receptor no meio.</summary>
    public static bool Direct(string path) => path.Contains("vid&02046d", StringComparison.OrdinalIgnoreCase) || path.Contains("vid&0002046d", StringComparison.OrdinalIgnoreCase);
    /// <summary>Com quem falar nesta porta: FF é o próprio aparelho; de 1 a 6, os que estão no receptor. Os receptores têm número C5xx.</summary>
    public static byte[] Slots(string path) => Direct(path) ? [0xFF] : path.Contains("pid_c5", StringComparison.OrdinalIgnoreCase) ? [1, 2, 3, 4, 5, 6] : [0xFF, 1, 2, 3, 4, 5, 6];
    /// <summary>Do caminho da porta ao nome do aparelho no Windows.</summary>
    public static string Instance(string path) { var p = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path; var end = p.LastIndexOf("#{", StringComparison.Ordinal); return (end > 0 ? p[..end] : p).Replace('#', '\\'); }
    public static string Kind(int type) => type switch { 0 or 2 => "teclado", 3 or 4 or 5 => "mouse", 8 => "fone", 10 or 11 or 12 => "controle", _ => "outro" };
}

/// <summary>Aparelhos da Logitech, no receptor, no cabo ou no Bluetooth. Acha cada um e, depois, só pergunta a bateria.</summary>
internal static class Logitech
{
    private sealed record Seat(string Path, HidPpTalk.Found Who, string Id);
    private static Seat[] _seats = [];
    private static string _paths = "";
    private static long _looked;
    private static readonly Dictionary<string, (WirelessBattery Value, string Path, long At)> Last = [];

    private static string[] Paths() => [.. Wireless.HidPaths().Where(HidPp.Ours).Order(StringComparer.Ordinal)];

    public static void Ask()
    {
        var paths = Paths(); var now = Environment.TickCount64; var same = string.Join('|', paths);
        // De meia em meia hora confere tudo de novo: outro aparelho pode ter tomado o lugar no receptor
        if (same != _paths || now - _looked > 30 * 60_000) (_seats, _paths, _looked) = ([], same, now);
        var seats = new List<Seat>();
        foreach (var path in paths)
        {
            using var talk = Open(path); if (talk is null) continue;
            // Quem dormia na primeira procura aparece na seguinte: os lugares vazios são chamados toda vez
            var mine = _seats.Where(s => s.Path == path).ToList(); var empty = HidPp.Slots(path).Except(mine.Select(s => s.Who.Device)).ToArray();
            if (mine.All(s => s.Who.Device != 0xFF)) foreach (var f in talk.Find(empty)) mine.Add(new(path, f, Wireless.Owner(path) ?? $"lg{path.GetHashCode()}{f.Device}"));
            foreach (var s in mine)
                if (talk.Battery(s.Who) is { } b)
                    lock (Last) Last[s.Id] = (new(s.Id, s.Who.Name, s.Who.Kind, b.Percent, b.Percent is null ? b.Word : null, b.Charging, Note: b.Percent is null && b.Word is null ? "não informa o número enquanto carrega" : null), path, Environment.TickCount64);
            seats.AddRange(mine);
        }
        _seats = [.. seats];
        lock (Last) foreach (var gone in Last.Keys.Except(seats.Select(s => s.Id)).Where(k => !paths.Contains(Last[k].Path)).ToArray()) Last.Remove(gone);
    }
    /// <param name="away">Bluetooth que o Windows diz que saiu.</param>
    public static WirelessBattery[] Known(HashSet<string> away)
    {
        var here = Paths(); var now = Environment.TickCount64;
        // Dormindo ele não responde. O número fica por até 30 min, apagado e com a idade à vista; depois some
        lock (Last) return [.. Last.Where(l => here.Contains(l.Value.Path) && !away.Contains(l.Key) && now - l.Value.At < 30 * 60_000).Select(l => l.Value.Value with { AgeMin = (int)((now - l.Value.At) / 60_000) })];
    }

    private static HidPpTalk? Open(string path)
    {
        var h = Wireless.Open(path);
        if (h.IsInvalid) { h.Dispose(); return null; }
        if (Wireless.Caps(h) is not { Page: >= 0xFF00, In: 20, Out: 20 }) { h.Dispose(); return null; }
        try { return new(new FileStream(h, FileAccess.ReadWrite, 0, true)); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { h.Dispose(); return null; }
    }
}

/// <summary>Uma conversa HID++ 2.0 por uma porta. Recebe qualquer fluxo de bytes, para poder ser provada com um aparelho de mentira.</summary>
/// <param name="waitMs">Acordando, o rádio leva quase 1 s para a primeira resposta; depois, uns 8 ms.</param>
public sealed class HidPpTalk(Stream io, int waitMs = 1500) : IDisposable
{
    public sealed record Found(byte Device, byte Feature, int Code, string Name, string Kind);

    public IEnumerable<Found> Find(byte[] slots)
    {
        foreach (var d in slots)
        {
            var answered = false;
            foreach (var code in new[] { HidPp.Unified, HidPp.Level })
            {
                if (Feature(d, code) is not { } f) break; // ninguém aqui
                answered = true;
                if (f == 0) continue;
                var (name, kind) = ("Aparelho Logitech", "outro");
                if (Feature(d, HidPp.NameType) is { } n and > 0)
                {
                    if (Ask(d, n, 2) is { Length: > 0 } t) kind = HidPp.Kind(t[0]);
                    if (Ask(d, n, 0) is { Length: > 0 } c && c[0] is > 0 and < 64)
                    {
                        var all = new List<byte>();
                        while (all.Count < c[0] && Ask(d, n, 1, (byte)all.Count) is { Length: > 0 } part) all.AddRange(part);
                        if (all.Count >= c[0]) name = System.Text.Encoding.ASCII.GetString([.. all], 0, c[0]).Trim('\0', ' ');
                    }
                }
                yield return new(d, f, code, name, kind);
                break;
            }
            if (d == 0xFF && answered) yield break; // respondeu por si: não há outros atrás dele
        }
    }
    /// <returns>Nulo sem resposta, ou quando ela não diz nada. Sem número e sem palavra, mas carregando, o aparelho está no cabo e não diz quanto tem.</returns>
    public (int? Percent, string? Word, bool Charging)? Battery(Found who) =>
        Ask(who.Device, who.Feature, (byte)(who.Code == HidPp.Unified ? 1 : 0)) is { } r && HidPp.Reading(who.Code, r) is { } b && (b.Percent is not null || b.Word is not null || b.Charging) ? b : null;

    /// <returns>O lugar do recurso no aparelho; zero quando ele não tem; nulo quando ninguém respondeu.</returns>
    private byte? Feature(byte device, int code) => Ask(device, 0, 0, (byte)(code >> 8), (byte)code) is { Length: > 0 } r ? r[0] : null;
    private byte[]? Ask(byte device, byte feature, byte function, params byte[] args)
    {
        var q = HidPp.Ask(device, feature, function, args);
        using var stop = new CancellationTokenSource(waitMs);
        try
        {
            io.WriteAsync(q, stop.Token).AsTask().GetAwaiter().GetResult();
            var b = new byte[20];
            while (true)
            {
                var n = io.ReadAsync(b, stop.Token).AsTask().GetAwaiter().GetResult();
                if (n == 0) return null;
                if (HidPp.Answer(b.AsSpan(0, n), q) is { } r) return r;
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException) { return null; }
    }
    public void Dispose() { try { io.Dispose(); } catch (IOException) { } }
}
