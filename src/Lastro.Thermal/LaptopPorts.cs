using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Lastro.Core.Thermal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Thermal;

/// <summary>Descobre de que família é o notebook e abre a porta dela. Família desconhecida não recebe comando nenhum.</summary>
internal static class LaptopDoor
{
    public static (IDisposable Bus, IBoardChip Chip) Open(bool pawn)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        string Of(string name) => (k?.GetValue(name) as string)?.Trim() ?? "";
        var (maker, model, family, version, bios, board) = (Of("SystemManufacturer"), Of("SystemProductName"), Of("SystemFamily"), Of("SystemVersion"), Of("BIOSVersion"), Of("BaseBoardProduct"));
        bool Is(string name) => maker.Contains(name, StringComparison.OrdinalIgnoreCase);
        (IDisposable, IBoardChip) Try<P>(P port, Func<P, IBoardChip?> open, string no) where P : IDisposable
        {
            try { if (open(port) is { } c) { c.Read(); return (port, c); } throw new NotSupportedException(no); }
            catch { port.Dispose(); throw; }
        }
        if (Is("LENOVO") && (family.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase) || version.StartsWith("ThinkPad", StringComparison.OrdinalIgnoreCase)))
        {
            if (!ThinkPadFan.Known(bios)) throw new NotSupportedException("Neste ThinkPad o controle da ventoinha fica em outro lugar, que o Lastro não conhece");
            if (!pawn) throw new NotSupportedException("Falta o driver PawnIO, que o instalador do Lastro oferece");
            return Try(new EcPorts(), b => new ThinkPadFan(b, bios), "");
        }
        if (Is("LENOVO")) return Try(new WmiPort(), p => p.LenovoFans() is { Length: > 0 } f ? new LenovoGaming(p, f) : null, "Este Lenovo não aceita velocidade de ventoinha pelo Windows");
        if (Is("ASUS")) return Try(new AsusPort(), p => AsusGaming.Fans(p) is { Length: > 0 } f ? new AsusGaming(p, f) : null, "Este ASUS não aceita curva de ventoinha");
        if (Is("Acer")) return Try(new WmiPort(), p => AcerGaming.Known(p) ? new AcerGaming(p) : null, "Este Acer não aceita velocidade de ventoinha pelo Windows");
        if (Is("HP") || Is("Hewlett")) return HpGaming.Known(board) ? Try(new WmiPort(), HpGaming.Open, "Este HP não informou os limites das ventoinhas") : throw new NotSupportedException("Neste HP não se conhece um jeito seguro de comandar a ventoinha");
        if (pawn && Is("Dell") && DellSteps.Known(model)) return Try(new SmmPort(), p => DellSteps.Open(p, model), "Este Dell não respondeu sobre as ventoinhas");
        if (Is("Dell") || Is("Alienware")) return Try(new WmiPort(), p => DellGaming.Fans(p) is { Length: > 0 } f ? new DellGaming(p, f) : null, "Este Dell não aceita velocidade de ventoinha pelo Windows");
        if (Is("Micro-Star") || Is("MSI")) return Try(new WmiPort(), p => MsiLaptop.Known(p) ? new MsiLaptop(p) : null, "Este MSI não tem a tabela de ventoinha esperada");
        throw new NotSupportedException($"Ainda não se conhece um jeito de comandar a ventoinha nos notebooks {maker}");
    }
}

/// <summary>
/// O controlador embutido do ThinkPad, um registro por vez. Usa a segunda porta, que o Windows não usa, e só cai na porta comum quando a segunda não existe.
/// </summary>
internal sealed class EcPorts : IEcBus, IDisposable
{
    private readonly PawnModule _io; private readonly SharedLock _ec = new(@"Global\Access_EC"); private readonly int _data, _command;
    public EcPorts()
    {
        try { (_io, _data, _command) = (new("LpcThinkpadEC.bin"), 0x1600, 0x1604); }
        catch (Win32Exception) { try { (_io, _data, _command) = (new("LpcACPIEC.bin"), 0x62, 0x66); } catch { _ec.Dispose(); throw; } }
    }
    private byte In(int port) => (byte)_io.Call("ioctl_pio_read"u8, [port], true);
    private void Out(int port, byte v) => _io.Call("ioctl_pio_write"u8, [port, v], false);
    private void Until(int bit, bool on)
    {
        var end = Ms + 100;
        for (var n = 0; (In(_command) >> bit & 1) != 0 != on; n++) { if (Ms > end) throw new TimeoutException("O controlador do notebook não respondeu"); if (n > 50) Thread.Sleep(1); }
    }
    /// <summary>Bit 0: há resposta para pegar. Bit 1: ele ainda não leu o que foi mandado.</summary>
    private T Talk<T>(Func<T> talk)
    {
        for (var n = 0; ; n++)
            try { Until(1, false); if ((In(_command) & 1) != 0) In(_data); return talk(); }
            catch (TimeoutException) when (n < 2) { Thread.Sleep(5); }
    }
    public byte Read(ushort address) => Talk(() => { Out(_command, 0x80); Until(1, false); Out(_data, (byte)address); Until(1, false); Until(0, true); return In(_data); });
    public void Write(ushort address, byte value) => Talk(() => { Out(_command, 0x81); Until(1, false); Out(_data, (byte)address); Until(1, false); Out(_data, value); Until(1, false); return true; });
    public bool Enter(int ms) => _ec.Enter(ms);
    public void Leave() => _ec.Leave();
    public void Pause(int ms) => Thread.Sleep(ms);
    public long Ms => Environment.TickCount64;
    public void Dispose() { _io.Dispose(); _ec.Dispose(); }
}

/// <summary>Os serviços de firmware da Dell, pelo módulo que confere se a máquina é mesmo da marca.</summary>
internal sealed class SmmPort : ILaptopPort, IDisposable
{
    private readonly PawnModule _io = new("DellSMM.bin");
    public ulong? Ask(string method, uint a, uint b = 0)
    {
        Span<long> r = stackalloc long[6];
        try { _io.Call("ioctl_query_smm"u8, [a, 0, 0, b, 0, 0], r); return (uint)r[0]; } catch (IOException) { return null; }
    }
    public byte[]? Talk(string method, byte[] data) => null;
    public long Ms => Environment.TickCount64;
    public void Dispose() => _io.Dispose();
}

/// <summary>A porta do driver da própria ASUS, que vem com o notebook.</summary>
internal sealed unsafe partial class AsusPort : ILaptopPort, IDisposable
{
    private readonly SafeFileHandle _h = CreateFileW(@"\\.\ATKACPI", 0xC0000000, 3, 0, 3, 0x80, 0);
    public AsusPort() { if (_h.IsInvalid) { _h.Dispose(); throw new NotSupportedException("O driver da ASUS que fala com as ventoinhas não está instalado"); } }
    public ulong? Ask(string method, uint a, uint b = 0)
    {
        var q = new byte[8]; BinaryPrimitives.WriteUInt32LittleEndian(q, a); BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(4), b);
        return Talk(method, q) is { } r ? BinaryPrimitives.ReadUInt32LittleEndian(r) : null;
    }
    public byte[]? Talk(string method, byte[] data)
    {
        var q = new byte[8 + data.Length]; var r = new byte[16];
        System.Text.Encoding.ASCII.GetBytes(method, q); BinaryPrimitives.WriteInt32LittleEndian(q.AsSpan(4), data.Length); data.CopyTo(q, 8);
        fixed (byte* i = q, o = r) return DeviceIoControl(_h, 0x0022240C, i, (uint)q.Length, o, 16, out _, 0) ? r : null;
    }
    public long Ms => Environment.TickCount64;
    public void Dispose() => _h.Dispose();
    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeviceIoControl(SafeFileHandle h, uint code, byte* i, uint ni, byte* o, uint no, out uint n, nint overlapped);
}

/// <summary>
/// Os métodos que o fabricante publica no WMI. Tudo corre numa thread só, e toda pergunta tem prazo: firmware travado vira erro, nunca espera sem fim.
/// </summary>
internal sealed class WmiPort : ILaptopPort, IDisposable
{
    public const int WaitMs = 2500;
    private readonly BlockingCollection<Action> _jobs = []; private Wmi? _wmi; private volatile bool _stuck;
    private readonly Dictionary<string, (string Path, Wmi.Item Shape)?> _open = [];
    public WmiPort() => new Thread(() =>
    {
        foreach (var j in _jobs.GetConsumingEnumerable()) j();
        Drop(); _jobs.Dispose();
    }) { Name = "Firmware do notebook", IsBackground = true }.Start();
    private void Drop() { foreach (var o in _open.Values) o?.Shape.Dispose(); _open.Clear(); _wmi?.Dispose(); _wmi = null; }

    private T On<T>(Func<Wmi, T> ask)
    {
        if (_stuck) throw new TimeoutException("O firmware do notebook ainda não respondeu à pergunta anterior");
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _stuck = true;
        _jobs.Add(() =>
        {
            try { done.TrySetResult(ask(_wmi ??= new(@"ROOT\WMI"))); }
            catch (Exception e) when (e is IOException or COMException or OutOfMemoryException) { Drop(); done.TrySetException(e as IOException ?? new IOException(e.Message)); }
            catch (Exception e) { done.TrySetException(e); }
            finally { _stuck = false; }
        });
        if (((IAsyncResult)done.Task).AsyncWaitHandle.WaitOne(WaitMs)) return done.Task.GetAwaiter().GetResult();
        throw new TimeoutException("O firmware do notebook demorou demais para responder");
    }

    private (string Path, Wmi.Item Shape)? Of(Wmi w, string type, string method)
    {
        if (_open.TryGetValue(type + method, out var known)) return known;
        using var c = w.Class(type); var shape = c?.Method(method);
        if (shape is null) return null; // pode ainda não ter subido: pergunta de novo na próxima
        var all = w.Query("SELECT * FROM " + type);
        try { if (all.FirstOrDefault()?.Text("__PATH") is { } path) return _open[type + method] = (path, shape); shape.Dispose(); return null; }
        finally { foreach (var x in all) x.Dispose(); }
    }
    private T? Run<T>(Wmi w, string type, string method, Action<Wmi.Item> fill, Func<Wmi.Item?, T?> read)
    {
        if (Of(w, type, method) is not { } o) return default;
        using var i = o.Shape.New(); fill(i);
        if (!w.Run(o.Path, method, i, out var r)) return default;
        using (r) return read(r);
    }

    public ulong? Ask(string method, uint a, uint b = 0) => On<ulong?>(w => method switch
    {
        "GetFeatureValue" => Run(w, "LENOVO_OTHER_METHOD", method, i => i.Put("IDs", a), o => o?.Number("value")),
        "SetFeatureValue" => Run<ulong?>(w, "LENOVO_OTHER_METHOD", method, i => i.Put("IDs", a).Put("value", b), _ => 1),
        "GetGamingSysInfo" or "GetGamingFanBehavior" or "GetGamingFanSpeed" => Run(w, "AcerGamingFunction", method, i => i.Put("gmInput", a), o => o?.Number("gmOutput")),
        "SetGamingFanBehavior" or "SetGamingFanSpeed" => Run(w, "AcerGamingFunction", method, i => i.Put64("gmInput", a), o => o?.Number("gmOutput")),
        "Thermal_Information" or "Thermal_Control" => Run(w, "AWCCWmiMethodFunction", method, i => i.Put("arg2", a), o => o?.Number("argr")),
        _ => throw new ArgumentException(method),
    });

    public byte[]? Talk(string method, byte[] data) => On(w =>
    {
        if (method.Length > 2)
        {
            using var shape = w.Class("Package_32"); if (shape is null) return null;
            using var ask = shape.New(); ask.Put("Bytes", data);
            return Run(w, "MSI_ACPI", method, i => i.Put("Data", ask), o => { using var d = o?.Inner("Data"); return d?.Bytes("Bytes"); });
        }
        // HP: o número do método diz quantos bytes a resposta pode ter
        var how = method switch { "10" => 4, "2D" or "2F" => 128, _ => 0 };
        using var bag = w.Class("hpqBDataIn"); if (bag is null) return null;
        return Run(w, "hpqBIntM", "hpqBIOSInt" + how, i =>
        {
            using var ask = bag.New();
            ask.Put("Sign", "SECU"u8.ToArray()).Put("Command", 0x20008).Put("CommandType", Convert.ToUInt32(method, 16)).Put("Size", (uint)data.Length).Put("hpqBData", data);
            i.Put("InData", ask);
        }, o => { using var d = o?.Inner("OutData"); return d?.Number("rwReturnCode") == 0 ? how == 0 ? [] : d.Bytes("Data") : null; });
    });

    /// <summary>As ventoinhas que este Lenovo diz aceitar, com os limites de fábrica.</summary>
    public LenovoFan[] LenovoFans() => On(w =>
    {
        Wmi.Item[] caps = w.Query("SELECT * FROM LENOVO_CAPABILITY_DATA_00"), test = w.Query("SELECT * FROM LENOVO_FAN_TEST_DATA");
        try
        {
            var can = new Dictionary<uint, uint>(); foreach (var c in caps) if (c.Number("IDs") is { } id && c.Number("Capability") is { } v) can[(uint)id] = (uint)v;
            var t = test.FirstOrDefault();
            return LenovoGaming.Fans(k => can.TryGetValue(k, out var v) ? v : null, t?.Numbers("FanId"), t?.Numbers("FanMinSpeed"), t?.Numbers("FanMaxSpeed"));
        }
        finally { foreach (var x in caps.Concat(test)) x.Dispose(); }
    });

    public long Ms => Environment.TickCount64;
    public void Dispose() { try { _jobs.CompleteAdding(); } catch (ObjectDisposedException) { } }
}
