using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lastro.Core.Machine;
using Microsoft.Win32;

namespace Lastro.App;

/// <summary>O que está instalado, lido do próprio Windows, sem internet e sem administrador. Nada disto é guardado nem sai do PC.</summary>
internal static class InstalledPrograms
{
    internal const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private static readonly (string Mark, RegistryHive Hive, RegistryView View)[] Places = [("pc64:", RegistryHive.LocalMachine, RegistryView.Registry64), ("pc32:", RegistryHive.LocalMachine, RegistryView.Registry32), ("conta:", RegistryHive.CurrentUser, RegistryView.Registry64)];
    internal static (RegistryHive Hive, RegistryView View, string Name) Place(string key) { var p = Places.First(x => key.StartsWith(x.Mark, StringComparison.Ordinal)); return (p.Hive, p.View, key[p.Mark.Length..]); }
    public static List<InstalledProgram> List()
    {
        if (Machine.Sample) return [.. Samples.Have];
        var l = new List<InstalledProgram>(); var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var (mark, hive, view) in Places)
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view); using var all = root.OpenSubKey(Key);
                foreach (var n in all?.GetSubKeyNames() ?? [])
                {
                    using var k = all!.OpenSubKey(n);
                    // Os mesmos que o Windows esconde da lista dele: partes de outro programa e correções
                    if (k?.GetValue("DisplayName") is not string name || k.GetValue("SystemComponent") is 1 || k.GetValue("ParentKeyName") is string { Length: > 0 }) continue;
                    l.Add(new(name.Trim(), (k.GetValue("Publisher") as string ?? "").Trim(), (k.GetValue("DisplayVersion") as string)?.Trim() is { Length: > 0 } v ? v : null, Programs.Day(k.GetValue("InstallDate") as string, today), false, Programs.IconFile(k.GetValue("DisplayIcon") as string),
                        k.GetValue("EstimatedSize") is int and not 0 and var kb ? unchecked((uint)kb) * 1024L : null, k.GetValue("InstallLocation") as string, k.GetValue("NoRemove") is 1 ? null : k.GetValue("UninstallString") as string, mark + n));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        l.AddRange(Store());
        return l;
    }

    /// <summary>Aplicativos da Microsoft Store, pela pasta de aplicativos do Windows. Os que são parte do sistema ficam de fora.</summary>
    private static List<InstalledProgram> Store()
    {
        var l = new List<InstalledProgram>();
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            foreach (var x in shell.NameSpace("shell:AppsFolder").Items())
            {
                string path = x.Path; if (path.Split('!')[0] is not { } family || !path.Contains('!') || family.Contains('\\') || family.LastIndexOf('_') is not > 0 || family.EndsWith("_cw5n1h2txyewy", StringComparison.OrdinalIgnoreCase)) continue;
                var full = x.ExtendedProperty("System.AppUserModel.PackageFullName") as string;
                l.Add(new((string)x.Name, "Microsoft Store", Programs.PackageVersion(full), null, true, @"shell:AppsFolder\" + path, null, x.ExtendedProperty("System.AppUserModel.PackageInstallPath") as string, null, full));
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return l;
    }

    private static readonly Dictionary<string, long?> Measured = [];
    /// <summary>Mede a pasta de quem não informou o tamanho. Só soma o tamanho dos arquivos, sem abrir nenhum, e não segue atalhos para outras pastas.</summary>
    public static List<InstalledProgram> Measure(List<InstalledProgram> all)
    {
        if (Machine.Sample) return all;
        string[] system = [.. new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments }.Select(Environment.GetFolderPath)];
        var was = Thread.CurrentThread.Priority; Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try { return [.. all.Select(p => p.Size is null && Programs.Measurable(p, all, system) is { } f ? p with { Size = Weigh(f) } : p)]; }
        finally { Thread.CurrentThread.Priority = was; }
    }
    private static long? Weigh(string folder)
    {
        lock (Measured) if (Measured.TryGetValue(folder, out var had)) return had;
        long? n = null;
        try
        {
            var d = new DirectoryInfo(folder);
            if (d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint) && new DriveInfo(folder[..3]).DriveType == DriveType.Fixed)
                n = d.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(x => { try { return x.Length; } catch (IOException) { return 0; } });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        lock (Measured) return Measured[folder] = n is 0 ? null : n;
    }

    /// <summary>O desenho do programa, do mesmo jeito que o Windows mostra. Nulo quando não há.</summary>
    public static ImageSource? Icon(string? from)
    {
        if (from is null || !from.StartsWith("shell:", StringComparison.Ordinal) && !File.Exists(from)) return null;
        nint bmp = 0;
        try
        {
            var id = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(from, 0, ref id, out var item) != 0) return null;
            try { if (item.GetImage(new() { W = 48, H = 48 }, 0x4, out bmp) != 0) return null; } finally { Marshal.ReleaseComObject(item); } // 0x4: só o ícone, nunca a miniatura
            var s = Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return s;
        }
        catch (Exception e) when (e is COMException or IOException or ArgumentException) { return null; }
        finally { if (bmp != 0) DeleteObject(bmp); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Size2 { public int W, H; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(Size2 size, int flags, out nint bitmap); }
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, nint bind, ref Guid id, out IShellItemImageFactory item);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint o);
}
