using System.Diagnostics;
using System.Security.Cryptography;
using Lastro.Core.Frames;

namespace Lastro.Sources;

/// <summary>Captura de quadros de um processo. Uma por vez.</summary>
public interface IFrameCapture : IDisposable
{
    /// <summary>Processo medido agora. Nulo se parada.</summary>
    int? Pid { get; }
    /// <summary>Por que não está medindo, em palavras para a pessoa. Nulo se está tudo bem.</summary>
    string? Error { get; }
    void Start(int pid);
    void Stop();
}

/// <summary>
/// Roda o PresentMon da Intel (MIT) como processo filho, só para o processo do jogo, e lê o CSV pela saída padrão.
/// Não toca no jogo: o PresentMon lê os eventos que o Windows já publica no ETW sobre cada apresentação de quadro.
/// Sem rastreio de teclado e mouse. O binário é conferido pela soma antes de cada partida.
/// </summary>
public sealed class PresentMonCapture(string exe, Action<int, Frame> onFrame, Action<string> log) : IFrameCapture
{
    public const string Session = "Lastro-Quadros";
    /// <summary>SHA-256 do PresentMon-2.6.1-x64.exe publicado pela Intel. Arquivo trocado não roda.</summary>
    public const string Sha256 = "809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a";

    private readonly object _lock = new();
    private Process? _p;
    private int? _pid;
    private volatile string? _error;
    private readonly Queue<string> _stderr = new();

    public int? Pid { get { lock (_lock) return _p is { HasExited: false } ? _pid : null; } }
    public string? Error => _error;

    public void Start(int pid)
    {
        lock (_lock)
        {
            if (_pid == pid && _p is { HasExited: false }) return;
            StopLocked();
            if (!File.Exists(exe)) { _error = "O medidor de quadros não está na pasta do Lastro"; return; }
            if (!Matches(exe)) { _error = "O medidor de quadros foi alterado e não vai rodar"; log("PresentMon com soma diferente da esperada: " + exe); return; }
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            foreach (var a in new[] { "--process_id", pid.ToString(System.Globalization.CultureInfo.InvariantCulture), "--output_stdout", "--no_console_stats",
                "--qpc_time_ms", "--no_track_input", "--session_name", Session, "--stop_existing_session" }) info.ArgumentList.Add(a);
            var p = new Process { StartInfo = info, EnableRaisingEvents = true };
            lock (_stderr) _stderr.Clear();
            p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) lock (_stderr) { _stderr.Enqueue(l); if (_stderr.Count > 12) _stderr.Dequeue(); } };
            p.Exited += (_, _) => Exited(p);
            try { p.Start(); }
            catch (Exception e) { _error = "O Windows não deixou abrir o medidor de quadros"; log("PresentMon não abriu: " + e.Message); p.Dispose(); return; }
            try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            p.BeginErrorReadLine();
            (_p, _pid, _error) = (p, pid, null);
            new Thread(() => Read(p, pid)) { Name = "Quadros", IsBackground = true }.Start();
        }
    }

    public void Stop() { lock (_lock) StopLocked(); }

    private void StopLocked()
    {
        if (_p is not { } p) return;
        (_p, _pid) = (null, null);
        try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        p.Dispose();
        // Morto à força, o PresentMon não fecha a sessão do ETW: fecha aqui, pelo nome, que é só nosso
        NetworkTrace.StopOrphan(Session);
    }

    private void Read(Process p, int pid)
    {
        try
        {
            PresentMonCsv? csv = null;
            while (p.StandardOutput.ReadLine() is { } line)
            {
                if (csv is null) { csv = PresentMonCsv.Header(line); continue; }
                if (csv.Parse(line) is { } f && f.Pid == pid) onFrame(pid, f.Frame);
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException or FormatException)
        {
            log("Leitura dos quadros parou: " + e.Message);
        }
    }

    private void Exited(Process p)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_p, p)) return; // parada pedida por nós
            string[] err; lock (_stderr) err = [.. _stderr];
            var code = 0; try { code = p.ExitCode; } catch (InvalidOperationException) { }
            _error = err.Any(l => l.Contains("access denied", StringComparison.OrdinalIgnoreCase)) ? "O Windows não autorizou a medição de quadros para esta conta"
                : code == 0 ? null : $"O medidor de quadros parou (código {code})";
            if (code != 0) log($"PresentMon saiu com código {code}: " + string.Join(" | ", err));
            (_p, _pid) = (null, null);
        }
    }

    private static bool Matches(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(s)) == Sha256;
    }

    public void Dispose() => Stop();
}
