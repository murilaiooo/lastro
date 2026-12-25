using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Machine;
using Microsoft.Win32;

namespace Lastro.App;

/// <summary>Relatório de compatibilidade: junta o que o PC tem, mostra à pessoa e deixa copiar. Nada sai daqui sozinho.</summary>
internal static class Compat
{
    // "- Placa-mãe: ..." e "**Fontes**": o sinal do começo fica, a frase vai no idioma da tela
    private static string One(string line) { var at = line.TakeWhile(c => !char.IsLetter(c)).Count(); var end = line.EndsWith("**", StringComparison.Ordinal) ? 2 : 0; return at >= line.Length ? line : line[..at] + Lang.Show(line[at..^end]) + line[^end..]; }

    public const string Issues = "https://github.com/murilaiooo/lastro/issues/new/choose";

    public static string Text(ThermalLive? h, double? gpuC = null)
    {
        var m = Machine.Read(); var d = Machine.Disks(); bool Driver() { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"); return k is not null; }
        return CompatReport.Write(new(typeof(Compat).Assembly.GetName().Version?.ToString(3) ?? "", Machine.Sample ? "Windows 11" : Windows(), m.Cpu, m.Board?.Maker, m.Board?.Model, m.Board is { } b ? $"{b.BiosVersion} de {DriversHome.BiosDay(b.BiosDate)}" : null,
            [.. m.Gpus.Select(g => (g.Name, g.Driver))], d.Count(x => !x.Sata), d.Count(x => x.Sata), Machine.Sample || Driver(), Machine.Sample || BoardLights.Read() is not null, gpuC), h);
    }
    private static string Windows()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"); var build = Environment.OSVersion.Version.Build;
        return $"Windows {(build >= 22000 ? "11" : "10")} {k?.GetValue("DisplayVersion")}, compilação {build}.{k?.GetValue("UBR")}";
    }

    /// <summary>O texto inteiro à vista, com os dois botões.</summary>
    public static FrameworkElement Part(MainWindow w)
    {
        var box = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 200, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = Lang.Show("Lendo as peças"), Margin = new(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(box, "Relatório de compatibilidade");
        var said = Ui.Text("", 13.5, ink: "Acc"); (said.VerticalAlignment, said.Margin) = (VerticalAlignment.Center, new(12, 0, 0, 0)); AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        var copy = Ui.Button("Copiar", () => { try { Clipboard.SetText(box.Text); said.Text = "Copiado"; } catch (System.Runtime.InteropServices.COMException) { said.Text = "Outro programa está usando a área de transferência. Tente de novo"; } }, "Copiar o relatório de compatibilidade"); copy.IsEnabled = false;
        var open = Ui.Button("Contar no GitHub", () => { try { Process.Start(new ProcessStartInfo(Issues) { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { said.Text = "O navegador não abriu"; } }, "Abrir a página do projeto no navegador"); open.Margin = new(8, 0, 0, 0);
        async void Fill()
        {
            var heat = w.Cool; var gpu = w.Fresh?.GpuC; try { box.Text = await Task.Run(() => string.Join("\n", Text(heat, gpu).Split('\n').Select(One))); copy.IsEnabled = true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { box.Text = "Não deu para ler as peças deste PC."; }
        }
        Fill();
        var row = Ui.Across(copy, open, said); row.Margin = new(0, 12, 0, 0);
        return Ui.Stack(Ui.Text("O Lastro foi feito em um PC só. Conte como ele se saiu no seu: funcionou, faltou ou deu errado. Leia o texto abaixo, copie e cole na página do projeto. Nada é enviado sozinho, e não vão nomes, pastas, números de série nem programas.", 13.5, ink: "Ink2", wrap: true), box, row);
    }
}
