using System.Runtime.InteropServices;
using Lastro.Core.Machine;
using Lastro.Core.Thermal;
using Microsoft.Win32;

namespace Lastro.Sources;

/// <summary>O que só existe em notebook: bateria, placa de vídeo que dorme e zonas de temperatura do fabricante. Só leitura, sem administrador.</summary>
public static unsafe class Laptop
{
    private static readonly Guid BatteryDevice = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
    /// <summary>O fabricante declara o PC como portátil. Um computador de mesa com nobreak continua de mesa.</summary>
    public static bool Portable { get; } = PowerDeterminePlatformRoleEx(2) is 2 or 8;

    public static BatteryState? Battery()
    {
        var l = new List<BatteryCell>();
        var info = stackalloc byte[36]; var status = stackalloc byte[16]; var ask = stackalloc uint[3]; var now = stackalloc uint[5];
        foreach (var path in Devices.Interfaces(BatteryDevice))
        {
            using var h = Native.Open(path, 0x80000000);
            if (h.IsInvalid) continue;
            uint wait = 0, tag = 0;
            if (!Native.DeviceIoControl(h, 0x294040, &wait, 4, &tag, 4, out _, 0) || tag == 0) continue; // encaixe vazio
            new Span<uint>(ask, 3).Clear(); new Span<uint>(now, 5).Clear(); ask[0] = now[0] = tag;
            if (!Native.DeviceIoControl(h, 0x294044, ask, 12, info, 36, out var n, 0) || n < 36 || !Native.DeviceIoControl(h, 0x29404C, now, 20, status, 16, out n, 0) || n < 16) continue;
            if (Core.Machine.Battery.Read(new(info, 36), new(status, 16)) is { } b) l.Add(b);
        }
        return l.Count == 0 ? null : Core.Machine.Battery.Sum(l, GetSystemPowerStatus(out var p) && p.LifeTime > 0 ? p.LifeTime / 60 : null);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Ac, Flag, Percent, Saver; public int LifeTime, FullLifeTime; }
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemPowerStatus(out PowerStatus p);
    [DllImport("powrprof")] private static extern int PowerDeterminePlatformRoleEx(uint version);
}

/// <summary>Lista de peças presentes e o estado de energia delas, sem acordar nenhuma.</summary>
internal static class Devices
{
    [StructLayout(LayoutKind.Sequential)] private struct Key { public Guid Set; public uint Id; }
    private const string Display = "{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static string[] Interfaces(Guid g) =>
        CM_Get_Device_Interface_List_SizeW(out var n, ref g, null, 0) == 0 && new char[n] is var b && CM_Get_Device_Interface_ListW(ref g, null, b, n, 0) == 0 ? Split(b) : [];
    /// <summary>Placas de vídeo presentes, pela identificação do Windows.</summary>
    public static string[] Displays() =>
        CM_Get_Device_ID_List_SizeW(out var n, Display, 0x300) == 0 && new char[n] is var b && CM_Get_Device_ID_ListW(Display, b, n, 0x300) == 0 ? [.. Split(b).Where(x => x.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))] : [];
    public static bool IsNvidia(string id) => id.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase);
    /// <returns>Nulo quando o Windows não diz.</returns>
    public static bool? Asleep(string id)
    {
        if (CM_Locate_DevNodeW(out var node, id, 0) != 0) return null;
        var k = new Key { Set = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 32 };
        var b = new byte[128]; var n = b.Length;
        // CM_POWER_DATA: tamanho e, logo depois, o último estado. 1 é ligada, 4 é dormindo
        return CM_Get_DevNode_PropertyW(node, ref k, out _, b, ref n, 0) == 0 && n >= 8 && BitConverter.ToInt32(b, 4) is > 0 and var d ? d == 4 : null;
    }
    private static string[] Split(char[] b) => new string(b).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List_SizeW(out int len, ref Guid g, string? id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid g, string? id, [Out] char[] buf, int len, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buf, int len, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint node, string id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(uint node, ref Key key, out uint type, [Out] byte[] buf, ref int len, int flags);
}

/// <summary>Notebook com duas placas de vídeo: a NVIDIA descansa quando está parada. As duas fontes que falam com ela dividem esta decisão.</summary>
internal static class Hybrid
{
    private static readonly GpuNap Nap = new();
    private static readonly string? Card = Laptop.Portable && Devices.Displays() is { Length: > 1 } all ? all.FirstOrDefault(Devices.IsNvidia) : null;
    public static bool Skip() => Card is not null && Nap.Skip(Environment.TickCount64, Devices.Asleep(Card));
    public static void Saw(long? util) { if (Card is not null) Nap.Saw(Environment.TickCount64, util); }
}

/// <summary>Uma placa de vídeo que sabe dizer como está.</summary>
public abstract class GpuMeter : IDisposable
{
    public const string None = "Este PC não tem placa de vídeo que o Lastro saiba ler";
    public string Name { get; protected init; } = "";
    public string Driver { get; protected init; } = "";
    public long MaxLimitMw { get; protected init; } = 600_000;
    public long? LimitMw { get; protected init; }
    public long? VramMib { get; protected init; }
    /// <summary>De quanto em quanto tempo vale perguntar.</summary>
    public int CadenceMs { get; protected init; } = 2000;
    public abstract GpuReading Read();
    public abstract void Dispose();

    internal static bool Nvml => File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll")) && Devices.Displays().Any(Devices.IsNvidia);
    /// <summary>NVIDIA pela biblioteca dela. Intel, AMD e o resto pelo que o próprio Windows mede.</summary>
    public static GpuMeter Open() => Nvml ? new NvidiaGpu() : new WindowsGpu();
}

internal sealed record GpuAdapter(long Luid, string Name, long Vendor, long VramB, long Seen)
{
    public string Instance => $"luid_0x{Luid >> 32:X8}_0x{(uint)Luid:X8}";
    /// <summary>A placa que mais importa: a NVIDIA e, sem ela, a que tem mais memória própria. A lista guarda placas que já saíram do PC, por isso a data conta.</summary>
    public static GpuAdapter? Pick()
    {
        var l = new List<GpuAdapter>();
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
        foreach (var s in k?.GetSubKeyNames() ?? [])
        {
            using var a = k!.OpenSubKey(s);
            long N(string n) => a?.GetValue(n) switch { long v => v, int v => (uint)v, _ => 0 };
            // 0x1414 é o desenhista por software do Windows
            if (a?.GetValue("AdapterLuid") is not long luid || N("VendorId") is 0 or 0x1414) continue;
            l.Add(new(luid, (a.GetValue("Description") as string ?? "Placa de vídeo").Trim(), N("VendorId"), N("DedicatedVideoMemory"), N("LastSeen")));
        }
        if (l.Where(x => x.Vendor == 0x10DE).MaxBy(x => x.Seen) is { } nv && Devices.Displays().Any(Devices.IsNvidia)) return nv;
        const long day = 864_000_000_000;
        var newest = l.Count == 0 ? 0 : l.Max(x => x.Seen);
        return l.Where(x => x.Vendor != 0x10DE && x.Seen > newest - day).OrderByDescending(x => x.VramB).ThenByDescending(x => x.Seen).FirstOrDefault();
    }
}

/// <summary>Placa Intel, AMD ou outra, sem biblioteca do fabricante: uso pelos contadores do Windows e temperatura pelo que o driver entrega a ele. Potência e energia não são informadas.</summary>
public sealed unsafe class WindowsGpu : GpuMeter
{
    private readonly GpuEngines _engines; private readonly EngineLoad _load = new(); private readonly uint _adapter;
    public WindowsGpu()
    {
        var a = GpuAdapter.Pick() ?? throw new InvalidOperationException(None);
        (Name, Driver, VramMib, CadenceMs) = (a.Name, Version(a.Name), a.VramB > 0 ? a.VramB >> 20 : null, 5000);
        _engines = new(a);
        var o = new OpenLuid { Luid = a.Luid };
        if (D3DKMTOpenAdapterFromLuid(ref o) == 0) _adapter = o.Handle;
    }
    public override GpuReading Read()
    {
        if (Nvml) throw new InvalidOperationException("A placa NVIDIA voltou a responder"); // o driver estava sendo trocado: abre de novo pela biblioteca dela
        return new(null, null, Celsius(), _load.Step(_engines.Read(), Environment.TickCount64), null, null, null, null, null);
    }
    private long? Celsius()
    {
        if (_adapter == 0) return null;
        var p = new Perf(); var q = new Query { Handle = _adapter, Type = 62, Data = &p, Size = (uint)sizeof(Perf) };
        // Décimos de grau. Zero quer dizer que o driver não informa
        return D3DKMTQueryAdapterInfo(ref q) == 0 && p.Temperature is > 50 and < 1250 ? (long)Math.Round(p.Temperature / 10.0) : null;
    }
    private static string Version(string name)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var n in k?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)) ?? [])
            try { using var c = k!.OpenSubKey(n); if (c?.GetValue("DriverDesc") as string == name) return c.GetValue("DriverVersion") as string ?? ""; }
            catch (System.Security.SecurityException) { }
        return "";
    }
    public override void Dispose() { _engines.Dispose(); if (_adapter != 0) { var a = _adapter; _ = D3DKMTCloseAdapter(ref a); } }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct OpenLuid { public long Luid; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct Query { public uint Handle; public int Type; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] private struct Perf { public uint Index; public ulong Mem, MaxMem, MaxMemOc, MemBand, PcieBand; public uint FanRpm, Power, Temperature; public byte Override; }
    [DllImport("gdi32")] private static extern int D3DKMTOpenAdapterFromLuid(ref OpenLuid o);
    [DllImport("gdi32")] private static extern int D3DKMTQueryAdapterInfo(ref Query q);
    [DllImport("gdi32")] private static extern int D3DKMTCloseAdapter(ref uint handle);
}

/// <summary>
/// Zonas de temperatura que o fabricante do notebook declara ao Windows. São pontos dentro do aparelho, e não dizem de qual peça:
/// o Lastro as mostra com esse nome e nunca as chama de temperatura do processador.
/// </summary>
public sealed unsafe class ZoneThermal : IThermalProvider
{
    private const int CadenceMs = 5000;
    private nint _query; private readonly nint _counter; private byte[] _buf = new byte[8192];
    private readonly string[] _zones; private readonly SensorDescriptor[] _sensors;
    private SensorReading[] _last = []; private long _next;
    public string Name => "Notebook";
    public ZoneThermal()
    {
        Check(PdhOpenQueryW(null, 0, out _query));
        try
        {
            if (PdhAddEnglishCounterW(_query, @"\Thermal Zone Information(*)\High Precision Temperature", 0, out _counter) != 0) throw new InvalidOperationException(NoZones);
            _zones = [.. Values().Where(z => Fits(z.Value)).Select(z => z.Key).Order(StringComparer.Ordinal).Take(6)];
            if (_zones.Length == 0) throw new InvalidOperationException(NoZones);
        }
        catch { Dispose(); throw; }
        _sensors = [.. _zones.Select((z, i) => new SensorDescriptor("zona:" + z.ToLowerInvariant(), SensorKind.Temperature, Name, "Interior do notebook", _zones.Length == 1 ? "Ponto do fabricante" : $"Ponto {i + 1} do fabricante", CadenceMs))];
    }
    private const string NoZones = "Este PC não tem temperatura interna informada pelo fabricante";
    private static bool Fits(double c) => c is > 10 and < 115;
    public Core.Thermal.Inventory Discover() => new(0, _sensors, []);
    public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long now)
    {
        if (now < _next) return (_last, []);
        _next = now + CadenceMs - 900;
        var v = Values();
        return (_last = [.. _sensors.Select((s, i) => SensorReading.Of(s, v.TryGetValue(_zones[i], out var c) && Fits(c) ? c : null, now))], []);
    }
    private Dictionary<string, double> Values()
    {
        var r = new Dictionary<string, double>(StringComparer.Ordinal);
        if (PdhCollectQueryData(_query) != 0) return r;
        for (var turn = 0; turn < 3; turn++)
        {
            var size = _buf.Length; int n, rc;
            fixed (byte* p = _buf)
            {
                rc = PdhGetFormattedCounterArrayW(_counter, 0x200, ref size, out n, p);
                // Cada item: nome, situação e o número, em 24 bytes
                if (rc == 0) for (var i = 0; i < n; i++) if (*(uint*)(p + i * 24 + 8) is 0 or 1) r[new string(*(char**)(p + i * 24))] = *(double*)(p + i * 24 + 16) / 10 - 273.15;
            }
            if (rc != unchecked((int)0x800007D2)) break;
            _buf = new byte[size + 1024];
        }
        return r;
    }
    private static void Check(int rc) { if (rc != 0) throw new InvalidOperationException($"Contador de temperatura recusado, código {rc:X8}"); }
    public void Dispose() { if (_query != 0) _ = PdhCloseQuery(_query); _query = 0; }
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string? src, nint user, out nint q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
    [DllImport("pdh")] private static extern int PdhCollectQueryData(nint q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] private static extern int PdhGetFormattedCounterArrayW(nint c, uint format, ref int size, out int n, byte* items);
    [DllImport("pdh")] private static extern int PdhCloseQuery(nint q);
}
