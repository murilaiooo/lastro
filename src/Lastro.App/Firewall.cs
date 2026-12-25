using System.Diagnostics;
using System.IO;
using System.Text;

namespace Lastro.App;

internal sealed record Blocked(string Path);

/// <summary>
/// Bloqueio de internet pelo Firewall do Windows. Cada regra fica no grupo "Lastro", à vista no próprio Windows, e continua valendo com o Lastro fechado.
/// Ler não pede administrador; criar e tirar pedem o Sim. Regra de outro programa nunca é tocada.
/// </summary>
internal static class Firewall
{
    public const string Group = "Lastro";
    private static readonly List<Blocked> Pretend = [new(Lastro.Contracts.Lang.English ? @"C:\Example\example-game.exe" : @"C:\Exemplo\jogo-exemplo.exe")];

    public static List<Blocked>? Read()
    {
        if (Machine.Sample) return [.. Pretend];
        try
        {
            dynamic p = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!; var l = new List<Blocked>();
            foreach (dynamic r in p.Rules)
            {
                if ((string?)r.Grouping != Group || !(bool)r.Enabled || (int)r.Action != 0) continue;
                var a = (string?)r.ApplicationName; if (a is { Length: > 0 }) l.Add(new(Environment.ExpandEnvironmentVariables(a)));
            }
            return [.. l.DistinctBy(x => x.Path.ToLowerInvariant())];
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>O Windows, o antivírus e o próprio Lastro ficam de fora: sem eles o PC perde proteção ou atualização.</summary>
    public static bool Allowed(string path) => Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\", StringComparison.OrdinalIgnoreCase) && !path.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(path).StartsWith("Lastro", StringComparison.OrdinalIgnoreCase);

    public static async Task<string?> Change(string path, bool block)
    {
        if (block && !Allowed(path)) return "Este programa não pode ser bloqueado por aqui";
        if (Machine.Sample) { Pretend.RemoveAll(x => x.Path == path); if (block) Pretend.Add(new(path)); return null; }
        // O caminho vai codificado: nada nele vira comando
        var script = $$"""
            $ErrorActionPreference='Stop'
            try {
              $p=[Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('{{Convert.ToBase64String(Encoding.Unicode.GetBytes(path))}}'))
              Get-NetFirewallRule -Group '{{Group}}' -ErrorAction SilentlyContinue | Where-Object { ($_ | Get-NetFirewallApplicationFilter).Program -eq $p } | Remove-NetFirewallRule
              if ({{(block ? "$true" : "$false")}}) { foreach ($d in 'Outbound','Inbound') { New-NetFirewallRule -DisplayName ('Lastro: ' + [IO.Path]::GetFileName($p)) -Group '{{Group}}' -Program $p -Direction $d -Action Block -Profile Any | Out-Null } }
              exit 0
            } catch { exit 1 }
            """;
        try
        {
            using var x = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            await x!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        }
        catch (System.ComponentModel.Win32Exception) { return "Cancelado. Nada mudou"; }
        catch (TimeoutException) { return "O Windows não respondeu"; }
        return (await Task.Run(Read))?.Any(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) == block ? null : "O Firewall do Windows não aceitou a mudança";
    }
}
