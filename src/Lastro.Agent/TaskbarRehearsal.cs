using System.Runtime.InteropServices;
using Lastro.Contracts;

namespace Lastro.Agent;

internal static partial class Program
{
    private static BarItem[]? _sample;
    /// <summary>--so-barra: só o mostrador, lendo do gravador sem mandar nada a ele. Com --inventado, valores de exemplo. Para ensaiar ao lado da versão instalada.</summary>
    private static void BarOnly(string[] args)
    {
        if (args.Contains("--inventado")) _sample = [new("baixa", "87,4", TaskbarText.Fill(87.4), Unit: "Mbps"), new("envia", "3,1", TaskbarText.Fill(3.1), Unit: "Mbps"), new("cpu", "42°", .28, Unit: "CPU"), new("gpu", "35°", .19, Unit: "GPU"), new("mouse", "77%", .77, Unit: "Mouse"), new("fone", "12%", .12, Unit: TaskbarText.Word("fone"))];
        _args = [.. args.Where(a => a is not ("--so-barra" or "--inventado"))]; _pipe = PipeClient.FromArgs(_args);
        SetProcessDpiAwarenessContext(-4);
        var module = GetModuleHandleW(null); var c = new WndClass { Proc = Marshal.GetFunctionPointerForDelegate(Proc), Instance = module, Name = "LastroSoBarra" }; RegisterClassW(ref c);
        _hwnd = CreateWindowExW(0, "LastroSoBarra", "Lastro", 0, 0, 0, 0, 0, 0, 0, module, 0);
        BarStart(module);
        using var stop = new CancellationTokenSource();
        if (_sample is null) _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try { _live = await _pipe.AskAsync<LiveReply>(Op.Live); _heat = await _pipe.AskAsync<ThermalLive>(Op.ThermalLive, false); }
                catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or ServiceError or UnauthorizedAccessException) { (_live, _heat) = (null, null); }
                await Task.Delay(3000);
            }
        });
        while (GetMessageW(out var m, 0, 0, 0) > 0) DispatchMessageW(ref m);
        stop.Cancel();
    }
}
