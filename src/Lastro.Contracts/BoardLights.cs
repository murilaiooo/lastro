using System.Runtime.InteropServices;
using System.Text.Json;
using Lastro.Core.Machine;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Contracts;

/// <summary>As ventoinhas que a luz percorre uma depois da outra. Só para o desenho e para saber quantas luzes existem.</summary>
public sealed record FanRow(int Fans = 2, int Leds = 8) { public int Lights => Fans * Leds; }

/// <summary>Escolhas das luzes. Ficam no perfil da pessoa, ao lado das preferências.</summary>
/// <param name="Before">O registro da placa antes da primeira mudança do Lastro, para poder voltar.</param>
public sealed record LightBook(LightSetup? Now = null, LightSetup?[]? Profiles = null, byte[]? Before = null, FanRow? Row = null, FanSeat[]? Seats = null)
{
    /// <summary>Onde cada ventoinha está, para os desenhos que usam todas.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public FanSpot[] Spots => LightArt.Arrange(Seats);
    /// <summary>Luzes de cada ventoinha.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Leds => Math.Clamp(Row?.Leds ?? 8, 1, LedBoard.Row);
    private static string File => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "luzes.json");
    public static DateTime Stamp { get { try { return System.IO.File.GetLastWriteTimeUtc(File); } catch (IOException) { return default; } } }
    public static LightBook Load()
    {
        try { return System.IO.File.Exists(File) && JsonSerializer.Deserialize<LightBook>(System.IO.File.ReadAllText(File)) is { } b ? b with { Now = Fine(b.Now), Profiles = b.Profiles is { Length: 3 } ? [.. b.Profiles.Select(Fine)] : new LightSetup?[3] } : new(null, new LightSetup?[3]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(null, new LightSetup?[3]); }
    }
    /// <summary>Efeito que saiu da lista não volta por um arquivo antigo.</summary>
    private static LightSetup? Fine(LightSetup? s) => s is not null && LedBoard.Effect(s.Effect) is not null ? s : null;
    public bool Save()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(File)!); System.IO.File.WriteAllText(File + ".novo", JsonSerializer.Serialize(this)); System.IO.File.Move(File + ".novo", File, true); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>
/// Conversa com o controlador de luz da placa-mãe. É um aparelho USB comum: não pede administrador nem driver.
/// Só abre a placa conferida, confere o registro antes de escrever e relê depois.
/// </summary>
public static class BoardLights
{
    private static readonly Lock Gate = new();

    /// <returns>O registro de agora, ou nulo quando esta placa não está aqui ou respondeu de um jeito desconhecido.</returns>
    public static byte[]? Read() { lock (Gate) { using var h = Open(out var n); return h is null ? null : Get(h, n); } }

    /// <returns>Nulo quando a placa confirmou; senão, o motivo.</returns>
    public static string? Set(LightSetup s, bool save = false) => Write(now => LedBoard.Apply(now, s, save));
    public static string? Restore(byte[] before) => !LedBoard.Known(before) ? "A cópia da configuração antiga não serve" : Write(_ => { var r = before[..LedBoard.Size]; r[^1] = 0; return r; });

    /// <summary>Pinta luz por luz enquanto estiver aberto. Quem abre cuida de escolher outro efeito depois: a placa fica no último quadro.</summary>
    public sealed class Painter : IDisposable
    {
        private readonly SafeFileHandle _h; private readonly int _n; private readonly byte[] _b; private long _look;
        private Painter(SafeFileHandle h, int n) => (_h, _n, _b) = (h, n, new byte[n]);
        public static Painter? Start()
        {
            lock (Gate)
            {
                var h = Open(out var n); if (h is null) return null;
                var p = new Painter(h, n); if (n >= LedBoard.FrameSize && p.Take()) return p;
                h.Dispose(); return null;
            }
        }
        private bool Take()
        {
            if (Get(_h, _n) is not { } now) return false;
            if (!LedBoard.Opened(now)) { var b = new byte[_n]; LedBoard.Open(now).CopyTo(b, 0); if (!HidD_SetFeature(_h, b, _n)) return false; Thread.Sleep(30); if (Get(_h, _n) is not { } after || !LedBoard.Opened(after)) return false; }
            _look = Environment.TickCount64; return true;
        }
        /// <returns>Falso quando a placa não aceitou ou quando outro programa assumiu as luzes.</returns>
        public bool Show(ReadOnlySpan<(byte R, byte G, byte B)> one, ReadOnlySpan<(byte R, byte G, byte B)> two)
        {
            lock (Gate)
            {
                if (Environment.TickCount64 - _look > 2000) { if (Get(_h, _n) is not { } now || !LedBoard.Opened(now)) return false; _look = Environment.TickCount64; }
                LedBoard.Picture(one, two).CopyTo(_b, 0); return HidD_SetFeature(_h, _b, _n);
            }
        }
        public void Dispose() => _h.Dispose();
    }

    private static string? Write(Func<byte[], byte[]> make)
    {
        lock (Gate)
        {
            using var h = Open(out var n);
            if (h is null) return "O controlador de luz não respondeu";
            for (var i = 0; i < 2; i++)
            {
                if (Get(h, n) is not { } now) return "O controlador de luz respondeu de um jeito desconhecido. Nada mudou";
                var r = make(now); var b = new byte[n]; r.CopyTo(b, 0);
                if (!HidD_SetFeature(h, b, n)) return "A placa não aceitou o pedido";
                Thread.Sleep(30);
                if (Get(h, n) is { } after && LedBoard.Same(after, r)) return null;
            }
            return "A placa não confirmou a mudança. Outro programa pode estar cuidando das luzes";
        }
    }
    private static byte[]? Get(SafeFileHandle h, int n) { var b = new byte[n]; b[0] = LedBoard.Report; return HidD_GetFeature(h, b, n) && LedBoard.Known(b) ? b[..LedBoard.Size] : null; }

    private static SafeFileHandle? Open(out int size)
    {
        size = 0; HidD_GetHidGuid(out var g);
        if (CM_Get_Device_Interface_List_SizeW(out var n, ref g, null, 0) != 0 || n < 2) return null;
        var l = new char[n]; if (CM_Get_Device_Interface_ListW(ref g, null, l, n, 0) != 0) return null;
        foreach (var path in new string(l).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!path.Contains($"vid_{LedBoard.Vendor:x4}&pid_{LedBoard.Product:x4}", StringComparison.OrdinalIgnoreCase)) continue;
            var h = CreateFileW(path, 0xC0000000, 3, 0, 3, 0, 0);
            if (!h.IsInvalid && HidD_GetPreparsedData(h, out var p))
            {
                var c = new ushort[32]; var ok = HidP_GetCaps(p, c) == 0x110000; HidD_FreePreparsedData(p);
                if (ok && c[4] >= LedBoard.Size) { size = c[4]; return h; }
            }
            h.Dispose();
        }
        return null;
    }
    [DllImport("hid")] private static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out nint p);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint p);
    [DllImport("hid")] private static extern int HidP_GetCaps(nint p, [Out] ushort[] caps);
    [DllImport("cfgmgr32")] private static extern int CM_Get_Device_Interface_List_SizeW(out int n, ref Guid g, [MarshalAs(UnmanagedType.LPWStr)] string? id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid g, string? id, [Out] char[] b, int n, int flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sa, uint mode, uint flags, nint template);
}
