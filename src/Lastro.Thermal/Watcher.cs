using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Lastro.Core.Thermal;
using Microsoft.Win32.SafeHandles;

namespace Lastro.Thermal;

/// <summary>O que sobrevive a queda: o que estava emprestado, em quais conectores já girou algo e como a placa deixou cada canal emprestado.</summary>
internal sealed class Notes(string folder)
{
    private string Path_ => Path.Combine(folder, "ventoinhas.txt");
    public (Held Held, byte Seen, string Undo) Read()
    {
        try
        {
            var l = File.ReadAllLines(Path_);
            return (l.Length > 0 ? Held.Parse(l[0]) ?? new(0xFF, 0xFF) : default, l.Length > 1 && byte.TryParse(l[1], System.Globalization.NumberStyles.HexNumber, null, out var s) ? s : (byte)0, l.Length > 2 ? l[2] : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (default, 0, ""); }
    }
    /// <summary>Vai ao disco antes de o comando valer. Só escreve quando muda.</summary>
    public void Write(Held held, byte seen, string undo = "")
    {
        using var f = new FileStream(Path_, FileMode.Create, FileAccess.Write, FileShare.Read, 64, FileOptions.WriteThrough);
        f.Write(System.Text.Encoding.ASCII.GetBytes($"{held.Text}\r\n{seen:X2}\r\n{(undo.Length > 0 ? undo + "\r\n" : "")}"));
        f.Flush(true);
    }
}

/// <summary>
/// O lado de quem comanda. Sobe um segundo processo antes do primeiro comando e manda a ele, a cada volta, quais canais estão emprestados.
/// Se este processo morrer ou travar, o outro devolve tudo à placa.
/// </summary>
internal sealed unsafe partial class WatcherLink : IDisposable
{
    private readonly AnonymousPipeServerStream _out, _in;
    private readonly SafeProcessHandle _process;
    private Held _last; private long _sent;
    /// <summary>O vigia ficou no mesmo grupo de processos do agendador: "Finalizar tarefa" levaria os dois juntos.</summary>
    public bool Shared { get; }

    private WatcherLink(AnonymousPipeServerStream o, AnonymousPipeServerStream i, SafeProcessHandle p, bool shared) => (_out, _in, _process, Shared) = (o, i, p, shared);

    public static WatcherLink Start(string arguments)
    {
        var o = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var i = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        try
        {
            var exe = Environment.ProcessPath!;
            var line = $"\"{exe}\" --vigia {o.GetClientHandleAsString()} {i.GetClientHandleAsString()} {Environment.ProcessId} {arguments}";
            var shared = false;
            // DETACHED_PROCESS e, se o agendador deixar, fora do grupo dele
            if (!Launch(exe, line, 0x01000008, out var p))
            {
                shared = true;
                if (!Launch(exe, line, 0x00000008, out p)) throw new Win32Exception(Marshal.GetLastPInvokeError(), "O vigia não abriu");
            }
            o.DisposeLocalCopyOfClientHandle(); i.DisposeLocalCopyOfClientHandle();
            var link = new WatcherLink(o, i, p, shared);
            // Só responde depois de abrir o driver e ler o chip por conta própria
            var ready = new byte[1];
            var read = Task.Run(() => i.Read(ready, 0, 1));
            if (!read.Wait(5000) || read.Result != 1 || ready[0] != (byte)'P') { link.Kill(); link.Dispose(); throw new InvalidOperationException("O vigia não conseguiu abrir a placa"); }
            return link;
        }
        catch { o.Dispose(); i.Dispose(); throw; }
    }

    private static bool Launch(string exe, string line, uint flags, out SafeProcessHandle process)
    {
        var si = new StartupInfo { Size = (uint)sizeof(StartupInfo) };
        var text = (line + '\0').ToCharArray();
        fixed (char* p = text)
        {
            var ok = CreateProcessW(exe, p, 0, 0, true, flags, 0, Path.GetDirectoryName(exe)!, ref si, out var pi);
            process = new(ok ? pi.Process : 0, true);
            if (ok) CloseHandle(pi.Thread);
            return ok;
        }
    }

    public bool Alive => WaitForSingleObject(_process, 0) == 0x102;
    private void Kill() => TerminateProcess(_process, 9);

    /// <returns>Falso quando o vigia não está mais lá. Quem comanda precisa devolver tudo.</returns>
    public bool Beat(Held held, long now)
    {
        if (!Alive) return false;
        if (held == _last && now - _sent < 900) return true;
        try { _out.Write(System.Text.Encoding.ASCII.GetBytes(held.Text)); _out.Flush(); (_last, _sent) = (held, now); return true; }
        catch (IOException) { return false; }
    }
    /// <summary>Fechar com nada emprestado faz o vigia sair. Fechar com algo emprestado faz ele devolver.</summary>
    public void Dispose() { _out.Dispose(); _in.Dispose(); _process.Dispose(); }

    [StructLayout(LayoutKind.Sequential)] private struct StartupInfo { public uint Size; public nint R, Desktop, Title; public uint X, Y, W, H, Cx, Cy, Fill, Flags; public ushort Show, N; public nint R2, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public nint Process, Thread; public uint Pid, Tid; }
    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(string app, char* line, nint pa, nint ta, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags, nint env, string dir, ref StartupInfo si, out ProcessInformation pi);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);
    [LibraryImport("kernel32")] private static partial uint WaitForSingleObject(SafeProcessHandle h, uint ms);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TerminateProcess(SafeProcessHandle h, uint code);
}

/// <summary>
/// O processo vigia. Não lê sensor, não fala com o serviço e não escreve velocidade: só sabe devolver.
/// Fica parado esperando o próximo sinal. Se ele não vier, encerra o componente travado e limpa os canais.
/// </summary>
internal static partial class Watcher
{
    [LibraryImport("kernel32")] private static partial void QueryUnbiasedInterruptTime(out ulong t);
    /// <summary>Sem contar o tempo suspenso: acordar o PC não é silêncio.</summary>
    private static long Ms() { QueryUnbiasedInterruptTime(out var t); return (long)(t / 10_000); }

    public static int Run(string[] a, string folder, Action<string> log)
    {
        if (a.Length < 4 || !int.TryParse(a[3], out var pid)) return 5;
        using var input = new AnonymousPipeClientStream(PipeDirection.In, a[1]);
        using var output = new AnonymousPipeClientStream(PipeDirection.Out, a[2]);
        using var parent = Process.GetProcessById(pid);
        _ = parent.SafeHandle; // guarda o processo certo mesmo que o número seja reaproveitado
        if (parent.ProcessName != Process.GetCurrentProcess().ProcessName) return 5;

        // Aberto desde já: na hora do resgate não depende de abrir nada novo. Sem chip conhecido só há ventoinhas da placa de vídeo para devolver
        HardwareBoard.Opened? open = null;
        try { open = HardwareBoard.OpenChip(); } catch (NotSupportedException) { }
        using var bus = open; var chip = open?.Chip;
        chip?.Read();
        output.Write("P"u8); output.Flush();

        var rule = new WatchRule(Ms()); var closed = false; var gate = new Lock();
        using var beat = new AutoResetEvent(false);
        new Thread(() =>
        {
            var b = new byte[4];
            try
            {
                while (true)
                {
                    input.ReadExactly(b);
                    if (Held.Parse(System.Text.Encoding.ASCII.GetString(b)) is not { } held) break;
                    lock (gate) rule.Beat(held, Ms());
                    beat.Set();
                }
            }
            catch (Exception e) when (e is IOException or EndOfStreamException or ObjectDisposedException) { }
            Volatile.Write(ref closed, true); beat.Set();
        }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();

        while (true)
        {
            beat.WaitOne(1000);
            WatchVerdict v; Held held;
            lock (gate) (v, held) = (rule.Decide(Ms(), Volatile.Read(ref closed) || parent.HasExited), rule.Held);
            if (v == WatchVerdict.Leave) return 0;
            if (v == WatchVerdict.Rescue) return Rescue(chip, held, parent, folder, log);
        }
    }

    private static int Rescue(IBoardChip? chip, Held held, Process parent, string folder, Action<string> log)
    {
        var began = Ms();
        // Travado, mas vivo: se voltasse depois da devolução, escreveria de novo
        if (!parent.WaitForExit(300))
        {
            log("O componente de sensores parou de responder com ventoinhas emprestadas. Encerrando");
            try { parent.Kill(); parent.WaitForExit(2000); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { log("Encerrar: " + e.Message); }
        }
        var left = held;
        // Quem comandava anotou como cada canal estava antes de mexer nele
        var note = new Notes(folder); if (chip is not null) HardwareBoard.Restore(chip, note.Read().Undo);
        for (var i = 0; i < 120 && !left.None; i++)
        {
            if (i > 0) Thread.Sleep(500);
            if (left.Board != 0) try { if (chip is null || chip.Release(left.Board)) left = left with { Board = 0 }; } catch (Exception e) { if (i == 0) log(e.Message); } // qualquer erro: tentar de novo é tudo o que resta
            if (left.Gpu != 0)
                try
                {
                    using var gpu = new GpuFans();
                    for (var f = 0; f < 8; f++) if ((left.Gpu >> f & 1) != 0 && (f >= gpu.Fans.Length || gpu.Release(f))) left = left with { Gpu = (byte)(left.Gpu & ~(1 << f)) };
                }
                catch (Exception e) { if (i == 0) log(e.Message); }
        }
        log(left.None ? $"O vigia devolveu as ventoinhas ({held.Text}) ao firmware em {Ms() - began} ms" : $"O vigia não conseguiu devolver tudo. Faltou {left.Text}");
        try { var was = note.Read(); note.Write(left, was.Seen, left.None ? "" : was.Undo); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log("Anotação: " + e.Message); }
        return left.None ? 0 : 1;
    }
}
