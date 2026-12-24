using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;

namespace Lastro.App;

internal enum WindowAction { Show, Minimize, Close }
internal sealed record WindowRequest(WindowAction Kind, string? Page = null, long? Incident = null);

/// <summary>Apenas comandos de janela, isolados do pipe do gravador e limitados ao dono da sessão.</summary>
internal sealed class WindowActivation : IDisposable
{
    private readonly string _name;
    private readonly Mutex _one;
    private readonly CancellationTokenSource _close = new();
    public bool First { get; }

    public WindowActivation(bool dev)
    {
        using var user = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        _name = $"Lastro.Tela.{user.User?.Value ?? "local"}.{process.SessionId}.{(dev ? "dev" : "app")}";
        _one = new(false, @"Local\Lastro.Janela." + _name);
        try { First = _one.WaitOne(0); }
        catch (AbandonedMutexException) { First = true; }
    }

    public static bool TryParse(string[] args, out WindowRequest request)
    {
        request = new(WindowAction.Show);
        var actions = args.Where(a => a is "--abrir" or "--minimizar" or "--fechar-ui").ToArray();
        if (actions.Length > 1) return false;
        var action = actions.FirstOrDefault() switch { "--minimizar" => WindowAction.Minimize, "--fechar-ui" => WindowAction.Close, _ => WindowAction.Show };
        var page = Array.IndexOf(args, "--tela");
        var incident = Array.IndexOf(args, "--ocorrencia");
        if (action != WindowAction.Show && (page >= 0 || incident >= 0 || args.Contains("--captura"))) return false;
        if (page >= 0 && (page + 1 >= args.Length || !MainWindow.PageNames.Contains(args[page + 1]))) return false;
        long id = 0;
        if (incident >= 0 && (incident + 1 >= args.Length || !long.TryParse(args[incident + 1], NumberStyles.None, CultureInfo.InvariantCulture, out id) || id <= 0)) return false;
        request = new(action, page < 0 ? null : args[page + 1], id > 0 ? id : null);
        return true;
    }

    public int Send(WindowRequest request)
    {
        try { return SendAsync(request).GetAwaiter().GetResult() ? 0 : 2; }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException) { return 3; }
    }

    private async Task<bool> SendAsync(WindowRequest request)
    {
        using var until = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(2000, until.Token).ConfigureAwait(false);
        var body = JsonSerializer.SerializeToUtf8Bytes(request);
        if (body.Length is 0 or > 255) return false;
        await pipe.WriteAsync(new byte[] { (byte)body.Length }, until.Token).ConfigureAwait(false);
        await pipe.WriteAsync(body, until.Token).ConfigureAwait(false);
        await pipe.ReadExactlyAsync(body.AsMemory(0, 1), until.Token).ConfigureAwait(false);
        return body[0] == 1;
    }

    public void Listen(MainWindow window)
    {
        var stop = _close.Token;
        _ = Task.Run(() => Receive(window, stop));
    }

    private async Task Receive(MainWindow window, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var until = CancellationTokenSource.CreateLinkedTokenSource(stop);
                until.CancelAfter(TimeSpan.FromSeconds(2));
                byte[] header = new byte[1];
                await pipe.ReadExactlyAsync(header, until.Token).ConfigureAwait(false);
                var body = new byte[header[0]];
                await pipe.ReadExactlyAsync(body, until.Token).ConfigureAwait(false);
                var request = JsonSerializer.Deserialize<WindowRequest>(body);
                var valid = request is not null && Enum.IsDefined(request.Kind) && (request.Page is null || MainWindow.PageNames.Contains(request.Page)) &&
                    (request.Incident is null or > 0) && (request.Kind == WindowAction.Show || request is { Page: null, Incident: null }) &&
                    !window.Dispatcher.HasShutdownStarted;
                header[0] = valid ? (byte)1 : (byte)0;
                await pipe.WriteAsync(header, until.Token).ConfigureAwait(false);
                if (valid) _ = window.Dispatcher.BeginInvoke(() => Apply(window, request!));
            }
            catch (Exception e) when (e is IOException or JsonException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (!stop.IsCancellationRequested)
                    try { await Task.Delay(100, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private static void Apply(MainWindow window, WindowRequest request)
    {
        switch (request.Kind)
        {
            case WindowAction.Close: window.Close(); break;
            case WindowAction.Minimize: window.WindowState = WindowState.Minimized; break;
            default:
                if (request.Incident is { } incident) window.OpenIncident(incident);
                else if (request.Page is { } page) window.Go(page);
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                break;
        }
    }

    public void Dispose()
    {
        _close.Cancel();
        if (First) _one.ReleaseMutex();
        _one.Dispose();
        _close.Dispose();
    }
}
