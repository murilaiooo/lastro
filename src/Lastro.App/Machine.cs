using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Lastro.Contracts;
using Lastro.Core.Machine;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Lastro.App;

internal sealed record GpuCard(string Name, string? Driver, double? VramGb, string? Bios, string? Link, string? Power, string? Clocks, int? Units, int? BusBits);
internal sealed record MachineSheet(string Cpu, Board? Board, GpuCard[] Gpus, string[] Features);

/// <summary>Ficha das peças, lida na hora em que a tela abre. Só leitura e sem administrador. Número de série nunca sai daqui.</summary>
internal static class Machine
{
    /// <summary>Com o gravador de mentira, as peças também são de exemplo: nada na tela é deste PC.</summary>
    public static bool Sample { get; } = Environment.GetCommandLineArgs().Contains("--dev") && Environment.GetEnvironmentVariable("LASTRO_PECAS") != "reais";
    /// <summary>Peças de exemplo de um notebook: vídeo integrado, um disco, sem ventoinha e sem luzes que o Lastro comande.</summary>
    public static bool Laptop { get; } = Sample && Environment.GetEnvironmentVariable("LASTRO_PECAS") == "notebook";
    private static MachineSheet? _sheet;

    public static MachineSheet Read() => _sheet ??= Laptop ? Samples.Notebook : Sample ? Samples.Sheet : new(Cpu(), Firmware(), Gpus(), Features());

    private static string Cpu() => (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null)?.ToString() ?? "").Trim();
    private static Board? Firmware()
    {
        var n = GetSystemFirmwareTable(0x52534D42, 0, null, 0);
        if (n is 0 or > 1 << 20) return null;
        var b = new byte[n];
        return GetSystemFirmwareTable(0x52534D42, 0, b, n) == n ? Smbios.Read(b) : null;
    }
    private static string[] Features()
    {
        (string, bool)[] l =
        [
            ("AES", System.Runtime.Intrinsics.X86.Aes.IsSupported), ("AVX", System.Runtime.Intrinsics.X86.Avx.IsSupported), ("AVX2", System.Runtime.Intrinsics.X86.Avx2.IsSupported), ("FMA", System.Runtime.Intrinsics.X86.Fma.IsSupported),
            ("AVX-512", System.Runtime.Intrinsics.X86.Avx512F.IsSupported),
        ];
        return [.. l.Where(x => x.Item2).Select(x => x.Item1)];
    }

    private static GpuCard[] Gpus()
    {
        var l = new List<GpuCard>(); var nv = Nvidia();
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        var present = PresentDrivers.List().Where(d => d.Class.Equals("Display", StringComparison.OrdinalIgnoreCase)).Select(d => d.Device).ToHashSet();
        foreach (var n in k?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)) ?? [])
        {
            using var c = Open(k!, n);
            if (c?.GetValue("DriverDesc") is not string name || !present.Contains(name) || l.Any(x => x.Name == name) || name.Contains("Basic", StringComparison.Ordinal)) continue;
            var card = nv.FirstOrDefault(x => name.EndsWith(x.Name, StringComparison.OrdinalIgnoreCase));
            l.Add(card is not null ? card with { Name = name } : new(name, c.GetValue("DriverVersion") as string, c.GetValue("HardwareInformation.qwMemorySize") is long m and > 0 ? m / 1073741824.0 : null, Bios(c.GetValue("HardwareInformation.BiosString")), null, null, null, null, null));
        }
        return [.. l.OrderByDescending(x => x.VramGb)];
        static RegistryKey? Open(RegistryKey k, string n) { try { return k.OpenSubKey(n); } catch (System.Security.SecurityException) { return null; } }
        static string? Bios(object? v) => (v switch { string s => s, byte[] b => Encoding.Unicode.GetString(b).TrimEnd('\0'), _ => "" }).Trim() is { Length: > 0 } x ? x : null;
    }

    private static List<GpuCard> Nvidia()
    {
        var l = new List<GpuCard>();
        try
        {
            if (nvmlInit_v2() != 0) return l;
            try
            {
                if (nvmlDeviceGetCount_v2(out var n) != 0) return l;
                for (uint i = 0; i < n; i++)
                {
                    if (nvmlDeviceGetHandleByIndex_v2(i, out var d) != 0) continue;
                    string? S(Func<nint, byte[], uint, int> f) { var b = new byte[96]; return f(d, b, 96) == 0 ? Encoding.ASCII.GetString(b).TrimEnd('\0') : null; }
                    uint? U(Get f) => f(d, out var v) == 0 ? v : null;
                    var ver = new byte[80]; var driver = nvmlSystemGetDriverVersion(ver, 80) == 0 ? Encoding.ASCII.GetString(ver).TrimEnd('\0') : null;
                    var mem = new ulong[3]; double? vram = nvmlDeviceGetMemoryInfo(d, mem) == 0 ? mem[0] / 1073741824.0 : null;
                    var link = U(nvmlDeviceGetMaxPcieLinkGeneration) is { } g && U(nvmlDeviceGetCurrPcieLinkWidth) is { } w ? $"PCIe {g}.0, {w} vias" : null;
                    string W(uint mw) => (mw / 1000.0).ToString("0.#", Time.Pt) + " W";
                    var power = U(nvmlDeviceGetPowerManagementLimit) is { } lim ? W(lim) + (nvmlDeviceGetPowerManagementLimitConstraints(d, out var lo, out var hi) == 0 && U(nvmlDeviceGetPowerManagementDefaultLimit) is { } def ? $" (de fábrica {W(def)}, aceita de {W(lo)} a {W(hi)})" : "") : null;
                    var clocks = nvmlDeviceGetMaxClockInfo(d, 0, out var core) == 0 && nvmlDeviceGetMaxClockInfo(d, 2, out var mc) == 0 ? $"até {core.ToString("N0", Time.Pt)} MHz, memória {mc.ToString("N0", Time.Pt)} MHz" : null;
                    if (S(nvmlDeviceGetName) is { } name) l.Add(new(name.Replace("NVIDIA ", ""), driver, vram, S(nvmlDeviceGetVbiosVersion), link, power, clocks, (int?)U(nvmlDeviceGetNumGpuCores), (int?)U(nvmlDeviceGetMemoryBusWidth)));
                }
            }
            finally { _ = nvmlShutdown(); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return l;
    }

    public static PowerState? GpuLimit()
    {
        try
        {
            if (nvmlInit_v2() != 0) return null;
            try
            {
                if (nvmlDeviceGetHandleByIndex_v2(0, out var d) != 0 || nvmlDeviceGetPowerManagementLimit(d, out var now) != 0 || nvmlDeviceGetPowerManagementDefaultLimit(d, out var def) != 0 || nvmlDeviceGetPowerManagementLimitConstraints(d, out var lo, out var hi) != 0 || hi <= lo) return null;
                var b = new byte[96]; var name = nvmlDeviceGetName(d, b, 96) == 0 ? Encoding.ASCII.GetString(b).TrimEnd('\0') : "Placa NVIDIA";
                return new(0, name, now / 1000.0, def / 1000.0, (int)Math.Ceiling(lo / 1000.0), (int)Math.Floor(hi / 1000.0), nvmlDeviceGetMaxClockInfo(d, 0, out var mhz) == 0 && mhz is > 500 and < 6000 ? (int)mhz : 0);
            }
            finally { _ = nvmlShutdown(); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    public static DiskState[] Disks() => Laptop ? Samples.Disks[..1] : Sample ? Samples.Disks : DiskProbe.Read();

    /// <summary>Discos SATA que pedem cuidado, para a tela inicial. Olha de novo a cada 6 horas.</summary>
    public static async void WatchDisks()
    {
        if (Sample || DateTime.UtcNow - _looked < TimeSpan.FromHours(6)) return;
        _looked = DateTime.UtcNow;
        SickDisks = await Task.Run(() => Disks().Where(d => d.Sata).Select(d => (d.Name, DiskHealth.Of(d.Health))).Where(x => x.Item2.Level is Health.Watch or Health.Bad).Select(x => $"Disco {x.Name}: {(x.Item2.Level == Health.Bad ? "ruim" : "atenção")}. {x.Item2.Why}").ToArray());
    }
    public static string[] SickDisks { get; private set; } = [];
    private static DateTime _looked;

    private delegate int Get(nint d, out uint v);
    [DllImport("kernel32")] private static extern uint GetSystemFirmwareTable(uint provider, uint id, byte[]? b, uint n);
    private const string Lib = "nvml";
    private const DllImportSearchPath Sys = DllImportSearchPath.System32;
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlInit_v2();
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlShutdown();
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetCount_v2(out uint n);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint d);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlSystemGetDriverVersion(byte[] b, uint n);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetName(nint d, byte[] b, uint n);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetVbiosVersion(nint d, byte[] b, uint n);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetMemoryInfo(nint d, [Out] ulong[] m);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetMaxPcieLinkGeneration(nint d, out uint v);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetCurrPcieLinkWidth(nint d, out uint v);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetNumGpuCores(nint d, out uint v);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetMemoryBusWidth(nint d, out uint v);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetPowerManagementLimit(nint d, out uint v);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetPowerManagementDefaultLimit(nint d, out uint v);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetPowerManagementLimitConstraints(nint d, out uint lo, out uint hi);
    [DllImport(Lib)] [DefaultDllImportSearchPaths(Sys)] private static extern int nvmlDeviceGetMaxClockInfo(nint d, int type, out uint v);
}

/// <summary>Drivers das peças ligadas agora, como o Gerenciador de Dispositivos mostra.</summary>
internal static class PresentDrivers
{
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size; public Guid Class; public uint Inst; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Key(string g, uint id) { public Guid G = new(g); public uint Id = id; }
    private const string Dev = "a45c254e-df1c-4efd-8020-67d146a850e0", Drv = "a8b865dd-2e3d-4094-ad97-e593a70c75d6";
    private static Key _desc = new(Dev, 2), _ids = new(Dev, 3), _class = new(Dev, 9), _friendly = new(Dev, 14), _date = new(Drv, 2), _version = new(Drv, 3), _provider = new(Drv, 9), _problem = new("4340a6c5-93fa-4706-972c-7b648008a5a7", 3);

    public static List<InstalledDriver> List()
    {
        if (Machine.Sample) return Samples.Installed;
        var l = new List<InstalledDriver>();
        var set = SetupDiGetClassDevsW(0, null, 0, 6); // presentes, de todas as classes
        if (set == -1) return l;
        try
        {
            var d = new Info { Size = Marshal.SizeOf<Info>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
            {
                byte[]? P(ref Key k)
                {
                    var b = new byte[2048];
                    return SetupDiGetDevicePropertyW(set, ref d, ref k, out _, b, b.Length, out var n, 0) && n <= b.Length ? b[..n] : null;
                }
                string S(ref Key k) => P(ref k) is { } b ? Encoding.Unicode.GetString(b).TrimEnd('\0') : "";
                var name = S(ref _friendly) is { Length: > 0 } f ? f : S(ref _desc);
                if (name.Length == 0) continue;
                DateOnly? date = P(ref _date) is { Length: 8 } t && BitConverter.ToInt64(t) is > 0 and var ft ? DateOnly.FromDateTime(DateTime.FromFileTimeUtc(ft)) : null;
                l.Add(new(name, S(ref _class), S(ref _provider), S(ref _version) is { Length: > 0 } v ? v : null, date, P(ref _problem) is { Length: 4 } p ? BitConverter.ToInt32(p) : 0, S(ref _ids).Split('\0', StringSplitOptions.RemoveEmptyEntries)));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return l;
    }
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint SetupDiGetClassDevsW(nint cls, string? e, nint hwnd, uint flags);
    [DllImport("setupapi", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetupDiEnumDeviceInfo(nint set, uint i, ref Info d);
    [DllImport("setupapi", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetupDiGetDevicePropertyW(nint set, ref Info d, ref Key k, out uint type, byte[] b, int n, out int need, uint flags);
    [DllImport("setupapi")] private static extern int SetupDiDestroyDeviceInfoList(nint set);
}

/// <summary>Dados inventados, para o modo de demonstração e para as imagens publicadas.</summary>
internal static class Samples
{
    public static readonly MachineSheet Sheet = new("Processador de Exemplo 8 núcleos", new("Marca Exemplo", "Placa B-100", "Marca Exemplo", "1.20", "03/10/2026", "AM5", 8, 16, 640, 8192, 98304, 4, 131072,
        [new("Encaixe A2", 16384, "DDR5", "Memória Exemplo", "KIT-6000", 6000, 6000, 1.35), new("Encaixe B2", 16384, "DDR5", "Memória Exemplo", "KIT-6000", 6000, 6000, 1.35)]),
        [new("Placa de Vídeo Exemplo", "600.10", 12, "95.05.0A", "PCIe 4.0, 16 vias", "200 W (de fábrica 200 W, aceita de 100 W a 220 W)", "até 2.600 MHz, memória 10.500 MHz", 5888, 192)], ["AES", "AVX", "AVX2", "FMA"]);
    public static readonly MachineSheet Notebook = new("Processador de Exemplo 10 núcleos", new("Marca Exemplo", "Notebook N-14", "Marca Exemplo", "1.08", "12/05/2026", null, 10, 12, 928, 6656, 12288, 2, 32768,
        [new("Encaixe 1", 8192, "DDR5", "Memória Exemplo", "KIT-5200", 5200, 5200, 1.1), new("Encaixe 2", 8192, "DDR5", "Memória Exemplo", "KIT-5200", 5200, 5200, 1.1)]),
        [new("Vídeo Integrado Exemplo", "32.0.101.10", 0.1, null, null, null, null, null, null)], ["AES", "AVX", "AVX2", "FMA"]);
    public static readonly (string Title, double? Value)[] Volts = [("Linha de 12 V", 12.1), ("Linha de 5 V", 5.03), ("Linha de 3,3 V", 3.32), ("Núcleos do processador", 1.12), ("Controlador de memória (SoC)", 1.2), ("Memória", null)];
    public static (string Letter, string Label, long Free, long Size)[] Volumes => [("C:", Lang.English ? "System" : "Sistema", 374_000_000_000, 999_000_000_000), ("D:", Lang.English ? "Games" : "Jogos", 821_000_000_000, 1_999_000_000_000), ("E:", Lang.English ? "Files" : "Arquivos", 1_989_000_000_000, 3_999_000_000_000)];
    public static readonly DiskState[] Disks =
    [
        new("SSD Exemplo 1 TB", 1e12, true, false, new(false, 4210, 0, 0, 0, 0)), new("HD Exemplo 2 TB", 2e12, true, false, new(false, 18_300, 0, 0, 0, 0)),
    ];
    public static readonly List<InstalledDriver> Installed =
    [
        new("Placa de Vídeo Exemplo", "Display", "NVIDIA", "32.0.16.0010", new(2026, 9, 14), 0, []), new("Rede Exemplo 2.5 GbE", "Net", "Realtek", "11.28.0320", new(2026, 3, 20), 0, [@"PCI\EXEMPLO"]),
        new("Som Exemplo", "MEDIA", "Realtek", "6.0.9800.1", new(2025, 11, 4), 0, []), new("Controlador do chipset", "System", "Advanced Micro Devices", "1.2.0.126", new(2026, 1, 8), 0, []),
    ];
    public static readonly OfferedDriver[] Offers = [new("exemplo", "Realtek - Net - 11.30", "Realtek", "Rede Exemplo 2.5 GbE", new(2026, 10, 2), @"PCI\EXEMPLO"), new("exemplo-2", "Realtek - MEDIA - 6.0.9900.1", "Realtek", "Som Exemplo", new(2026, 9, 18), ""), new("exemplo-3", "AMD - System - 1.2.0.130", "AMD", "Controlador do chipset", new(2026, 8, 21), "")];
    public static readonly ProgramUpdate[] Programs = [new("Editor de Exemplo", "Exemplo.Editor", "4.1.0", "4.2.1"), new("Navegador Exemplo", "Exemplo.Navegador", "140.0", "142.0"), new("Compactador Exemplo", "Exemplo.Zip", "24.8", "25.1")];
    public static readonly List<InstalledProgram> Have =
    [
        new("Editor de Exemplo", "Estúdio Exemplo", "4.1.0", new(2026, 8, 3), false, null, 412_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-0"), new("Navegador Exemplo", "Fundação Exemplo", "140.0", new(2026, 10, 19), false, null, 386_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-1"), new("Compactador Exemplo", "Exemplo Livre", "24.8", new(2025, 12, 2), false, null, 6_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-2"),
        new("Tocador de Música", "Estúdio Exemplo", "3.6", new(2026, 5, 11), false, null, 148_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-3"), new("Planilhas Exemplo", "Escritório Exemplo", "26.2", new(2026, 11, 28), false, null, 1290_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-4"), new("Jogo de Corrida", "Jogos Exemplo", "1.14", new(2026, 12, 6), false, null, 84600_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-5"),
        new("Notas Rápidas", "Microsoft Store", "11.2.0.0", null, true, null, 37_000_000, null, null, "Exemplo.Notas_11.2.0.0_x64__0000000000000"), new("Impressora Exemplo", "Marca Exemplo", "7.0.3", new(2024, 9, 15), false, null, null, null, "C:\\Exemplo\\sair.exe", "exemplo-7"), new("Microsoft Visual C++ 2015-2022 (x64)", "Microsoft Corporation", "14.40", new(2025, 12, 2), false, null, 21_000_000, null, "C:\\Exemplo\\sair.exe", "exemplo-8"),
    ];
    public static readonly CatalogProgram[] Catalog = [new("Tocador de Música", "Exemplo.Musica", "3.6", null), new("Planilhas Exemplo", "Exemplo.Planilhas", "26.2", null)];
}
