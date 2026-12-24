using System.Runtime.InteropServices;
using Lastro.Core;
using Microsoft.Win32;

namespace Lastro.Sources;

public static class Clock
{
    public static ClockStamp Now()
    {
        QueryInterruptTimePrecise(out var i);
        QueryUnbiasedInterruptTimePrecise(out var u);
        return new((long)(i / 10_000), (long)(u / 10_000), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    /// <summary>Número da partida, que o próprio Windows conta.</summary>
    public static long BootNumber() => Convert.ToInt64(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "BootId", null)
        ?? throw new InvalidOperationException("O Windows não informou o número da partida"));

    [DllImport("kernelbase")] private static extern void QueryInterruptTimePrecise(out ulong t);
    [DllImport("kernelbase")] private static extern void QueryUnbiasedInterruptTimePrecise(out ulong t);
}

public readonly record struct SystemReading(long Idle100ns, long Total100ns, long RamMib, long CommitMib);

public static class SystemLoad
{
    public static SystemReading? Read()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null; // o tempo de kernel já inclui o ocioso
        var p = new PerfInfo { Size = Marshal.SizeOf<PerfInfo>() };
        if (!GetPerformanceInfo(ref p, p.Size)) return null;
        var page = (long)p.PageSize;
        return new(idle, kernel + user, (long)(p.PhysicalTotal - p.PhysicalAvailable) * page >> 20, (long)p.CommitTotal * page >> 20);
    }

    /// <summary>Há alguém em uma sessão ativa? Falso na tela de entrada.</summary>
    public static bool AnyActiveSession()
    {
        if (!WTSEnumerateSessionsW(0, 0, 1, out var p, out var n)) return true;
        try
        {
            for (var i = 0; i < n; i++)
            {
                // { int id; nint nome; int estado }, 24 bytes
                var id = Marshal.ReadInt32(p, i * 24);
                if (id == 0 || Marshal.ReadInt32(p, i * 24 + 16) != 0) continue;
                if (!WTSQuerySessionInformationW(0, id, 5, out var name, out var bytes)) continue;
                WTSFreeMemory(name);
                if (bytes > 2) return true;
            }
            return false;
        }
        finally { WTSFreeMemory(p); }
    }

    /// <summary>A sessão interativa é da pessoa dona do Lastro? Sem o ícone da bandeja, é assim que o serviço separa os programas dela dos de outra conta.</summary>
    public static bool IsSessionOf(int session, System.Security.Principal.SecurityIdentifier owner)
    {
        string? Ask(int cls)
        {
            if (!WTSQuerySessionInformationW(0, session, cls, out var p, out var bytes)) return null;
            try { return bytes > 2 ? Marshal.PtrToStringUni(p) : null; } finally { WTSFreeMemory(p); }
        }
        if (Ask(5) is not { } user) return false;
        try { return new System.Security.Principal.NTAccount(Ask(7) ?? Environment.MachineName, user).Translate(typeof(System.Security.Principal.SecurityIdentifier)) is System.Security.Principal.SecurityIdentifier s && s == owner; }
        catch (System.Security.Principal.IdentityNotMappedException) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerfInfo
    {
        public int Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public int Handles, Processes, Threads;
    }
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("psapi")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetPerformanceInfo(ref PerfInfo p, int size);
    [DllImport("wtsapi32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool WTSEnumerateSessionsW(nint server, int reserved, int version, out nint info, out int count);
    [DllImport("wtsapi32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool WTSQuerySessionInformationW(nint server, int session, int cls, out nint buf, out int bytes);
    [DllImport("wtsapi32")] private static extern void WTSFreeMemory(nint p);
}

public readonly record struct NetReading(long RxB, long TxB, long LinkMbps);

/// <summary>Soma das placas físicas. Filtro, túnel e placa virtual ficam fora, para não contar duas vezes.</summary>
public sealed unsafe class PhysicalNetwork
{
    private const int RowSize = 1352; // MIB_IF_ROW2
    private readonly byte[] _row = new byte[RowSize];
    private ulong[] _luids = [];
    private long _listedAt = -1;

    public NetReading? Read(long nowMs)
    {
        if (_listedAt < 0 || nowMs - _listedAt > 60_000) { _luids = List(); _listedAt = nowMs; }
        long rx = 0, tx = 0, link = 0;
        fixed (byte* p = _row)
            foreach (var l in _luids)
            {
                new Span<byte>(p, RowSize).Clear();
                *(ulong*)p = l;
                if (GetIfEntry2(p) != 0) { _listedAt = -1; return null; } // placa saiu: lista de novo na próxima volta
                rx += *(long*)(p + 1208);
                tx += *(long*)(p + 1280);
                if (*(int*)(p + 1156) == 1) link = Math.Max(link, *(long*)(p + 1200) / 1_000_000);
            }
        return _luids.Length > 0 ? new(rx, tx, link) : null;
    }

    private static ulong[] List()
    {
        if (GetIfTable2(out var t) != 0) return [];
        try
        {
            var l = new List<ulong>();
            for (var i = 0; i < *(int*)t; i++)
            {
                var r = t + 8 + (nint)i * RowSize;
                if ((r[1152] & 7) == 5) l.Add(*(ulong*)r); // de hardware, com conector, sem filtro
            }
            return [.. l];
        }
        finally { FreeMibTable(t); }
    }
    [DllImport("iphlpapi")] private static extern int GetIfTable2(out byte* table);
    [DllImport("iphlpapi")] private static extern int GetIfEntry2(byte* row);
    [DllImport("iphlpapi")] private static extern void FreeMibTable(byte* t);
}

public readonly record struct ProcessReading(int Pid, long CreateTime, int Session, string Image, long Cpu100ns, long ReadB, long WriteB, long PrivateB) : Lastro.Core.INetProcessIdentity;

/// <summary>Todos os processos em uma chamada. O nome da imagem é a única identidade que o serviço enxerga.</summary>
public sealed unsafe class ProcessList
{
    private byte[] _buf = new byte[1 << 20];
    private readonly Dictionary<(int, long), string> _names = [];

    public List<ProcessReading> Read()
    {
        int rc;
        while (true)
        {
            int need;
            fixed (byte* p = _buf) rc = NtQuerySystemInformation(5, p, _buf.Length, out need);
            if (rc != unchecked((int)0xC0000004)) break;
            _buf = new byte[need + 65536];
        }
        if (rc != 0) throw new InvalidOperationException($"Lista de processos recusada, código {rc:X8}");
        var list = new List<ProcessReading>(400);
        var seen = new HashSet<(int, long)>();
        fixed (byte* b = _buf)
            for (var p = b; ; p += *(uint*)p)
            {
                var pid = (int)*(long*)(p + 80);
                if (pid != 0)
                {
                    var key = (pid, *(long*)(p + 32));
                    seen.Add(key);
                    if (!_names.TryGetValue(key, out var name))
                        _names[key] = name = *(char**)(p + 64) == null ? "System" : new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2);
                    list.Add(new(pid, key.Item2, *(int*)(p + 100), name, *(long*)(p + 40) + *(long*)(p + 48), *(long*)(p + 232), *(long*)(p + 240), *(long*)(p + 8)));
                }
                if (*(uint*)p == 0) break;
            }
        foreach (var k in _names.Keys.Where(k => !seen.Contains(k)).ToArray()) _names.Remove(k);
        return list;
    }

    /// <summary>O formato não é documentado. Se não bater com a API documentada, a fonte não é usada.</summary>
    public bool MatchesDocumentedApi()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var before = me.TotalProcessorTime.Ticks;
        var mine = Read().FirstOrDefault(p => p.Pid == Environment.ProcessId);
        me.Refresh();
        return mine.Pid != 0 && mine.CreateTime == me.StartTime.ToFileTimeUtc() && mine.Cpu100ns >= before - 320_000 && mine.Cpu100ns <= me.TotalProcessorTime.Ticks + 320_000;
    }
    [DllImport("ntdll")] private static extern int NtQuerySystemInformation(int cls, byte* buf, int len, out int need);
}

/// <summary>Ocupação de cada processador lógico entre duas leituras. Até 64, o grupo do próprio serviço.</summary>
public sealed unsafe class CoreLoad
{
    private readonly long[] _last = new long[Environment.ProcessorCount * 6];
    private bool _has;
    public float[]? Read()
    {
        var now = new long[_last.Length]; // ocioso, kernel (com ocioso), usuário, dpc, interrupção, contagem
        fixed (long* p = now) if (NtQuerySystemInformation(8, p, now.Length * 8, out _) != 0) return null;
        float[]? r = null;
        if (_has)
        {
            r = new float[now.Length / 6];
            for (var i = 0; i < r.Length; i++)
            {
                double idle = now[i * 6] - _last[i * 6], all = now[i * 6 + 1] - _last[i * 6 + 1] + now[i * 6 + 2] - _last[i * 6 + 2];
                r[i] = all > 0 ? (float)Math.Clamp(100 * (1 - idle / all), 0, 100) : 0;
            }
        }
        now.CopyTo(_last, 0);
        _has = true;
        return r;
    }
    [DllImport("ntdll")] private static extern int NtQuerySystemInformation(int cls, long* buf, int len, out int need);
}

/// <summary>Clock médio real da CPU: o nominal vezes o desempenho que o Windows mede.</summary>
public sealed class CpuClock : IDisposable
{
    private readonly nint _query, _counter;
    private readonly double _baseGhz;
    public CpuClock()
    {
        _baseGhz = Convert.ToInt64(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0)) / 1000.0;
        if (_baseGhz <= 0 || PdhOpenQueryW(null, 0, out _query) != 0 || PdhAddEnglishCounterW(_query, @"\Processor Information(_Total)\% Processor Performance", 0, out _counter) != 0) throw new InvalidOperationException("O Windows não informou o clock da CPU");
        _ = PdhCollectQueryData(_query);
    }
    public double? Read() => PdhCollectQueryData(_query) == 0 && PdhGetFormattedCounterValue(_counter, 0x200 | 0x8000, 0, out var v) == 0 && v.Status is 0 or 1 && v.Value > 0 ? v.Value / 100 * _baseGhz : null;
    public void Dispose() => _ = PdhCloseQuery(_query);
    [StructLayout(LayoutKind.Explicit)] private struct Formatted { [FieldOffset(0)] public int Status; [FieldOffset(8)] public double Value; }
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string? src, nint user, out nint q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
    [DllImport("pdh")] private static extern int PdhCollectQueryData(nint q);
    [DllImport("pdh")] private static extern int PdhGetFormattedCounterValue(nint c, int format, nint type, out Formatted v);
    [DllImport("pdh")] private static extern int PdhCloseQuery(nint q);
}

/// <summary>Bytes que este processo já gravou, pela contagem do Windows.</summary>
public static class SelfIo
{
    public static long WrittenB() => GetProcessIoCounters(-1, out var c) ? c.WriteB : 0;
    [StructLayout(LayoutKind.Sequential)] private struct Io { public long ReadN, WriteN, OtherN, ReadB, WriteB, OtherB; }
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetProcessIoCounters(nint h, out Io c);
}

/// <summary>Tempo de GPU por processo e motor, em 100 ns acumulados. A primeira carga leva segundos: só em thread própria.</summary>
public sealed unsafe class GpuEngines : IDisposable
{
    private nint _query;
    private readonly nint _counter;
    private byte[] _buf = new byte[256 * 1024];
    private readonly string _luid;

    public GpuEngines()
    {
        _luid = Luid() ?? throw new InvalidOperationException("O Windows não informou a placa NVIDIA");
        Check(PdhOpenQueryW(null, 0, out _query));
        Check(PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Running Time", 0, out _counter));
    }

    public Dictionary<(int Pid, string Engine), long> Read()
    {
        Check(PdhCollectQueryData(_query));
        int n, rc;
        while (true)
        {
            var size = _buf.Length;
            fixed (byte* p = _buf) rc = PdhGetRawCounterArrayW(_counter, ref size, out n, p);
            if (rc != unchecked((int)0x800007D2)) break;
            _buf = new byte[size + 65536];
        }
        Check(rc);
        var r = new Dictionary<(int, string), long>();
        fixed (byte* b = _buf)
            for (var i = 0; i < n; i++)
            {
                var e = b + i * 48; // nome, depois PDH_RAW_COUNTER: estado, hora, primeiro valor, segundo valor, contagem
                var name = new string(*(char**)e);
                var at = name.IndexOf(_luid, StringComparison.OrdinalIgnoreCase);
                if (at < 0 || !name.StartsWith("pid_", StringComparison.Ordinal) || !int.TryParse(name.AsSpan(4, name.IndexOf('_', 4) - 4), out var pid)) continue;
                r[(pid, name[(at + _luid.Length)..])] = *(long*)(e + 24);
            }
        return r;
    }

    private static string? Luid()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
        (long Seen, long Luid)? best = null;
        foreach (var s in k?.GetSubKeyNames() ?? [])
        {
            using var a = k!.OpenSubKey(s);
            if (Convert.ToInt64(a?.GetValue("VendorId") ?? 0) != 0x10DE || a!.GetValue("AdapterLuid") is not long luid) continue;
            var seen = Convert.ToInt64(a.GetValue("LastSeen") ?? 0L);
            if (best is null || seen > best.Value.Seen) best = (seen, luid);
        }
        return best is { } b ? $"luid_0x{b.Luid >> 32:X8}_0x{(uint)b.Luid:X8}" : null;
    }
    private static void Check(int rc) { if (rc != 0) throw new InvalidOperationException($"Contador de GPU recusado, código {rc:X8}"); }
    public void Dispose() { if (_query != 0) _ = PdhCloseQuery(_query); _query = 0; }
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string? src, nint user, out nint q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
    [DllImport("pdh")] private static extern int PdhCollectQueryData(nint q);
    [DllImport("pdh")] private static extern int PdhGetRawCounterArrayW(nint c, ref int size, out int count, byte* items);
    [DllImport("pdh")] private static extern int PdhCloseQuery(nint q);
}

public static class Inventory
{
    /// <summary>Fatos que definem a época. Ver DATABASE_DESIGN.md, "Época".</summary>
    public static SortedDictionary<string, string> Read(NvidiaGpu? gpu, PhysicalDisk[] disks)
    {
        static string R(string key, string v) => (Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, v, null)?.ToString() ?? "").Trim();
        var f = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["cpu/nome"] = R(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"),
            ["placa/nome"] = R(@"HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardProduct"),
            ["placa/bios"] = R(@"HARDWARE\DESCRIPTION\System\BIOS", "BIOSVersion"),
            ["windows/build"] = R(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild"),
            ["cpu/nucleos"] = Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["windows/versao"] = R(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion"),
            ["ram/gb"] = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1 << 30)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["disco/lista"] = string.Join(", ", disks.Select(d => d.Model).Order(StringComparer.Ordinal)),
        };
        // Sem a placa respondendo, os fatos dela ficam de fora: ausência não é mudança
        if (gpu is null) return f;
        f["gpu/nome"] = gpu.Name;
        f["gpu/driver"] = gpu.Driver;
        if (gpu.VramMib is { } v) f["gpu/vram"] = FormattableString.Invariant($"{v / 1024.0:0} GB");
        if (gpu.LimitMw is { } mw) f["gpu/limite"] = FormattableString.Invariant($"{mw / 1000.0:0.#} W");
        return f;
    }
}
