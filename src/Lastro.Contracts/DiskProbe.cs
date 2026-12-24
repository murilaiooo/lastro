using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Lastro.Core.Machine;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Contracts;

public sealed record DiskState(string Name, double SizeB, bool Sata, bool Asleep, SataHealth? Health);

/// <summary>Saúde dos discos, lida sem administrador. Serve à tela e ao aviso do ícone.</summary>
public static class DiskProbe
{
    /// <summary>
    /// Pede ao Windows a previsão de falha de cada disco SATA, que vem com a página de saúde. Disco parado não é acordado.
    /// Os NVMe têm o seu próprio registro, que o gravador já guarda.
    /// </summary>
    public static DiskState[] Read()
    {
        var l = new List<DiskState>();
        for (var i = 0; i < 32; i++)
        {
            using var h = CreateFileW($@"\\.\PhysicalDrive{i}", 0, 3, 0, 3, 0, 0);
            if (h.IsInvalid) continue;
            var b = new byte[1024];
            if (!DeviceIoControl(h, 0x2D1400, new byte[12], 12, b, 1024, out var n, 0) || n < 32) continue;
            var o = BitConverter.ToInt32(b, 16); var bus = BitConverter.ToInt32(b, 28);
            if (bus is not (3 or 11 or 17) || o <= 0 || o >= n) continue; // ATA, SATA e NVMe. Pendrive e disco virtual não entram
            var end = Array.IndexOf(b, (byte)0, o); var name = Encoding.ASCII.GetString(b, o, (end < 0 ? (int)n : end) - o).Trim();
            var size = new byte[64]; double bytes = DeviceIoControl(h, 0x700A0, null, 0, size, 64, out n, 0) && n >= 32 ? BitConverter.ToInt64(size, 24) : 0;
            var sata = bus != 17; var asleep = GetDevicePowerState(h, out var on) && !on; SataHealth? health = null;
            var page = new byte[516];
            if (sata && !asleep && DeviceIoControl(h, 0x2D1100, null, 0, page, 516, out n, 0) && n >= 366) health = DiskHealth.Read(BitConverter.ToInt32(page, 0) != 0, page.AsSpan(4));
            l.Add(new(name, bytes, sata, asleep, health));
        }
        return [.. l];
    }

    private static string File => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "saude-discos.json");
    /// <summary>Compara com a última nota guardada e guarda a nova. Sem leitura não muda nada: disco parado não vira melhora nem piora.</summary>
    /// <returns>Os discos que pioraram e pedem cuidado.</returns>
    public static (string Name, Verdict Now)[] Worse(IEnumerable<(string Name, Verdict Now)> seen)
    {
        Dictionary<string, Health> old;
        try { old = System.IO.File.Exists(File) ? JsonSerializer.Deserialize<Dictionary<string, Health>>(System.IO.File.ReadAllText(File)) ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { old = []; }
        var l = DiskHealth.Worse(old, seen);
        try { Directory.CreateDirectory(Path.GetDirectoryName(File)!); System.IO.File.WriteAllText(File + ".novo", JsonSerializer.Serialize(old)); System.IO.File.Move(File + ".novo", File, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } // sem guardar, avisaria a cada vez
        return l;
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sa, uint mode, uint flags, nint template);
    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[]? i, int ni, byte[]? o, int no, out uint n, nint ov);
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetDevicePowerState(SafeFileHandle h, [MarshalAs(UnmanagedType.Bool)] out bool on);
}
