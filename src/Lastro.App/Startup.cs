using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Lastro.Contracts;
using Lastro.Core.Machine;
using Microsoft.Win32;

namespace Lastro.App;

/// <param name="Place">Run, Run32 ou StartupFolder: onde o Windows guarda a escolha.</param>
/// <param name="All">Vale para todas as contas do PC, e por isso pede o administrador.</param>
internal sealed record StartupItem(string Key, string Name, string? Maker, string? File, string Place, bool All, bool On);

/// <summary>O que abre junto com o Windows. Desligar é a mesma escolha do Gerenciador de Tarefas: nada é apagado.</summary>
internal static class Startup
{
    private const string Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", Choice = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private static readonly List<StartupItem> Pretend = Lang.English
        ? [new("a", "Example Chat", "Example Company", null, "Run", false, true), new("b", "Example Music", "Example Studio", null, "Run", false, true), new("c", "Example Printer", "Example Brand", null, "Run", true, true), new("d", "Example Store", "Example Games", null, "Run", false, false)]
        : [new("a", "Bate-papo Exemplo", "Empresa Exemplo", null, "Run", false, true), new("b", "Música Exemplo", "Estúdio Exemplo", null, "Run", false, true), new("c", "Impressora Exemplo", "Marca Exemplo", null, "Run", true, true), new("d", "Loja Exemplo", "Jogos Exemplo", null, "Run", false, false)];

    public static List<StartupItem> List()
    {
        if (Machine.Sample) return [.. Pretend];
        var l = new List<StartupItem>();
        foreach (var (hive, view, place) in new[] { (RegistryHive.CurrentUser, RegistryView.Registry64, "Run"), (RegistryHive.LocalMachine, RegistryView.Registry64, "Run"), (RegistryHive.LocalMachine, RegistryView.Registry32, "Run32") })
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view); using var k = root.OpenSubKey(Run); var all = hive == RegistryHive.LocalMachine;
                foreach (var n in k?.GetValueNames() ?? []) if (n.Length > 0 && k!.GetValue(n) is string { Length: > 0 } cmd) Add(n, Exe(cmd), place, all);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        foreach (var (dir, all) in new[] { (Environment.SpecialFolder.Startup, false), (Environment.SpecialFolder.CommonStartup, true) })
            try { if (Environment.GetFolderPath(dir) is { Length: > 0 } d && Directory.Exists(d)) foreach (var f in Directory.EnumerateFiles(d)) if (!f.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) Add(Path.GetFileName(f), f, "StartupFolder", all); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [.. l.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)];
        void Add(string key, string? file, string place, bool all)
        {
            // O antivírus do Windows e o próprio Lastro não entram: desligar um deles tira proteção ou para as ventoinhas
            if (key is "SecurityHealth" or "Lastro") return;
            string? maker = null, name = null;
            try { if (file is not null && !file.StartsWith(@"\\", StringComparison.Ordinal) && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(file)) { var v = FileVersionInfo.GetVersionInfo(file); (maker, name) = (v.CompanyName?.Trim(), v.FileDescription?.Trim()); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            l.Add(new(key, name is { Length: > 1 and < 60 } ? name : Path.GetFileNameWithoutExtension(key) is { Length: > 0 } s && place == "StartupFolder" ? s : key, maker, file, place, all, StartupMark.On(Mark(all ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, place, key))));
        }
    }
    private static byte[]? Mark(RegistryHive hive, string place, string key) { using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64); using var k = root.OpenSubKey(Choice + place); return k?.GetValue(key) as byte[]; }
    internal static string? Exe(string cmd)
    {
        var c = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (c.StartsWith('"')) return c.IndexOf('"', 1) is > 1 and var q ? c[1..q] : null;
        return c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is > 0 and var i ? c[..(i + 4)] : null;
    }

    public static async Task<string?> Set(StartupItem i, bool on)
    {
        if (Tweaker.Rehearsal) return "Isto é só um ensaio";
        if (Machine.Sample) { var at = Pretend.FindIndex(x => x.Key == i.Key); Pretend[at] = Pretend[at] with { On = on }; return null; }
        string? why = null;
        if (i.All) why = await Tweaker.Elevated($"inicio:{i.Place}:{Convert.ToHexString(Encoding.Unicode.GetBytes(i.Key))}:{(on ? 1 : 0)}");
        else try { using var k = Registry.CurrentUser.CreateSubKey(Choice + i.Place, true); k.SetValue(i.Key, StartupMark.Make(on, DateTime.UtcNow), RegistryValueKind.Binary); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { why = "O Windows não aceitou a mudança"; }
        return (await Task.Run(List)).FirstOrDefault(x => x.Key == i.Key && x.Place == i.Place && x.All == i.All)?.On == on ? null : why ?? "O Windows não aceitou a mudança";
    }
    /// <summary>Na parte com administrador: só muda a escolha de um programa que já está na lista do PC.</summary>
    public static bool Serve(string word)
    {
        if (word.Split(':') is not [_, var place, var hex, { } on] || on is not ("0" or "1") || place is not ("Run" or "Run32" or "StartupFolder")) return false;
        try
        {
            var key = Encoding.Unicode.GetString(Convert.FromHexString(hex));
            if (List().FirstOrDefault(x => x.All && x.Place == place && x.Key == key) is null) return false;
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); using var k = root.CreateSubKey(Choice + place, true);
            k.SetValue(key, StartupMark.Make(on == "1", DateTime.UtcNow), RegistryValueKind.Binary); return true;
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
}

/// <summary>Aplicativos que vieram com o Windows e estão nesta conta. Remover vale só para ela, sem administrador.</summary>
internal static class Bundled
{
    internal const string Repo = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    private static readonly HashSet<string> Pretend = ["Clipchamp.Clipchamp", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.Copilot", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.WindowsFeedbackHub", "Microsoft.OutlookForWindows", "Microsoft.WindowsMaps"];
    /// <summary>Removidos por aqui desde que o Lastro abriu, para oferecer a volta.</summary>
    public static readonly Dictionary<string, string> Gone = [];

    public static Dictionary<string, string> List()
    {
        if (Machine.Sample) return Pretend.ToDictionary(x => x, x => x + "_8wekyb3d8bbwe");
        var l = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try { using var k = Registry.CurrentUser.OpenSubKey(Repo); foreach (var n in k?.GetSubKeyNames() ?? []) if (BuiltIns.Split(n) is { } p && BuiltIns.Find(p.Name) is { } b) l[b.Package] = p.Family; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return l;
    }
    /// <returns>Os que continuam instalados.</returns>
    public static async Task<string[]> Remove(BuiltIn[] which, Action<int> at)
    {
        if (Tweaker.Rehearsal) return [.. which.Select(b => b.Name)];
        var had = await Task.Run(List);
        for (var i = 0; i < which.Length; i++)
        {
            at(i); var b = which[i]; if (BuiltIns.Find(b.Package) is null || !had.ContainsKey(b.Package)) continue;
            if (Machine.Sample) { await Task.Delay(600); Pretend.Remove(b.Package); continue; }
            // O nome vem da lista fixa do Lastro, nunca de texto lido do PC
            var script = $"$ErrorActionPreference='Stop'; try {{ Get-AppxPackage -Name '{b.Package}' | Remove-AppxPackage; exit 0 }} catch {{ exit 1 }}";
            try
            {
                using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true });
                await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or TimeoutException) { }
        }
        var now = await Task.Run(List); foreach (var b in which) if (!now.ContainsKey(b.Package) && had.TryGetValue(b.Package, out var f)) Gone[b.Package] = f;
        return [.. which.Where(b => now.ContainsKey(b.Package)).Select(b => b.Name)];
    }
    public static void Store(string family) { try { Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?PFN=" + family) { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }
}

/// <summary>Arquivos temporários desta conta e a Lixeira. Mostra o tamanho antes, e só apaga quando a pessoa confirma.</summary>
internal static class Cleaner
{
    private static bool _temp = true, _bin = true;
    /// <summary>Só o que está parado há mais de um dia: o que um programa aberto usa agora fica.</summary>
    private static IEnumerable<FileInfo> Old()
    {
        var root = new DirectoryInfo(Path.GetTempPath()); var limit = DateTime.UtcNow.AddDays(-1);
        // Atalhos para outras pastas não são seguidos: a limpeza nunca sai da pasta temporária
        return root.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System }).Where(f => { try { return f.LastWriteTimeUtc < limit && f.CreationTimeUtc < limit; } catch (IOException) { return false; } });
    }
    private static bool Safe => Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\').StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\", StringComparison.OrdinalIgnoreCase);
    public static (long Bytes, int Files) Temp()
    {
        if (Machine.Sample) return _temp ? (2_340_000_000, 4180) : (0, 0);
        if (!Safe) return (0, 0);
        long b = 0; var n = 0; try { foreach (var f in Old()) try { b += f.Length; n++; } catch (IOException) { } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } return (b, n);
    }
    public static (long Bytes, int Files) Bin()
    {
        if (Machine.Sample) return _bin ? (860_000_000, 37) : (0, 0);
        var i = new BinInfo { Size = Marshal.SizeOf<BinInfo>() }; return SHQueryRecycleBinW(null, ref i) == 0 ? (i.Bytes, (int)Math.Min(i.Count, int.MaxValue)) : (0, 0);
    }
    /// <returns>Quanto saiu de verdade.</returns>
    public static long ClearTemp()
    {
        if (Tweaker.Rehearsal) return 0;
        if (Machine.Sample) { _temp = false; return 2_340_000_000; }
        if (!Safe) return 0;
        long gone = 0; try { foreach (var f in Old().ToArray()) try { var n = f.Length; f.Delete(); gone += n; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return gone;
    }
    public static long ClearBin()
    {
        if (Tweaker.Rehearsal) return 0;
        var had = Bin().Bytes; if (Machine.Sample) { _bin = false; return had; }
        SHEmptyRecycleBinW(0, null, 1 | 2 | 4); return Math.Max(0, had - Bin().Bytes);
    }
    [StructLayout(LayoutKind.Sequential)] private struct BinInfo { public int Size; public long Bytes, Count; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBinW(string? root, ref BinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBinW(nint w, string? root, uint how);
}
