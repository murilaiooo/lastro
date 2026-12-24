using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Probes;

/// <summary>Só leituras. Nada aqui muda o estado do PC.</summary>
internal static partial class Native
{
    public const uint GenericRead = 0x80000000;

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sa, uint mode, uint flags, nint template);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern unsafe bool DeviceIoControl(SafeFileHandle h, uint code, void* input, int inLen, void* output, int outLen, out int returned, nint ov);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetDevicePowerState(SafeFileHandle h, [MarshalAs(UnmanagedType.Bool)] out bool on);

    [DllImport("kernelbase")]
    public static extern void QueryInterruptTimePrecise(out ulong t100ns);

    public static long InterruptMs() { QueryInterruptTimePrecise(out var t); return (long)(t / 10_000); }

    public static SafeFileHandle Open(string path, uint access) => CreateFileW(path, access, 3, 0, 3, 0, 0);
}

/// <summary>Energia da CPU pela interface EMI do Windows (RAPL exposto pelo driver de energia do processador).</summary>
internal sealed unsafe class EmiPackage : IDisposable
{
    private static readonly Guid EnergyMeter = new("45BD8344-7ED6-49cf-A440-C276C933B053");
    private const uint GetVersion = 0x224000, GetMetadataSize = 0x224004, GetMetadata = 0x224008, GetMeasurement = 0x22400C;

    private readonly SafeFileHandle _h;
    private readonly int _channel, _count;
    private readonly ulong[] _buf;
    public string Description { get; }

    private EmiPackage(SafeFileHandle h, int channel, int count, string desc)
    {
        (_h, _channel, _count, Description) = (h, channel, count, desc);
        _buf = new ulong[count * 2];
    }

    public static EmiPackage Open()
    {
        foreach (var path in Interfaces())
        {
            var h = Native.Open(path, Native.GenericRead);
            if (h.IsInvalid) { h.Dispose(); continue; }
            ushort version = 0;
            uint size = 0;
            if (!Native.DeviceIoControl(h, GetVersion, null, 0, &version, 2, out _, 0) || version != 2 ||
                !Native.DeviceIoControl(h, GetMetadataSize, null, 0, &size, 4, out _, 0)) { h.Dispose(); continue; }
            var md = new byte[size];
            fixed (byte* p = md)
            {
                if (!Native.DeviceIoControl(h, GetMetadata, null, 0, p, md.Length, out _, 0)) { h.Dispose(); continue; }
                var channels = BitConverter.ToUInt16(md, 66);
                var off = 68;
                for (var c = 0; c < channels; c++)
                {
                    int nameBytes = BitConverter.ToUInt16(md, off + 4);
                    var name = Encoding.Unicode.GetString(md, off + 6, nameBytes).TrimEnd('\0');
                    if (name.Contains("Package", StringComparison.OrdinalIgnoreCase) && name.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase))
                        return new(h, c, channels, $"{name}, canal {c} de {channels}");
                    off += 6 + nameBytes;
                }
            }
            h.Dispose();
        }
        throw new InvalidOperationException("Canal de pacote EMI não encontrado.");
    }

    /// <returns>Energia em pWh e carimbo do próprio medidor, em 100 ns.</returns>
    public (ulong Pwh, ulong T100ns) Read()
    {
        fixed (ulong* p = _buf)
            if (!Native.DeviceIoControl(_h, GetMeasurement, null, 0, p, _count * 16, out _, 0))
                throw new System.ComponentModel.Win32Exception();
        return (_buf[_channel * 2], _buf[_channel * 2 + 1]);
    }

    public void Dispose() => _h.Dispose();

    // Só interfaces presentes: o PC ainda lista as de uma CPU antiga.
    private static List<string> Interfaces()
    {
        var g = EnergyMeter;
        if (CM_Get_Device_Interface_List_SizeW(out var len, ref g, null, 0) != 0) return [];
        var buf = new char[len];
        if (CM_Get_Device_Interface_ListW(ref g, null, buf, len, 0) != 0) return [];
        return [.. new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries)];
    }

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out int len, ref Guid g, string? id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid g, string? id, [Out] char[] buf, int len, int flags);
}

internal sealed class Nvml : IDisposable
{
    private readonly nint _dev;
    public Nvml()
    {
        NativeLibrary.SetDllImportResolver(typeof(Nvml).Assembly, (name, _, _) =>
            name == "nvml" ? NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "nvml.dll")) : 0);
        Check(nvmlInit_v2());
        Check(nvmlDeviceGetHandleByIndex_v2(0, out _dev));
    }

    public ulong EnergyMj() { Check(nvmlDeviceGetTotalEnergyConsumption(_dev, out var e)); return e; }

    /// <summary>O mesmo lote que o gravador vai usar.</summary>
    public (ulong Mj, uint Mw, uint C, uint Util, int Pstate, uint Mhz) Batch()
    {
        Check(nvmlDeviceGetTotalEnergyConsumption(_dev, out var e));
        Check(nvmlDeviceGetPowerUsage(_dev, out var mw));
        Check(nvmlDeviceGetTemperature(_dev, 0, out var c));
        Check(nvmlDeviceGetUtilizationRates(_dev, out var u));
        Check(nvmlDeviceGetPerformanceState(_dev, out var ps));
        Check(nvmlDeviceGetClockInfo(_dev, 0, out var mhz));
        Check(nvmlDeviceGetMemoryInfo(_dev, out _));
        Check(nvmlDeviceGetFanSpeed(_dev, out _));
        Check(nvmlDeviceGetCurrentClocksThrottleReasons(_dev, out _));
        return (e, mw, c, u.Gpu, ps, mhz);
    }

    public void Dispose() => nvmlShutdown();
    private static void Check(int rc) { if (rc != 0) throw new InvalidOperationException($"NVML devolveu {rc}."); }

    private struct Utilization { public uint Gpu, Mem; }
    private struct Memory { public ulong Total, Free, Used; }
    [DllImport("nvml")] private static extern int nvmlInit_v2();
    [DllImport("nvml")] private static extern int nvmlShutdown();
    [DllImport("nvml")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint dev);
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

/// <summary>Contadores por disco físico, com handle sem acesso de leitura nem escrita.</summary>
internal sealed unsafe class DiskCounters(int number) : IDisposable
{
    private readonly SafeFileHandle _h = Native.Open($@"\\.\PhysicalDrive{number}", 0);
    public int Number => number;
    public bool Exists => !_h.IsInvalid;

    [StructLayout(LayoutKind.Sequential)]
    public struct Performance
    {
        public long BytesRead, BytesWritten, ReadTime, WriteTime, IdleTime;
        public uint ReadCount, WriteCount, QueueDepth, SplitCount;
        public long QueryTime;
        public uint StorageDeviceNumber;
        public fixed char Manager[8];
    }

    public Performance Read()
    {
        Performance p;
        if (!Native.DeviceIoControl(_h, 0x00070020, null, 0, &p, sizeof(Performance), out _, 0))
            throw new System.ComponentModel.Win32Exception();
        return p;
    }

    public bool? SpinningOrOn() => Native.GetDevicePowerState(_h, out var on) ? on : null;

    /// <returns>Barramento e giro: StorageDeviceSeekPenaltyProperty diz se é disco mecânico.</returns>
    public bool? Mechanical()
    {
        var q = stackalloc int[3] { 7, 0, 0 };
        var r = stackalloc int[3];
        return Native.DeviceIoControl(_h, 0x002D1400, q, 12, r, 12, out _, 0) ? (byte)r[2] != 0 : null;
    }

    public void Dispose() => _h.Dispose();
}
