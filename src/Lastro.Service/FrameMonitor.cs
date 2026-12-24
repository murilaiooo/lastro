using System.Diagnostics;
using Lastro.Contracts;
using Lastro.Core.Frames;
using Frame = Lastro.Core.Frames.Frame;
using Lastro.Sources;

namespace Lastro.Service;

/// <summary>
/// Liga a medição de quadros quando um jogo vem para a frente e desliga 30 s depois que ele sai.
/// Fora de jogo não roda nada. Os quadros chegam pela linha do PresentMon; o gravador leva um minuto fechado por vez.
/// </summary>
public sealed class FrameMonitor : IDisposable
{
    /// <summary>Alt+Tab curto não reinicia a medição.</summary>
    public const long GraceMs = 30_000;
    public static string Exe => Path.Combine(AppContext.BaseDirectory, "presentmon", "PresentMon-2.6.1-x64.exe");

    private readonly object _lock = new();
    private readonly IFrameCapture _capture;
    private FrameWindow _window = new();
    private readonly FrameMinuteBuilder _minute = new();
    private int? _pid;
    private long _appId, _minuteUtc, _lastGameMs;
    private string? _name, _mode;
    private double? _last;
    private BenchRun? _bench;
    private readonly Queue<BenchRun> _benchDone = new();
    private long _nowMs, _nowUtc;

    public FrameMonitor(Func<Action<int, Frame>, IFrameCapture> capture)
    {
        _capture = capture(OnFrame);
    }

    public static FrameMonitor Installed(Action<string> log)
    {
        // Sobra de uma queda do serviço: o PresentMon da nossa pasta, e só ele
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
            try { if (string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) p.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            finally { p.Dispose(); }
        NetworkTrace.StopOrphan(PresentMonCapture.Session);
        return new(f => new PresentMonCapture(Exe, f, log));
    }

    private void OnFrame(int pid, Frame f)
    {
        lock (_lock)
        {
            if (pid != _pid) return;
            _window.Add(f); _minute.Add(f); _bench?.Add(f);
            (_last, _mode) = (f.FrameMs, f.PresentMode ?? _mode);
        }
    }

    /// <summary>Uma volta do gravador, fora da transação. Devolve os minutos fechados, para gravar.</summary>
    /// <param name="game">Processo e aplicativo na frente, se for jogo.</param>
    public List<FrameMinute> Step((int Pid, long AppId, string Name)? game, long ms, long utcMs)
    {
        var done = new List<FrameMinute>(1);
        lock (_lock)
        {
            (_nowMs, _nowUtc) = (ms, utcMs);
            if (_bench is { } b && (b.Due(ms) || game?.Pid != b.Pid && ms - _lastGameMs > GraceMs)) EndBench();
            var minute = utcMs - utcMs % 60_000;
            if (_pid is not null && minute != _minuteUtc) { Close(done); _minuteUtc = minute; }
            if (game is { } g)
            {
                _lastGameMs = ms;
                if (g.Pid != _pid)
                {
                    if (_bench is not null) EndBench();
                    if (_pid is not null) Close(done);
                    (_pid, _appId, _name, _minuteUtc, _window, _last, _mode) = (g.Pid, g.AppId, g.Name, minute, new(), null, null);
                    _minute.Reset();
                    _capture.Start(g.Pid);
                }
            }
            else if (_pid is not null && ms - _lastGameMs > GraceMs)
            {
                Close(done);
                _capture.Stop();
                _pid = null;
            }
        }
        return done;
    }

    // Benchmark ------------------------------------------------------------------------------------
    /// <summary>O atalho: começa se não há medição, para se há. Só com jogo sendo medido.</summary>
    public BenchReply ToggleBench(int seconds)
    {
        lock (_lock)
        {
            if (_bench is not null) { var n = _bench.Count; EndBench(); return new(false, n > 0, n > 0 ? "Medição salva" : "Medição parada sem quadros"); }
            if (_pid is not { } pid || _capture.Pid is null) return new(false, false, "Nenhum jogo sendo medido agora");
            _bench = new(_appId, _name ?? "jogo", pid, _nowMs, _nowUtc, Math.Clamp(seconds, 0, BenchRun.MaxSeconds));
            return new(true, false, seconds > 0 ? $"Medindo {_name} por {seconds} s" : $"Medindo {_name}. Ctrl+Shift+F11 para parar");
        }
    }

    private void EndBench() { if (_bench is { Count: > 0 } b) _benchDone.Enqueue(b); _bench = null; }

    /// <summary>Medição que acabou, para o gravador guardar. Nula se nenhuma.</summary>
    public BenchRun? TakeBench() { lock (_lock) return _benchDone.Count > 0 ? _benchDone.Dequeue() : null; }

    public bool Benching { get { lock (_lock) return _bench is not null; } }

    private void Close(List<FrameMinute> done) { if (_minute.Take(_appId, _minuteUtc) is { } m) done.Add(m); }

    public FramesLive Live(bool graph)
    {
        lock (_lock)
        {
            var on = _pid is not null && _capture.Pid is not null;
            var g = on && graph ? _window.Graph() : [];
            var low = on ? _window.Low1Fps : null;
            return new(on, _pid is null ? null : _appId, _name, on ? _window.Fps : null, on ? low : null, on ? _last : null, g, _mode, _capture.Error, _pid, _bench is { } b ? _nowMs - b.StartMs : null, _bench?.LimitS);
        }
    }

    /// <summary>Linha de "Fontes" na tela do Lastro.</summary>
    public SourceState Source()
    {
        lock (_lock)
        {
            var error = _capture.Error;
            return new("Quadros dos jogos", error is null, error ?? (_pid is not null && _capture.Pid is not null ? "Medindo " + _name : "Esperando um jogo"));
        }
    }

    public void Dispose() => _capture.Dispose();
}
