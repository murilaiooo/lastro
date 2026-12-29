using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Lastro.Core.Thermal;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Thermal;

/// <summary>Um módulo assinado carregado no driver PawnIO. Só chama as funções que o módulo publica.</summary>
internal sealed unsafe partial class PawnModule : IDisposable
{
    private const uint Load = 41394u << 16 | 0x821 << 2, Run = 41394u << 16 | 0x841 << 2;
    private const int NameLength = 32;
    private readonly SafeFileHandle _h;

    public PawnModule(string name)
    {
        _h = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO", 0xC0000000, 3, 0, 3, 0x80, 0);
        if (_h.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError(), "O driver PawnIO não abriu");
        using var s = typeof(PawnModule).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        var bin = new byte[s.Length]; s.ReadExactly(bin);
        fixed (byte* p = bin)
            if (!DeviceIoControl(_h, Load, p, (uint)bin.Length, null, 0, out _, 0))
            {
                var e = Marshal.GetLastPInvokeError();
                _h.Dispose();
                throw new Win32Exception(e, "O PawnIO recusou o módulo " + name);
            }
    }

    /// <param name="function">Nome em ASCII.</param>
    public long Call(ReadOnlySpan<byte> function, ReadOnlySpan<long> input, bool answers)
    {
        Span<long> o = stackalloc long[1];
        Call(function, input, answers ? o : []);
        return answers ? o[0] : 0;
    }
    public void Call(ReadOnlySpan<byte> function, ReadOnlySpan<long> input, Span<long> output)
    {
        Span<byte> q = stackalloc byte[NameLength + 8 * Math.Max(1, input.Length)];
        q.Clear();
        function.CopyTo(q);
        MemoryMarshal.AsBytes(input).CopyTo(q[NameLength..]);
        bool ok; uint n;
        fixed (byte* p = q) fixed (long* o = output) ok = DeviceIoControl(_h, Run, p, (uint)(NameLength + 8 * input.Length), o, (uint)(8 * output.Length), out n, 0);
        if (!ok) throw new IOException($"O driver recusou {Encoding.ASCII.GetString(function)}", Marshal.GetLastPInvokeError());
        if (output.Length > 0 && n != 8 * output.Length) throw new IOException($"Resposta curta em {Encoding.ASCII.GetString(function)}");
    }
    public void Dispose() => _h.Dispose();

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle h, uint code, byte* i, uint ni, void* o, uint no, out uint n, nint overlapped);
}

/// <summary>Trava com nome conhecido pelos outros monitores de hardware.</summary>
internal sealed class SharedLock : IDisposable
{
    private readonly Mutex _m;
    public SharedLock(string name)
    {
        try
        {
            var everyone = new MutexSecurity();
            everyone.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MutexRights.FullControl, AccessControlType.Allow));
            _m = MutexAcl.Create(false, name, out _, everyone);
        }
        catch (UnauthorizedAccessException) { _m = Mutex.OpenExisting(name); }
    }
    // Trava abandonada por um programa que morreu passa a ser nossa
    public bool Enter(int ms) { try { return _m.WaitOne(ms); } catch (AbandonedMutexException) { return true; } }
    public void Leave() => _m.ReleaseMutex();
    public void Dispose() => _m.Dispose();
}

/// <summary>O chip de ventoinhas da placa-mãe, pelas portas que o módulo LpcIO libera depois de achar o endereço dele.</summary>
internal sealed class LpcBus : IEcBus, IDisposable
{
    private readonly PawnModule _io;
    private readonly SharedLock _isa = new(@"Global\Access_ISABUS.HTP.Method");
    private readonly ushort _page, _index, _data; private readonly int _slot; private int _bank = -1;
    public ushort Base { get; }
    public ChipModel Model { get; }

    /// <param name="only">Placa conferida: procura só o chip que ela tem, do jeito de sempre.</param>
    public LpcBus(ushort? only = null)
    {
        _io = new("LpcIO.bin");
        try
        {
            if (!_isa.Enter(Nct6687.BusMs)) throw new TimeoutException("Outro programa está segurando o barramento da placa-mãe");
            try { (Base, Model, _slot) = Find(only); } finally { _isa.Leave(); }
            // NCT668x: janela 1 do controlador embutido, porque a 0 é a do próprio firmware. Os outros têm só índice e valor, nas mesmas portas
            (_page, _index, _data) = ((ushort)(Base + 4), (ushort)(Base + 5), (ushort)(Base + 6));
        }
        catch { Dispose(); throw; }
    }

    private void Out(int port, int value) => _io.Call("ioctl_pio_outb"u8, [port, value], false);
    private (ushort, ChipModel, int) Find(ushort? only)
    {
        var other = 0;
        for (var slot = 0; slot < 2; slot++)
        {
            var port = slot == 0 ? 0x2E : 0x4E;
            _io.Call("ioctl_select_slot"u8, [slot], false);
            Out(port, 0x87); Out(port, 0x87);
            try
            {
                var id = Sio(0x20) << 8 | Sio(0x21);
                if (BoardChips.Of(id) is { Port: not ChipFamily.Ite } m && (only is null || only == id)) return (Address(m, 0x0B), m, slot);
                if (id is not (0 or 0xFFFF)) other = id;
            }
            finally { Out(port, 0xAA); }
            // Os da ITE só respondem a outra senha, e o principal fica sempre na primeira porta
            if (only is not null || slot != 0) continue;
            Out(port, 0x87); Out(port, 0x01); Out(port, 0x55); Out(port, 0x55);
            var ite = Sio(0x20) << 8 | Sio(0x21);
            try
            {
                if (BoardChips.Of(ite) is { Port: ChipFamily.Ite } m) return (Address(m, 0x04), m, slot);
                if (ite is not (0 or 0xFFFF)) other = ite;
            }
            finally { if (ite >> 8 is 0x86 or 0x87) _io.Call("ioctl_superio_outb"u8, [0x02, 0x02], false); }
        }
        throw new NotSupportedException(other == 0 ? "Nenhum chip de ventoinhas respondeu nesta placa" : $"O chip desta placa ({other:X4}) ainda não é conhecido pelo Lastro");
    }
    private ushort Address(ChipModel m, int device)
    {
        _io.Call("ioctl_find_bars"u8, [], false);
        _io.Call("ioctl_superio_outb"u8, [0x07, device], false);
        var a = Sio(0x60) << 8 | Sio(0x61);
        Thread.Sleep(1);
        if (a != (Sio(0x60) << 8 | Sio(0x61))) throw new IOException("O endereço do chip mudou entre duas leituras");
        if (a == 0xFFFF) throw new IOException("O chip não disse o endereço dele");
        a &= 0xFFF8; // os três bits de baixo não fazem parte do endereço, e algumas BIOS os deixam ligados
        if (a < 0x100 || (a & 0xF000) != 0) throw new IOException($"Endereço inesperado do chip: {a:X4}");
        if ((Sio(0x30) & 1) == 0) throw new IOException("O monitoramento está desligado no chip");
        if (m.Locked) Unlock();
        return (ushort)a;
    }
    /// <summary>Nos Nuvoton mais novos a BIOS pode trancar a janela de leitura. É um bit da configuração do chip.</summary>
    private void Unlock() { var v = Sio(0x28); if ((v & 0x10) != 0) _io.Call("ioctl_superio_outb"u8, [0x28, v & ~0x10], false); }
    public bool Reopen()
    {
        if (!Model.Locked) return false;
        var port = _slot == 0 ? 0x2E : 0x4E;
        Out(port, 0x87); Out(port, 0x87);
        try { if ((Sio(0x20) << 8 | Sio(0x21)) != Model.Id) return false; Unlock(); return true; }
        finally { Out(port, 0xAA); _bank = -1; }
    }
    private int Sio(int register) => (byte)_io.Call("ioctl_superio_inb"u8, [register], true);

    private void Point(ushort address)
    {
        if (Model.Port == ChipFamily.NuvotonBank)
        {
            // O banco escolhido vale até alguém trocar, e com o barramento reservado ninguém troca
            if (_bank != address >> 8) { Out(_index, 0x4E); Out(_data, address >> 8); _bank = address >> 8; }
            Out(_index, address & 0xFF);
            return;
        }
        if (Model.Port == ChipFamily.Ite) { Out(_index, address & 0xFF); return; }
        _io.Call("ioctl_pio_outb"u8, [_page, 0xFF], false);
        _io.Call("ioctl_pio_outb"u8, [_page, address >> 8], false);
        _io.Call("ioctl_pio_outb"u8, [_index, address & 0xFF], false);
    }
    public bool Enter(int ms) { _bank = -1; return _isa.Enter(ms); }
    public void Leave() => _isa.Leave();
    public byte Read(ushort address) { Point(address); return (byte)_io.Call("ioctl_pio_inb"u8, [_data], true); }
    public void Write(ushort address, byte value) { Point(address); _io.Call("ioctl_pio_outb"u8, [_data, value], false); }
    public void Pause(int ms) => Thread.Sleep(ms);
    public long Ms => Environment.TickCount64;
    public void Dispose() { _io.Dispose(); _isa.Dispose(); }
}

/// <summary>Temperatura do processador AMD pelos registros do SMN. Só leitura: o módulo nem tem função de escrever.</summary>
internal sealed class AmdCpu : IDisposable
{
    private readonly PawnModule _io = new("AMDFamily17.bin");
    private readonly SharedLock _pci = new(@"Global\Access_PCI");
    private readonly uint _ccd;
    /// <summary>Medido em 24/12/2026: outro programa segura esta trava por até 244 ms. Com 200 ms de espera, 2 % das leituras se perdiam. Cabe com folga nos 6 s do vigia.</summary>
    private const int WaitMs = 700;
    public static (int Family, int Model) Id()
    {
        if (!System.Runtime.Intrinsics.X86.X86Base.IsSupported) return (0, 0);
        var (_, b, c, d) = System.Runtime.Intrinsics.X86.X86Base.CpuId(0, 0);
        if (b != 0x68747541 || d != 0x69746E65 || c != 0x444D4163) return (0, 0); // AuthenticAMD
        var a = System.Runtime.Intrinsics.X86.X86Base.CpuId(1, 0).Eax;
        return ((a >> 8 & 0xF) + (a >> 20 & 0xFF), a >> 4 & 0xF | a >> 12 & 0xF0);
    }
    public AmdCpu()
    {
        var (family, model) = Id();
        if (family is not (0x17 or 0x19 or 0x1A)) { Dispose(); throw new NotSupportedException("A temperatura deste processador ainda não é lida pelo Lastro"); }
        _ccd = model switch { 0x61 or 0x44 => 0x59B08, 0x21 or 0x31 or 0x71 => 0x59954, _ => 0 };
    }
    private uint Smn(uint at) => (uint)_io.Call("ioctl_read_smn"u8, [at], true);

    /// <returns>Tctl e até oito blocos de núcleos. NaN onde não há leitura.</returns>
    public (double Tctl, double[] Ccd) Read()
    {
        if (!_pci.Enter(WaitMs)) throw new TimeoutException("Outro programa está segurando o barramento do processador");
        try
        {
            var raw = Smn(0x59800);
            // Bit 19: a escala começa em −49 °C
            var t = (raw >> 21) * .125 - ((raw & 0x80000) != 0 ? 49 : 0);
            var ccd = new double[_ccd == 0 ? 0 : 8];
            for (uint i = 0; i < ccd.Length; i++)
            {
                var v = Smn(_ccd + 4 * i) & 0xFFF;
                var c = v * .125 - 305;
                ccd[i] = v > 0 && c is > -40 and < 125 ? c : double.NaN;
            }
            return (raw >> 21 == 0 ? double.NaN : t, ccd);
        }
        finally { _pci.Leave(); }
    }
    public void Dispose() { _io.Dispose(); _pci.Dispose(); }
}

/// <summary>Temperatura do processador Intel pelos registros que o módulo libera. O módulo sabe escrever; daqui só sai leitura.</summary>
internal sealed class IntelCpu : IDisposable
{
    private readonly PawnModule _io; private readonly int _limit;
    public IntelCpu()
    {
        if (!Is()) throw new NotSupportedException("Este processador Intel não informa a temperatura do conjunto");
        _io = new("IntelMSR.bin");
        try { _limit = IntelTemp.Limit(Msr(IntelTemp.Target)) ?? throw new NotSupportedException("O processador Intel não disse qual é o limite dele"); }
        catch { Dispose(); throw; }
    }
    private static bool Is()
    {
        if (!System.Runtime.Intrinsics.X86.X86Base.IsSupported) return false;
        var (top, b, c, d) = System.Runtime.Intrinsics.X86.X86Base.CpuId(0, 0);
        return b == 0x756E6547 && d == 0x49656E69 && c == 0x6C65746E && top >= 6 && (System.Runtime.Intrinsics.X86.X86Base.CpuId(6, 0).Eax & 1 << 6) != 0; // GenuineIntel com sensor do conjunto
    }
    private ulong Msr(long at) => (ulong)_io.Call("ioctl_read_msr"u8, [at], true);
    public double Limit => _limit;
    public double Read() => IntelTemp.Read(_limit, Msr(IntelTemp.Package));
    public void Dispose() => _io.Dispose();
}
