using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Ao abrir o Lastro instalado, passa a vez para telas mais novas da própria pessoa, se houver. Ver <see cref="UiUpdate"/>.</summary>
internal static class Newer
{
    private static string Here => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
#if ENSAIO // só para provar a troca antes de instalar
    private static readonly string Installed = Environment.GetEnvironmentVariable("LASTRO_ENSAIO_INSTALADO")!;
    private const bool Rehearsal = true;
#else
    private static readonly string Installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lastro");
    private const bool Rehearsal = false;
#endif
    /// <summary>Esta janela veio da pasta da pessoa, e não de Arquivos de Programas.</summary>
    public static bool Is => Here.StartsWith(UiUpdate.Home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static string? Ready(bool dev) => dev && !Rehearsal ? null :
        // Elevado, nunca: arquivo que a conta normal escreve não pode rodar como administrador
        !Environment.IsPrivilegedProcess && Here.Equals(Installed, StringComparison.OrdinalIgnoreCase) ? UiUpdate.Pick(UiUpdate.Home, typeof(Newer).Assembly.GetName().Version!) : null;

    public static bool Launch(string folder, string[] args)
    {
        if (!UiUpdate.Begin(folder)) return false;
        var i = new ProcessStartInfo(Path.Combine(folder, UiUpdate.Exe)) { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var a in args) i.ArgumentList.Add(a);
        try { using var p = Process.Start(i); return p is not null; } catch (Win32Exception) { return false; }
    }

    public static void Confirm(MainWindow w)
    {
        if (!Is) return;
        w.ContentRendered += (_, _) =>
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (_, _) => { t.Stop(); UiUpdate.Worked(Here); };
            t.Start();
        };
    }
}
