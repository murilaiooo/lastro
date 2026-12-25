using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Lastro.Instalador;

/// <summary>O que a pessoa escolheu. Vira argumento do trabalhador elevado, e nada além destas palavras é aceito lá.</summary>
internal sealed class Order
{
    public bool Remove, Fans, Driver, Erase; public string Owner = "";
    public string Words => string.Join(" ", new[] { Remove ? "remover" : "instalar", Owner, Fans ? "ventoinhas" : "", Driver ? "driver" : "", Erase ? "apagar" : "" }.Where(x => x.Length > 0));
    public static Order? Read(string[] w)
    {
        if (w.Length < 2 || w[0] is not ("instalar" or "remover") || !Regex.IsMatch(w[1], @"^S-1-(5-21|12-1)-[0-9-]{5,150}$")) return null;
        if (w.Skip(2).Any(x => x is not ("ventoinhas" or "driver" or "apagar"))) return null;
        return new Order { Remove = w[0] == "remover", Owner = w[1], Fans = w.Contains("ventoinhas"), Driver = w.Contains("driver"), Erase = w.Contains("apagar") };
    }
}

/// <summary>A parte que mexe no PC. Roda elevada, sem janela, e só executa os roteiros que vieram dentro do instalador.</summary>
internal static class Work
{
    public static string Programs => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static string Installed => Path.Combine(Programs, "Lastro");
    public static bool HasPackage => Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("pacote.zip");
    public static string Me => Process.GetCurrentProcess().MainModule!.FileName;

    /// <summary>Lado elevado: liga no cano que a janela abriu e conta o andamento.</summary>
    public static int Serve(string pipe, Order order)
    {
        if (!Regex.IsMatch(pipe, "^lastro-instalador-[0-9a-f]{32}$")) return 2;
        using var p = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
        p.Connect(15000);
        using var w = new StreamWriter(p, new UTF8Encoding(false)) { AutoFlush = true };
        // A janela pode ter sido fechada à força: o trabalho termina mesmo assim, para não deixar o PC no meio
        var code = Run(order, l => { try { w.WriteLine(l); } catch (IOException) { } });
        try { w.WriteLine("@fim|" + code); p.WaitForPipeDrain(); } catch (IOException) { }
        return code;
    }

    /// <summary>Uma instalação por vez neste PC. Duas ao mesmo tempo mexeriam nas mesmas pastas e no mesmo serviço.</summary>
    public static int Run(Order o, Action<string> say)
    {
        using var one = new Mutex(false, @"Global\Lastro.Instalacao"); var mine = false;
        try
        {
            try { mine = one.WaitOne(0); } catch (AbandonedMutexException) { mine = true; }
            if (!mine) { var why = "Já há uma instalação em andamento."; say("@erro|" + why); return 1; }
            return Alone(o, say);
        }
        finally { if (mine) one.ReleaseMutex(); }
    }

    private static int Alone(Order o, Action<string> say)
    {
        string? folder = null;
        try
        {
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException("Sem permissão de administrador.");
            folder = Path.Combine(Programs, $"Lastro.preparo-{DateTime.Now:yyyyMMdd-HHmmss}-pacote");
            if (Directory.Exists(folder)) throw new IOException("Já há uma instalação em andamento.");
            // Nasce fechada: conta comum não escreve onde o administrador vai executar
            var acl = new DirectorySecurity(); acl.SetSecurityDescriptorSddlForm("O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)");
            Directory.CreateDirectory(folder, acl);
            Leftovers(folder);
            string script; var more = new List<string>();
            if (o.Remove)
            {
                var from = Path.Combine(Installed, "instalador");
                foreach (var f in new[] { "comum.ps1", "remover.ps1" }) File.Copy(Path.Combine(from, f), Path.Combine(folder, f));
                // Um programa aberto não pode ser apagado, mas pode mudar de lugar: assim a pasta dele sai inteira
                var mine = Path.Combine(from, "Lastro.Instalador.exe"); if (File.Exists(mine)) File.Move(mine, Path.Combine(folder, "Lastro.Instalador.exe"));
                script = "remover.ps1"; if (o.Erase) more.Add("-ApagarHistorico");
            }
            else
            {
                say("@passo|1|Abrindo o pacote");
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("pacote.zip") ?? throw new InvalidOperationException("Este arquivo só desinstala. Baixe o instalador completo."))
                using (var z = new ZipArchive(s, ZipArchiveMode.Read))
                    foreach (var e in z.Entries)
                    {
                        var to = Path.GetFullPath(Path.Combine(folder, e.FullName));
                        if (!to.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Caminho inválido no pacote.");
                        if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(to); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        using var a = e.Open(); using var b = new FileStream(to, FileMode.CreateNew); a.CopyTo(b);
                    }
                Allowed(folder);
                script = "instalar.ps1"; more.Add(o.Fans ? "-Ventoinhas" : "-SoLeitura"); if (o.Driver) more.Add("-PawnIO");
            }
            return Script(Path.Combine(folder, script), o.Owner, more, say);
        }
        catch (Exception e) { say("@erro|" + e.Message); return 1; }
        finally { if (folder is not null) Clean(folder, o.Remove); }
    }

    /// <summary>
    /// Pergunta ao Windows, antes de mexer em qualquer coisa, se ele aceita abrir os programas do Lastro. O Controle Inteligente de Aplicativos
    /// barra arquivo por arquivo: o serviço chega a abrir e cai na primeira biblioteca recusada. Só carrega e solta, sem executar nada.
    /// </summary>
    private static void Allowed(string folder)
    {
        foreach (var part in new[] { "app", "sensores" })
            foreach (var f in Directory.GetFiles(Path.Combine(folder, part)).Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(Lastro.*|e_sqlite3)\.(dll|exe)$", RegexOptions.IgnoreCase)))
            {
                var h = LoadLibraryExW(f, IntPtr.Zero, 1); var code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (h != IntPtr.Zero) { FreeLibrary(h); continue; }
                if (Refused(code) is { } why) throw new InvalidOperationException(why);
            }
    }
    /// <returns>Nulo quando o motivo não é uma proteção do Windows: aí a instalação segue e quem decide é ela.</returns>
    internal static string? Refused(int code) => code switch
    {
        >= 4550 and <= 4559 => "O Windows deste PC só abre programas com assinatura digital reconhecida, e o Lastro ainda não tem uma. Nada foi instalado e nada mudou. Não desligue a proteção por causa do Lastro.",
        225 or 226 => "O antivírus deste PC recusou um arquivo do Lastro. Nada foi instalado e nada mudou.",
        _ => null,
    };
    [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryExW(string file, IntPtr none, uint flags);
    [System.Runtime.InteropServices.DllImport("kernel32")] private static extern bool FreeLibrary(IntPtr h);

    /// <summary>Se a luz caiu no meio de uma instalação, a pasta de passagem dela ficou. Uma hora de idade separa a sobra de uma instalação aberta agora.</summary>
    private static void Leftovers(string mine)
    {
        try
        {
            foreach (var d in new DirectoryInfo(Programs).GetDirectories("Lastro.preparo-*-pacote"))
                if (Regex.IsMatch(d.Name, @"^Lastro\.preparo-\d{8}-\d{6}-pacote$") && !d.FullName.Equals(mine, StringComparison.OrdinalIgnoreCase) && DateTime.UtcNow - d.CreationTimeUtc > TimeSpan.FromHours(1) && !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    try { d.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* fica para a próxima */ }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* limpar não pode impedir de instalar */ }
    }

    private static int Script(string file, string owner, List<string> more, Action<string> say)
    {
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var i = new ProcessStartInfo(shell, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\" -Elevado -Tela -Dono {owner} {string.Join(" ", more)}")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Environment.SystemDirectory };
        using var p = Process.Start(i)!; var wrong = false;
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) say("@nota|" + e.Data); };
        p.BeginErrorReadLine();
        while (p.StandardOutput.ReadLine() is { } l) { if (l.StartsWith("@erro|")) wrong = true; if (l.Trim().Length > 0) say(l.StartsWith("@") ? l : "@nota|" + l.Trim()); }
        p.WaitForExit();
        if (p.ExitCode != 0 && !wrong) say($"@erro|O Windows não deixou o roteiro de instalação rodar (código {p.ExitCode}). Em PC de empresa ou escola, a política pode impedir.");
        return p.ExitCode;
    }

    /// <summary>A pasta de passagem sai daqui. Na desinstalação ela guarda este mesmo programa, ainda aberto: um comando do Windows espera e apaga.</summary>
    private static void Clean(string folder, bool later)
    {
        if (!later) { for (var i = 0; i < 5; i++) try { Directory.Delete(folder, true); return; } catch (DirectoryNotFoundException) { return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(600); } return; }
        var c = $"for($i=0;$i -lt 300;$i++){{try{{Remove-Item -LiteralPath '{folder.Replace("'", "''")}' -Recurse -Force -ErrorAction Stop;break}}catch{{Start-Sleep 2}}}}";
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(c)))
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { /* sobra uma pasta fechada, só com este programa */ }
    }
}

/// <summary>Lado da janela: pede o administrador uma vez e escuta o andamento.</summary>
internal static class Ask
{
    /// <returns>0 deu certo; -1 a pessoa não aceitou o aviso do Windows; outro número, falhou.</returns>
    public static int Go(Order o, Action<string> say)
    {
        var name = "lastro-instalador-" + Guid.NewGuid().ToString("N");
        var acl = new PipeSecurity(); using var me = WindowsIdentity.GetCurrent();
        acl.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        // Conta comum: quem aceita o aviso é outra pessoa, com a conta de administrador dela
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        using var p = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, acl);
        Process? w;
        try { w = Process.Start(new ProcessStartInfo(Work.Me, $"--servir {name} {o.Words}") { UseShellExecute = true, Verb = "runas" }); }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return -1; }
        if (w is null) { say("@erro|O Windows não abriu a instalação."); return 1; }
        using (w)
        {
            var link = p.BeginWaitForConnection(null, null);
            while (!link.AsyncWaitHandle.WaitOne(300)) if (Gone(w)) { say("@erro|A instalação fechou antes de começar. Um antivírus pode ter impedido."); return 1; }
            p.EndWaitForConnection(link);
            using var r = new StreamReader(p, Encoding.UTF8); int? code = null;
            while (r.ReadLine() is { } l) if (l.StartsWith("@fim|")) code = int.TryParse(l.Substring(5), out var c) ? c : 1; else say(l);
            if (code is null) say("@erro|A instalação parou no meio. Abra o instalador de novo para completar.");
            return code ?? 1;
        }
    }
    private static bool Gone(Process p) { try { return p.HasExited; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; } }
}
