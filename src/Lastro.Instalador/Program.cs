using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;

namespace Lastro.Instalador;

internal static class Program
{
    // Sem argumento: a janela. --remover: a janela de desinstalar. --silencioso: sem janela, com as mesmas etapas.
    // Com --silencioso, --dono <SID> instala para outra conta e --pelo-aviso passa pelo mesmo pedido de administrador da janela.
    // --atualizar é a janela aberta pelo próprio Lastro: a pessoa já decidiu lá, então começa direto e abre o Lastro no fim.
    // --servir é o lado elevado, chamado só pela própria janela. --capturar tira retratos das páginas, sem instalar nada.
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 3 && args[0] == "--servir")
        {
            // Elevado, só aceita bibliotecas do Windows: a pasta de downloads pode ter qualquer coisa
            SetDefaultDllDirectories(0x800);
            return Order.Read(args.Skip(2).ToArray()) is { } o ? Work.Serve(args[1], o) : 2;
        }
        if (args.Contains("--silencioso"))
        {
            var o = new Order { Remove = args.Contains("--remover"), Owner = WindowsIdentity.GetCurrent().User!.Value, Fans = args.Contains("--ventoinhas"), Driver = args.Contains("--driver"), Erase = args.Contains("--apagar-historico") };
            if (Array.IndexOf(args, "--dono") is > 0 and var d && d + 1 < args.Length) o.Owner = args[d + 1];
            if (Order.Read(o.Words.Split(' ')) is null) return 2;
            var log = Path.Combine(Path.GetTempPath(), "lastro-instalador.txt"); File.WriteAllText(log, "");
            void Say(string l) => File.AppendAllText(log, l + Environment.NewLine);
            return !args.Contains("--pelo-aviso") && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator) ? Work.Run(o, Say) : Ask.Go(o, Say);
        }
        var shots = Array.IndexOf(args, "--capturar");
        var w = new Wizard(args.Contains("--remover"), args.Contains("--atualizar"), shots >= 0 && shots + 1 < args.Length ? args[shots + 1] : null);
        return new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(w);
    }
    [DllImport("kernel32")] private static extern bool SetDefaultDllDirectories(uint flags);
}
