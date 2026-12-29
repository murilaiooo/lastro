using System.Runtime.InteropServices;

namespace Lastro.Thermal;

/// <summary>Procura poucos programas pelo nome, sem reler o que já conhece. Olha a lista de números e só abre os novos.</summary>
internal sealed unsafe partial class Programs
{
    private static readonly string[] AntiCheat = ["vgc", "vgtray", "faceit", "faceitclient", "faceitservice", "easyanticheat", "easyanticheat_eos", "beservice", "beservice_x64", "esportal"];
    private const string Another = "outro programa de ventoinhas";
    private static readonly Dictionary<string, string> Rivals = new(StringComparer.OrdinalIgnoreCase) { ["FanControl"] = Another, ["ArgusMonitor"] = Another, ["speedfan"] = Another,
        // Dos próprios fabricantes de placa: mandam nos mesmos conectores
        ["AsusFanControlService"] = Another, ["DipAwayMode"] = Another, ["SIV"] = Another };
    private Dictionary<uint, (string? Rival, string? Guard)> _known = [];
    private uint[] _ids = new uint[1024];

    public (string? Rival, string? AntiCheat) Look()
    {
        uint bytes;
        while (true)
        {
            fixed (uint* p = _ids) if (!K32EnumProcesses(p, (uint)_ids.Length * 4, out bytes)) return (null, null);
            if (bytes < _ids.Length * 4) break;
            _ids = new uint[_ids.Length * 2];
        }
        var next = new Dictionary<uint, (string?, string?)>((int)bytes / 4);
        string? rival = null, guard = null;
        Span<char> path = stackalloc char[1024];
        foreach (var id in _ids.AsSpan(0, (int)bytes / 4))
        {
            // Um número reaproveitado entre duas olhadas manteria o nome antigo: os que interessam são sempre conferidos
            if (!_known.TryGetValue(id, out var k) || k.Rival is not null || k.Guard is not null) k = Name(id, path);
            next[id] = k;
            rival ??= k.Rival; guard ??= k.Guard;
        }
        _known = next;
        if (++_turn % 12 == 0) _known.Clear(); // de minuto em minuto olha todos de novo
        return (rival, guard);
    }
    private int _turn;

    private static (string?, string?) Name(uint id, Span<char> path)
    {
        var h = OpenProcess(0x1000, false, id);
        if (h == 0) return default;
        try
        {
            var n = (uint)path.Length;
            fixed (char* p = path) if (!QueryFullProcessImageNameW(h, 0, p, ref n)) return default;
            var name = Path.GetFileNameWithoutExtension(path[..(int)n]).ToString();
            return (Rivals.GetValueOrDefault(name), AntiCheat.Contains(name, StringComparer.OrdinalIgnoreCase) ? name : null);
        }
        finally { CloseHandle(h); }
    }

    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool K32EnumProcesses(uint* ids, uint size, out uint used);
    [LibraryImport("kernel32")] private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryFullProcessImageNameW(nint h, uint flags, char* name, ref uint size);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);
}
