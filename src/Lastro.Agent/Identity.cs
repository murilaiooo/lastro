using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Lastro.Contracts;

namespace Lastro.Agent;

/// <summary>Dá nome aos programas da sessão da pessoa. O caminho só sai daqui como chave, e o serviço guarda apenas o hash.</summary>
internal sealed class Identity
{
    private readonly record struct Proc(int Pid, int Parent, string Image);
    private readonly Dictionary<(int, long), ProcessLabel> _known = [];
    private readonly Dictionary<string, (string Key, string Name, string Kind)> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(int, long)> _sent = [];
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

    private static readonly HashSet<string> OwnNameInWindows = new(StringComparer.OrdinalIgnoreCase)
        { "explorer.exe", "dwm.exe", "taskmgr.exe", "notepad.exe", "mspaint.exe", "cmd.exe", "powershell.exe", "mstsc.exe", "SnippingTool.exe" };

    public void Forget() => _sent.Clear();

    /// <returns>Só os rótulos que o serviço ainda não recebeu.</returns>
    public ProcessLabel[] Scan()
    {
        var list = Snapshot();
        var byPid = list.ToDictionary(p => p.Pid);
        var alive = new HashSet<(int, long)>();
        var mine = Process.GetCurrentProcess().SessionId;
        foreach (var p in list)
        {
            if (!ProcessIdToSessionId(p.Pid, out var s) || s != mine || Created(p.Pid) is not { } at) continue;
            alive.Add((p.Pid, at));
            if (_known.ContainsKey((p.Pid, at))) continue;
            var owner = p;
            for (var hops = 0; hops < 8 && SharedRuntimes.Images.Contains(owner.Image) && byPid.TryGetValue(owner.Parent, out var up) && !up.Image.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
                && ProcessIdToSessionId(up.Pid, out var us) && us == mine; hops++) owner = up;
            var (key, name, kind) = Describe(PathOf(owner.Pid), owner.Image);
            _known[(p.Pid, at)] = new(p.Pid, at, key, p.Image, name, kind);
        }
        foreach (var k in _known.Keys.Where(k => !alive.Contains(k)).ToArray()) { _known.Remove(k); _sent.Remove(k); }
        return [.. _known.Where(k => !_sent.Contains(k.Key)).Select(k => k.Value).Take(200)];
    }

    public void Sent(IEnumerable<ProcessLabel> l) { foreach (var x in l) _sent.Add((x.Pid, x.CreateTime)); }

    private (string, string, string) Describe(string? path, string image)
    {
        if (path is null) return ("imagem:" + image.ToLowerInvariant(), System.IO.Path.GetFileNameWithoutExtension(image), "app");
        if (_byPath.TryGetValue(path, out var d)) return d;
        return _byPath[path] = Make(path, image);
    }

    private static (string, string, string) Make(string path, string image)
    {
        if (After(path, @"\steamapps\common\") is { } steam) return ("jogo:" + steam.ToLowerInvariant(), steam, steam.Equals("wallpaper_engine", StringComparison.OrdinalIgnoreCase) ? "app" : "game");
        if ((After(path, @"\Epic Games\") ?? After(path, @"\XboxGames\")) is { } store && !store.Equals("Launcher", StringComparison.OrdinalIgnoreCase)) return ("jogo:" + store.ToLowerInvariant(), store, "game");
        string product = "", what = "";
        try { var v = FileVersionInfo.GetVersionInfo(path); (product, what) = (Tidy(v.ProductName), Tidy(v.FileDescription)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (path.StartsWith(Windows, StringComparison.OrdinalIgnoreCase))
            return OwnNameInWindows.Contains(image) ? ("windows:" + image.ToLowerInvariant(), what.Length > 0 ? what : image, "system") : ("windows-sessao", "Windows", "system");
        var name = product.Length > 0 && !product.StartsWith("Microsoft® Windows", StringComparison.OrdinalIgnoreCase) ? product : what;
        if (name.Length == 0) name = After(path, @"\WindowsApps\") is { } pkg ? pkg.Split('_')[0] : System.IO.Path.GetFileNameWithoutExtension(image);
        var ai = name.Contains("LM Studio", StringComparison.OrdinalIgnoreCase) || name.Contains("ollama", StringComparison.OrdinalIgnoreCase) || image.StartsWith("llama-", StringComparison.OrdinalIgnoreCase);
        return ("app:" + name.ToLowerInvariant(), name, ai ? "ai" : "app");
    }

    private static string Tidy(string? s) => new string([.. (s ?? "").Where(c => !char.IsControl(c)).Take(80)]).Trim();

    private static string? After(string path, string marker)
    {
        var i = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var rest = path[(i + marker.Length)..];
        var j = rest.IndexOf('\\');
        return j > 0 ? rest[..j] : null;
    }

    private static List<Proc> Snapshot()
    {
        var l = new List<Proc>(400);
        var h = CreateToolhelp32Snapshot(2, 0);
        if (h == -1) return l;
        try
        {
            var e = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (var ok = Process32FirstW(h, ref e); ok; ok = Process32NextW(h, ref e)) if (e.Pid > 4) l.Add(new(e.Pid, e.Parent, e.Image));
        }
        finally { CloseHandle(h); }
        return l;
    }

    public static long? Created(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == 0) return null;
        try { return GetProcessTimes(h, out var c, out _, out _, out _) ? c : null; }
        finally { CloseHandle(h); }
    }

    private static string? PathOf(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == 0) return null;
        try { var b = new StringBuilder(1024); var n = b.Capacity; return QueryFullProcessImageNameW(h, 0, b, ref n) ? b.ToString() : null; }
        finally { CloseHandle(h); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Pid; public nint Heap; public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Image;
    }
    [DllImport("kernel32")] private static extern nint CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Process32FirstW(nint h, ref Entry e);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Process32NextW(nint h, ref Entry e);
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ProcessIdToSessionId(int pid, out int session);
    [DllImport("kernel32")] private static extern nint OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetProcessTimes(nint h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryFullProcessImageNameW(nint h, int flags, StringBuilder b, ref int n);
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint h);
}
