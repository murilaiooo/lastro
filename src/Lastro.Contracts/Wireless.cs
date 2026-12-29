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
            foreach (var model in Bluetooth(false).Select(b => b.Model).Where(m => m > 0).Distinct())
                if (AppleBuds.Listen(model, 8000) is { Percent: not null } note) lock (Buds) Buds[model] = (note, Environment.TickCount64);
        }
    }

    /// <summary>Quem está ligado neste instante, em poucos milésimos: quem liga ou desliga aparece e some logo. Os demorados entram com a última resposta.</summary>
    /// <param name="who">Muda quando um aparelho chega ou sai: é a hora de perguntar de novo.</param>
    public static WirelessBattery[] Now(out string who)
    {
            var near = Bluetooth(true); var known = near.Where(n => n.Value is not null).Select(n => n.Value!).ToArray();
            var lg = Logitech.Known(out _); var all = known.Concat(lg).Concat(Mice.Known(lg.Length > 0, out var paths));
            var pads = known.All(k => k.Kind != "controle") ? Pads() : [];
            who = string.Join('|', near.Select(n => n.Id).Concat(pads.Select(p => p.Id)).Order()) + "|" + paths;
            return [.. all.Concat(pads).OrderBy(b => Array.IndexOf(Order, b.Kind) is >= 0 and var i ? i : 9).ThenBy(b => b.Name, StringComparer.CurrentCulture)];
    }
    private static readonly Dictionary<int, (AppleBuds.Note Note, long At)> Buds = [];
    private static readonly string[] Order = ["mouse", "teclado", "fone", "controle"];

    // Bluetooth -----------------------------------------------------------------------------
    private static readonly PropKey Battery = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2), Connected = new("83DA6326-97A6-4088-9453-A1923F573B29", 15),
        Container = new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2), Friendly = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14), Class = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 9), Hardware = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 3);

    private sealed record Near(string Id, int Model, WirelessBattery? Value);
    private static Near[] Bluetooth(bool values)
    {
        var nodes = new List<(string Id, uint Node, Guid Box)>();
        foreach (var bus in new[] { "BTHLE", "BTHLEDEVICE", "BTHENUM", "HID" })
            foreach (var id in Ids(bus))
                if (CM_Locate_DevNodeW(out var n, id, 0) == 0 && Prop(n, Container) is { Length: 16 } g) nodes.Add((id, n, new(g)));
        var found = new List<Near>();
        foreach (var box in nodes.GroupBy(n => n.Box))
        {
            // O Windows guarda o último número de quem já saiu: só vale conectado
            var root = box.FirstOrDefault(n => n.Id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase) || n.Id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase));
            if (root.Id is null || Prop(root.Node, Connected) is not { Length: > 0 } on || on[0] == 0) continue;
            var id = "bt" + box.Key.ToString("N"); var name = Str(Prop(root.Node, Friendly)) is { Length: > 0 } s ? s : "Aparelho Bluetooth";
            if (box.Select(n => Prop(n.Node, Battery)).FirstOrDefault(b => b is { Length: 1 } && b[0] <= 100) is { } level)
                found.Add(new(id, 0, values ? new(id, name, Kind(box.Select(n => n.Node)), level[0], null, false) : null));
            else if (box.Any(n => Str(Prop(n.Node, Class)) == "Mouse")) found.Add(new(id, 0, values ? new(id, name, "mouse", null, null, false, Note: "este modelo não informa a bateria ao Windows") : null));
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

    private static string Kind(IEnumerable<uint> nodes)
    {
        var all = nodes.ToArray();
        var hard = string.Join('\n', all.Select(n => Str(Prop(n, Hardware)))); var classes = all.Select(n => Str(Prop(n, Class))).ToArray();
        return hard.Contains("HID_DEVICE_SYSTEM_GAME", StringComparison.OrdinalIgnoreCase) || hard.Contains("IG_00", StringComparison.OrdinalIgnoreCase) || hard.Contains("UP:0001_U:0005", StringComparison.OrdinalIgnoreCase) ? "controle"
            : classes.Contains("Mouse") ? "mouse" : classes.Contains("Keyboard") ? "teclado" : classes.Contains("MEDIA") ? "fone" : "outro";
    }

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
        if (got.Length < 20 || got[0] != Long || got[1] != asked[1]) return null;
        if (got[2] == 0xFF && got[3] == asked[2] && got[4] == asked[3]) return [];
        return got[2] == asked[2] && got[3] == asked[3] ? got[4..20].ToArray() : null;
    }
    public static (int? Percent, string? Word, bool Charging)? Reading(int feature, byte[] r) => feature switch
    {
        Unified when r.Length >= 3 => (r[0] is > 0 and <= 100 ? r[0] : null, (r[1] & 8) != 0 ? "cheia" : (r[1] & 4) != 0 ? "média" : (r[1] & 2) != 0 ? "baixa" : (r[1] & 1) != 0 ? "vazia" : null, r[2] is 1 or 2 or 3),
        Level when r.Length >= 3 => (r[0] is > 0 and <= 100 ? r[0] : null, null, r[2] is 1 or 2 or 3 or 4),
        _ => null,
    };
    public static string Kind(int type) => type switch { 0 or 2 => "teclado", 3 or 4 or 5 => "mouse", 8 => "fone", 11 => "controle", _ => "outro" };
}

/// <summary>Aparelhos da Logitech, no receptor ou direto. Procura uma vez e, depois, só pergunta a bateria de quem achou.</summary>
internal static class Logitech
{
    private sealed record Seat(string Path, byte Device, byte Feature, int Code, string Name, string Kind);
    private static Seat[] _seats = [];
    private static string _paths = "";
    private static long _looked;
    private static readonly Dictionary<Seat, (WirelessBattery Value, long At)> Last = [];

    private static string[] Paths() => [.. Wireless.HidPaths().Where(p => p.Contains("vid_046d", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)];

    public static void Ask()
    {
        var paths = Paths();
        var now = Environment.TickCount64; var same = string.Join('|', paths);
        // Aparelho desligado na hora da procura aparece depois: procura de novo de tempos em tempos
        if (same != _paths || now - _looked > (_seats.Length == 0 ? 1 : 30) * 60_000)
        {
            var found = paths.SelectMany(Find).ToArray();
            _seats = same == _paths ? [.. _seats.Where(o => found.All(f => (f.Path, f.Device) != (o.Path, o.Device))), .. found] : found;
            (_paths, _looked) = (same, now);
            lock (Last) foreach (var gone in Last.Keys.Except(_seats).ToArray()) Last.Remove(gone);
        }
        foreach (var s in _seats)
        {
            using var talk = Talk.Open(s.Path);
            if (talk?.Ask(s.Device, s.Feature, (byte)(s.Code == HidPp.Unified ? 1 : 0)) is { } r && HidPp.Reading(s.Code, r) is { } b && (b.Percent ?? (object?)b.Word) is not null)
                lock (Last) Last[s] = (new("lg" + s.Path.GetHashCode() + s.Device, s.Name, s.Kind, b.Percent, b.Percent is null ? b.Word : null, b.Charging), now);
        }
    }
    public static WirelessBattery[] Known(out string paths)
    {
        var here = Paths(); paths = string.Join('|', here); var now = Environment.TickCount64;
        // Dormindo ele não responde. O número fica por até 30 min, apagado e com a idade à vista; depois some
        lock (Last) return [.. _seats.Where(s => here.Contains(s.Path) && Last.TryGetValue(s, out var l) && now - l.At < 30 * 60_000).Select(s => Last[s].Value with { AgeMin = (int)((now - Last[s].At) / 60_000) })];
    }

    private static IEnumerable<Seat> Find(string path)
    {
        using var talk = Talk.Open(path);
        if (talk is null) yield break;
        // 0xFF é o próprio aparelho, no cabo ou no Bluetooth; de 1 a 6, os que estão no receptor
        foreach (var d in new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 })
        {
            foreach (var code in new[] { HidPp.Unified, HidPp.Level })
            {
                if (talk.Feature(d, code) is not { } f) break; // ninguém aqui
                if (f == 0) continue;
                var (name, kind) = ("Aparelho Logitech", "outro");
                if (talk.Feature(d, HidPp.NameType) is { } n and > 0)
                {
                    if (talk.Ask(d, n, 2) is { Length: > 0 } t) kind = HidPp.Kind(t[0]);
                    if (talk.Ask(d, n, 0) is { Length: > 0 } c && c[0] is > 0 and < 64)
                    {
                        var all = new List<byte>();
                        while (all.Count < c[0] && talk.Ask(d, n, 1, (byte)all.Count) is { Length: > 0 } part) all.AddRange(part);
                        if (all.Count >= c[0]) name = System.Text.Encoding.ASCII.GetString([.. all], 0, c[0]).Trim('\0', ' ');
                    }
                }
                yield return new(path, d, f, code, name, kind);
                break;
            }
            if (d == 0xFF && talk.Alone) yield break;
        }
    }

    private sealed class Talk(FileStream io, int size) : IDisposable
    {
        /// <summary>O aparelho respondeu por si: não é um receptor, não há outros atrás dele.</summary>
        public bool Alone { get; private set; }
        public static Talk? Open(string path)
        {
            var h = Wireless.Open(path);
            if (h.IsInvalid) { h.Dispose(); return null; }
            if (Wireless.Caps(h) is not { Page: >= 0xFF00, In: 20, Out: 20 }) { h.Dispose(); return null; }
            try { return new(new FileStream(h, FileAccess.ReadWrite, 0, true), 20); }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { h.Dispose(); return null; }
        }
        /// <returns>O lugar do recurso no aparelho; zero quando ele não tem; nulo quando ninguém respondeu.</returns>
        public byte? Feature(byte device, int code) => Ask(device, 0, 0, (byte)(code >> 8), (byte)code) is { } r ? r.Length > 0 ? r[0] : (byte)0 : null;
        public byte[]? Ask(byte device, byte feature, byte function, params byte[] args)
        {
            var q = HidPp.Ask(device, feature, function, args);
            // Acordando, o rádio leva quase 1 s para a primeira resposta; depois, uns 8 ms
            using var stop = new CancellationTokenSource(1500);
            try
            {
                io.WriteAsync(q, stop.Token).AsTask().GetAwaiter().GetResult();
                var b = new byte[size];
                while (true)
                {
                    var n = io.ReadAsync(b, stop.Token).AsTask().GetAwaiter().GetResult();
                    if (HidPp.Answer(b.AsSpan(0, n), q) is not { } r) continue;
                    if (device == 0xFF) Alone = true;
                    return r;
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException) { return null; }
        }
        public void Dispose() { try { io.Dispose(); } catch (IOException) { } }
    }
}
