using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Lastro.Core.Thermal;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Thermal;

/// <summary>
/// Temperatura dos discos SATA, a cada 30 s, numa thread própria: disco ocupado pode demorar, e quem comanda ventoinha não espera por ele.
/// Só dois comandos, os dois de leitura: em que estado o disco está e a página de saúde. Disco parado não é acordado.
/// </summary>
internal sealed unsafe partial class AtaDisks : IDisposable
{
    private const int CadenceMs = 30_000;
    private sealed record Disk(SafeFileHandle Handle, SensorDescriptor Sensor);
    private readonly Disk[] _disks;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();
    private volatile SensorReading[] _last;
    public IEnumerable<SensorDescriptor> Sensors => _disks.Select(d => d.Sensor);
    public SensorReading[] Last => _last;

    public AtaDisks(string source, Func<long> clock)
    {
        var l = new List<Disk>();
        for (var i = 0; i < 16; i++)
        {
            var h = CreateFileW($@"\\.\PhysicalDrive{i}", 0xC0000000, 3, 0, 3, 0, 0);
            if (h.IsInvalid) { h.Dispose(); continue; }
            var (bus, model, serial) = Who(h);
            if (bus != 11 || serial.Length == 0) { h.Dispose(); continue; } // 11 é SATA. Sem número de série não há identidade durável
            // O número de série só entra no resumo
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(model + "\0" + serial)))[..16];
            l.Add(new(h, new($"sata:{hash}/temperature/0", SensorKind.Temperature, source, model, "Temperatura", CadenceMs)));
        }
        _disks = [.. l];
        if (_disks.Length == 0) throw new InvalidOperationException("Nenhum disco SATA");
        _last = [.. _disks.Select(d => new SensorReading(d.Sensor.Key, null, Quality.Missing, clock()))];
        _thread = new(() =>
        {
            do
            {
                var next = new SensorReading[_disks.Length];
                for (var i = 0; i < next.Length; i++)
                {
                    var (c, why) = Temperature(_disks[i].Handle);
                    next[i] = c is { } t ? SensorReading.Of(_disks[i].Sensor, t, clock()) : new(_disks[i].Sensor.Key, null, why, clock());
                }
                _last = next;
            } while (!_stop.Wait(CadenceMs));
        }) { Name = "Discos SATA", IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private static (int Bus, string Model, string Serial) Who(SafeFileHandle h)
    {
        var q = stackalloc int[3] { 0, 0, 0 };
        var b = new byte[1024];
        uint n;
        fixed (byte* p = b) if (!DeviceIoControl(h, 0x002D1400, q, 12, p, (uint)b.Length, out n, 0) || n is < 32 or > 1024) return (0, "", "");
        string S(int at)
        {
            var o = BitConverter.ToInt32(b, at);
            if (o <= 0 || o >= n) return "";
            var end = Array.IndexOf(b, (byte)0, o, (int)n - o);
            return end < 0 ? "" : Encoding.ASCII.GetString(b, o, end - o).Trim();
        }
        return (BitConverter.ToInt32(b, 28), S(16), S(24));
    }

    private static (int?, Quality) Temperature(SafeFileHandle h)
    {
        // CHECK POWER MODE não acorda o disco. Contador de setores 0 é disco parado
        if (Command(h, 0xE5, 0, 0, 0, null) is not { } state) return (null, Quality.NotSupported);
        if (state == 0) return (null, Quality.Asleep);
        var page = new byte[Smart.Page];
        if (Command(h, 0xB0, 0xD0, 0x4F, 0xC2, page) is null) return (null, Quality.NotSupported);
        return Smart.Temperature(page) is { } c ? (c, Quality.Good) : (null, Quality.Invalid);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PassThrough
    {
        public ushort Length, Flags; public byte Path, Target, Lun, Reserved; public uint DataLength, TimeoutS, Reserved2; public nuint DataOffset;
        public fixed byte Previous[8]; public byte Features, Count, LbaLow, LbaMid, LbaHigh, Device, Command, Reserved3;
    }

    /// <returns>O contador de setores que o disco devolveu, ou nulo se recusou.</returns>
    private static byte? Command(SafeFileHandle h, byte command, byte features, byte mid, byte high, byte[]? data)
    {
        var head = sizeof(PassThrough);
        var b = new byte[head + (data?.Length ?? 0)];
        fixed (byte* p = b)
        {
            var a = (PassThrough*)p;
            (a->Length, a->Flags, a->DataLength, a->TimeoutS, a->DataOffset) = ((ushort)head, (ushort)(data is null ? 1 : 1 | 2), (uint)(data?.Length ?? 0), 3, (nuint)(data is null ? 0 : head)); // 1 pede o disco pronto, 2 é leitura
            (a->Features, a->Count, a->LbaMid, a->LbaHigh, a->Device, a->Command) = (features, (byte)(data is null ? 0 : 1), mid, high, 0xA0, command);
            if (!DeviceIoControl(h, 0x0004D02C, p, (uint)b.Length, p, (uint)b.Length, out _, 0) || (a->Command & 1) != 0) return null; // na volta, o lugar do comando traz o estado; bit 0 é erro
            data?.AsSpan().Clear();
            if (data is not null) b.AsSpan(head).CopyTo(data);
            return a->Count;
        }
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(4000)) foreach (var d in _disks) d.Handle.Dispose(); // preso num disco: o Windows fecha ao encerrar o processo
    }

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle h, uint code, void* i, uint ni, void* o, uint no, out uint n, nint overlapped);
}
