using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Lastro.Core.Thermal;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Sources;

/// <summary>Só leituras. Nada aqui muda o estado do PC.</summary>
internal static class Native
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sa, uint mode, uint flags, nint template);
    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern unsafe bool DeviceIoControl(SafeFileHandle h, uint code, void* input, int inLen, void* output, int outLen, out int returned, nint ov);
    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetDevicePowerState(SafeFileHandle h, [MarshalAs(UnmanagedType.Bool)] out bool on);
    public static SafeFileHandle Open(string path, uint access) => CreateFileW(path, access, 3, 0, 3, 0, 0);
}

public sealed record CpuEnergyReading(long Pwh, long T100ns);

/// <summary>Energia do pacote da CPU pela interface EMI. O canal é achado pelo nome, nunca pela posição.</summary>
public sealed unsafe class CpuEnergy : IDisposable
{
    private static readonly Guid EnergyMeter = new("45BD8344-7ED6-49cf-A440-C276C933B053");
    private readonly SafeFileHandle _h;
    private readonly int _channel;
    private readonly ulong[] _buf;
    private CpuEnergy(SafeFileHandle h, int channel, int count) { (_h, _channel) = (h, channel); _buf = new ulong[count * 2]; }

    public static CpuEnergy Open()
    {
        foreach (var path in Interfaces())
        {
            var h = Native.Open(path, 0x80000000);
            if (!h.IsInvalid && Find(h) is { } found) return new(h, found.Channel, found.Count);
            h.Dispose();
        }
        throw new InvalidOperationException("Este PC não tem contador de energia do processador");
    }

    private static (int Channel, int Count)? Find(SafeFileHandle h)
    {
        ushort version = 0;
        uint size = 0;
        if (!Native.DeviceIoControl(h, 0x224000, null, 0, &version, 2, out _, 0) || version != 2 ||
            !Native.DeviceIoControl(h, 0x224004, null, 0, &size, 4, out _, 0) || size < 68) return null;
        var md = new byte[size];
        fixed (byte* p = md) if (!Native.DeviceIoControl(h, 0x224008, null, 0, p, md.Length, out _, 0)) return null;
        int channels = BitConverter.ToUInt16(md, 66), off = 68;
        for (var c = 0; c < channels; c++)
        {
            int bytes = BitConverter.ToUInt16(md, off + 4);
            var name = Encoding.Unicode.GetString(md, off + 6, bytes).TrimEnd('\0');
            if (name.Contains("Package", StringComparison.OrdinalIgnoreCase) && name.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase)) return (c, channels);
            off += 6 + bytes;
        }
        return null;
    }

    public CpuEnergyReading Read()
    {
        fixed (ulong* p = _buf) if (!Native.DeviceIoControl(_h, 0x22400C, null, 0, p, _buf.Length * 8, out _, 0)) throw new Win32Exception();
        return new((long)_buf[_channel * 2], (long)_buf[_channel * 2 + 1]);
    }
    public void Dispose() => _h.Dispose();

    // Só interfaces presentes: o PC ainda lista as de uma CPU antiga
    private static string[] Interfaces()
    {
        var g = EnergyMeter;
        if (CM_Get_Device_Interface_List_SizeW(out var len, ref g, null, 0) != 0) return [];
        var buf = new char[len];
        return CM_Get_Device_Interface_ListW(ref g, null, buf, len, 0) != 0 ? [] : new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List_SizeW(out int len, ref Guid g, string? id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid g, string? id, [Out] char[] buf, int len, int flags);
}

public sealed record GpuReading(long? Mj, long? Mw, long? C, long? Util, long? Pstate, long? Mhz, long? VramMib, long? Fan, long? Throttle, bool Asleep = false)
{
    /// <summary>Dormindo para poupar bateria. Não é falha, e não há número nenhum.</summary>
    public static readonly GpuReading Sleeping = new(null, null, null, null, null, null, null, null, null, true);
}

/// <summary>Placa NVIDIA pela NVML, carregada só da pasta do sistema. Cada campo falha sozinho.</summary>
public sealed class NvidiaGpu : GpuMeter
{
    private readonly nint _dev;
    static NvidiaGpu() => NativeLibrary.SetDllImportResolver(typeof(NvidiaGpu).Assembly, (name, _, _) =>
        name == "nvml" ? NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "nvml.dll")) : 0);

    /// <summary>Garante que a NVML venha só da pasta do sistema, qualquer que seja a fonte que abriu primeiro.</summary>
    internal static void Load() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(NvidiaGpu).TypeHandle);

    public NvidiaGpu()
    {
        Check(nvmlInit_v2());
        Check(nvmlDeviceGetHandleByIndex_v2(0, out _dev));
        var n = new byte[96];
        Name = nvmlDeviceGetName(_dev, n, n.Length) == 0 ? Text(n) : "GPU NVIDIA";
        Driver = nvmlSystemGetDriverVersion(n, n.Length) == 0 ? Text(n) : "";
        MaxLimitMw = nvmlDeviceGetPowerManagementLimitConstraints(_dev, out _, out var max) == 0 ? max : 600_000;
        LimitMw = nvmlDeviceGetPowerManagementLimit(_dev, out var mw) == 0 ? mw : null;
        VramMib = nvmlDeviceGetMemoryInfo(_dev, out var m) == 0 ? (long)(m.Total >> 20) : null;
    }

    public override GpuReading Read()
    {
        if (Hybrid.Skip()) return GpuReading.Sleeping;
        var r = Ask(); Hybrid.Saw(r.Util);
        return r;
    }
    private GpuReading Ask()
    {
        // Placa que não conta energia (3) ou nega o contador (4) continua útil. Outro erro quer dizer que o driver caiu
        var rc = nvmlDeviceGetTotalEnergyConsumption(_dev, out var e);
        if (rc is not (3 or 4)) Check(rc);
        return new(rc == 0 ? (long)e : null,
            nvmlDeviceGetPowerUsage(_dev, out var mw) == 0 ? mw : null,
            nvmlDeviceGetTemperature(_dev, 0, out var c) == 0 ? c : null,
            nvmlDeviceGetUtilizationRates(_dev, out var u) == 0 ? u.Gpu : null,
            nvmlDeviceGetPerformanceState(_dev, out var ps) == 0 ? ps : null,
            nvmlDeviceGetClockInfo(_dev, 0, out var mhz) == 0 ? mhz : null,
            nvmlDeviceGetMemoryInfo(_dev, out var m) == 0 ? (long)(m.Used >> 20) : null,
            nvmlDeviceGetFanSpeed(_dev, out var fan) == 0 ? fan : null,
            nvmlDeviceGetCurrentClocksThrottleReasons(_dev, out var r) == 0 ? (long)r : null);
    }
    public override void Dispose() => _ = nvmlShutdown();

    private static string Text(byte[] b) => Encoding.ASCII.GetString(b, 0, Math.Max(0, Array.IndexOf(b, (byte)0)));
    private static void Check(int rc) { if (rc != 0) throw new InvalidOperationException($"A NVML devolveu o código {rc}"); }
    private struct Utilization { public uint Gpu, Mem; }
    private struct Memory { public ulong Total, Free, Used; }
    [DllImport("nvml")] private static extern int nvmlInit_v2();
    [DllImport("nvml")] private static extern int nvmlShutdown();
    [DllImport("nvml")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint dev);
    [DllImport("nvml")] private static extern int nvmlDeviceGetName(nint dev, byte[] name, int len);
    [DllImport("nvml")] private static extern int nvmlSystemGetDriverVersion(byte[] v, int len);
    [DllImport("nvml")] private static extern int nvmlDeviceGetPowerManagementLimitConstraints(nint dev, out uint min, out uint max);
    [DllImport("nvml")] private static extern int nvmlDeviceGetPowerManagementLimit(nint dev, out uint mw);
    [DllImport("nvml")] private static extern int nvmlDeviceGetTotalEnergyConsumption(nint dev, out ulong mj);
    [DllImport("nvml")] private static extern int nvmlDeviceGetPowerUsage(nint dev, out uint mw);
    [DllImport("nvml")] private static extern int nvmlDeviceGetTemperature(nint dev, int sensor, out uint c);
    [DllImport("nvml")] private static extern int nvmlDeviceGetUtilizationRates(nint dev, out Utilization u);
    [DllImport("nvml")] private static extern int nvmlDeviceGetPerformanceState(nint dev, out int ps);
    [DllImport("nvml")] private static extern int nvmlDeviceGetClockInfo(nint dev, int type, out uint mhz);
    [DllImport("nvml")] private static extern int nvmlDeviceGetMemoryInfo(nint dev, out Memory m);
    [DllImport("nvml")] private static extern int nvmlDeviceGetFanSpeed(nint dev, out uint pct);
    [DllImport("nvml")] private static extern int nvmlDeviceGetCurrentClocksThrottleReasons(nint dev, out ulong reasons);
}

public readonly record struct DiskReading(long ReadB, long WriteB, long Idle100ns, long Query100ns);
public sealed record NvmeHealth(int TempC, int WearPct, long ReadB, long WrittenB, long PowerHours, long UnsafeStops, long MediaErrors);

/// <summary>Um disco físico, com handle sem direito de leitura nem de escrita. Disco mecânico parado não é tocado.</summary>
public sealed unsafe class PhysicalDisk : IDisposable
{
    private readonly SafeFileHandle _h;
    private DiskReading? _last;

    private PhysicalDisk(SafeFileHandle h, int number)
    {
        (_h, Number) = (h, number);
        var q = stackalloc int[3] { 7, 0, 0 };
        var r = stackalloc int[3];
        if (Native.DeviceIoControl(h, 0x002D1400, q, 12, r, 12, out var seekBytes, 0) && seekBytes >= 9)
            Mechanical = (byte)r[2] != 0;
        q[0] = 0;
        var b = new byte[1024];
        fixed (byte* p = b)
            if (Native.DeviceIoControl(h, 0x002D1400, q, 12, p, b.Length, out var descriptorBytes, 0) && descriptorBytes is >= 32 and <= 1024)
            {
                string S(int at)
                {
                    var o = BitConverter.ToInt32(b, at);
                    if (o <= 0 || o >= descriptorBytes) return "";
                    return Encoding.ASCII.GetString(b, o, Math.Max(0, Array.IndexOf(b, (byte)0, o, descriptorBytes - o) - o)).Trim();
                }
                var bus = BitConverter.ToInt32(b, 28);
                Nvme = bus == 17;
                Model = S(16);
                Serial = S(24);
            }
        if (Model.Length == 0) Model = $"Disco {number}";
    }
    public int Number { get; }
    public bool Mechanical { get; }
    public bool Nvme { get; }
    public string Model { get; } = "";
    /// <summary>Só entra no hash de identidade. Nunca é gravado.</summary>
    public string Serial { get; } = "";

    public static PhysicalDisk[] All()
    {
        var l = new List<PhysicalDisk>();
        for (var i = 0; i < 16; i++)
        {
            var h = Native.Open($@"\\.\PhysicalDrive{i}", 0);
            if (h.IsInvalid) h.Dispose(); else l.Add(new(h, i));
        }
        return [.. l];
    }

    public bool Asleep => Mechanical && Native.GetDevicePowerState(_h, out var on) && !on;

    /// <summary>Parado, não há E/S: o último contador continua sendo o valor verdadeiro.</summary>
    public DiskReading? Read()
    {
        if (Asleep) return _last;
        var p = stackalloc long[12];
        return _last = Native.DeviceIoControl(_h, 0x00070020, null, 0, p, 96, out _, 0) ? new(p[0], p[1], p[4], p[7]) : null;
    }

    public NvmeHealth? Health()
    {
        if (!Nvme) return null;
        // STORAGE_PROPERTY_QUERY + STORAGE_PROTOCOL_SPECIFIC_DATA: NVMe, página de log 2, 512 bytes
        var b = new byte[8 + 40 + 512];
        void Put(int at, int v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        Put(0, 50); Put(8, 3); Put(12, 2); Put(16, 2); Put(24, 40); Put(28, 512);
        fixed (byte* p = b) if (!Native.DeviceIoControl(_h, 0x002D1400, p, b.Length, p, b.Length, out _, 0)) return null;
        long L(int at) => (long)Math.Min(long.MaxValue / 1_000_000, BitConverter.ToUInt64(b, 48 + at));
        var k = BitConverter.ToUInt16(b, 49);
        return k is < 200 or > 420 ? null : new(k - 273, b[53], L(32) * 512_000, L(48) * 512_000, L(128), L(144), L(160));
    }

    public void Dispose() => _h.Dispose();
}
