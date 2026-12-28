using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Lastro.Core.Machine;
using Microsoft.Win32;

namespace Lastro.App;

/// <summary>
/// Desinstala um programa quando a pessoa confirma. Quem tira é o desinstalador do próprio programa, o mesmo que o Windows abriria.
/// O Lastro não apaga arquivo nenhum, e só diz que saiu depois de reler a lista do Windows.
/// </summary>
internal static class Uninstaller
{
    public static readonly Dictionary<string, (string Text, string Ink)> State = [];
    /// <summary>Os que saíram agora. Continuam na lista, sem botão, até a pessoa trocar de tela.</summary>
    public static readonly List<InstalledProgram> Gone = [];
    /// <summary>O programa que está saindo. Um por vez.</summary>
    public static string? Busy { get; private set; }
    public static event Action? Changed;
    private static int _turn;

    public static bool Can(InstalledProgram p) => p.Key is not null && (p.Store ? Programs.Package(p.Key) && !Programs.Needed(p.Key) : Programs.Remover(p.Uninstall) is not null);

    public static async Task Run(InstalledProgram p)
    {
        if (Busy is not null || p.Key is not { } key || !Can(p) || Updates.ProgramsRunning || Updates.Running || Updates.Installing is not null) return;
        if (Tweaker.Rehearsal) { State[key] = ("Isto é só um ensaio", "Ink2"); Changed?.Invoke(); return; }
        var turn = ++_turn; Busy = key; State[key] = (p.Store || Programs.Remover(p.Uninstall)!.Value.Msi ? "Desinstalando" : "Siga os passos na janela que abriu", "Ink2"); Changed?.Invoke();
        string? why = null; var again = false;
        try
        {
            if (Machine.Sample) { await Task.Delay(1500); Samples.Have.Remove(p); }
            else if (p.Store) await Package(key);
            else (why, again) = await Classic(p.Uninstall!);
            // Muito desinstalador se copia para outro lugar e fecha: quem diz que acabou é a lista do Windows
            for (var i = 0; i < 6 && why is null && There(p); i++) await Task.Delay(1000);
        }
        finally { Busy = null; }
        if (End(p, again)) return;
        if (why is not null) { State[key] = (why, "Warn"); Changed?.Invoke(); return; }
        // A pessoa pode ainda estar na janela dele. Os outros botões já voltam a funcionar
        Changed?.Invoke();
        for (var i = 0; i < 600 && turn == _turn; i++)
        {
            await Task.Delay(1000); if (End(p, again)) return;
            if (i == 30) { State[key] = ("Ainda está instalado. Se a janela dele continua aberta, termine por lá", "Warn"); Changed?.Invoke(); }
        }
    }
    private static bool End(InstalledProgram p, bool again)
    {
        if (There(p)) return false;
        State[p.Key!] = (again ? "Desinstalado. Termina quando você reiniciar o PC" : "Desinstalado", "Acc"); if (Gone.All(g => g.Key != p.Key)) Gone.Add(p);
        Changed?.Invoke(); return true;
    }

    /// <summary>Sem administrador: quando o desinstalador precisa, é o Windows que pede o Sim, em nome dele.</summary>
    private static async Task<(string? Why, bool Again)> Classic(string command)
    {
        var (file, args, msi) = Programs.Remover(command)!.Value;
        try
        {
            using var x = Process.Start(new ProcessStartInfo(msi ? Path.Combine(Environment.SystemDirectory, "msiexec.exe") : file, args) { UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory }); // nunca a pasta do programa: aberta aqui, o Windows não a deixaria apagar
            if (x is null) return (null, false);
            await x.WaitForExitAsync(); if (!msi) return (null, false);
            return x.ExitCode switch { 0 or 1605 => (null, false), 3010 or 1641 => (null, true), 1602 or 1223 => ("Você cancelou. Continua instalado", false), 1618 => ("O Windows está instalando outra coisa. Tente daqui a pouco", false), _ => ("O Windows não conseguiu desinstalar", false) };
        }
        catch (System.ComponentModel.Win32Exception e) { return (e.NativeErrorCode == 1223 ? "Você não deu o Sim do Windows. Continua instalado" : "O desinstalador dele não abriu", false); }
    }
    private static async Task Package(string full)
    {
        var script = $"$ErrorActionPreference='Stop'; try {{ Remove-AppxPackage -Package '{full}'; exit 0 }} catch {{ exit 1 }}";
        try
        {
            using var x = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true });
            await x!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or TimeoutException) { }
    }

    /// <summary>Se o Windows ainda tem o programa na lista dele.</summary>
    private static bool There(InstalledProgram p)
    {
        if (Machine.Sample) return Samples.Have.Contains(p);
        try
        {
            if (p.Store) { using var k = Registry.CurrentUser.OpenSubKey(Bundled.Repo + @"\" + p.Key); return k is not null; }
            var (hive, view, name) = InstalledPrograms.Place(p.Key!); using var root = RegistryKey.OpenBaseKey(hive, view); using var one = root.OpenSubKey(InstalledPrograms.Key + @"\" + name); return one?.GetValue("DisplayName") is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return true; }
    }
}
