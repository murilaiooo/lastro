using System.Runtime.InteropServices;
using Lastro.Contracts;

namespace Lastro.Overlay;

/// <summary>
/// Overlay de jogo numa janela própria, por cima de tudo, que não recebe clique nem foco. Não entra no processo do jogo.
/// Só existe enquanto o Lastro mede um jogo: o ícone da bandeja o abre, e ele se fecha 15 s depois que a medição para.
/// Aparece só quando o jogo medido está na frente.
/// </summary>
internal static class Program
{
    private const int WmTimer = 0x113;
    private const uint Bg = 0x0E1316, Ink = 0xF1F4F5, Ink2 = 0xA3ADB3, Acc = 0x5FE0C1, Warn = 0xFFB547, Red = 0xFF5A5F;
    private static readonly WndProc Proc = Window;
    private static PipeClient _pipe = null!;
    private static nint _hwnd;
    private static readonly Surface Canvas = new();
    private static volatile FramesLive? _frames;
    private static volatile LiveReply? _live;
    private static volatile ThermalLive? _heat;
    private static long _liveReceived, _heatReceived, _lastHeat;
    private static volatile bool _busy;
    private static long _lastLive, _lastOn = Environment.TickCount64, _lastTop;
    private static ScreenBridge? _bridge;
    private static bool _shown, _excluded;
    private static OverlayRow[]? _drawnRows;
    private static double[]? _drawnGraph;
    private static (int Size, int Opacity, string Font, string Palette, string Layout, string Corner, int X, int Y, uint Dpi, int L, int T, int R, int B)? _drawnStyle;

    [STAThread]
    private static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--amostra") is var at and >= 0 && at + 1 < args.Length) { Sample(args[at + 1]); return; }
        var dev = args.Contains("--dev");
        using var one = new Mutex(true, dev ? @"Local\Lastro.Overlay.dev" : @"Local\Lastro.Overlay", out var first);
        if (!first) return;
        _pipe = PipeClient.FromArgs(args);
        SetProcessDpiAwarenessContext(-4);
        var module = GetModuleHandleW(null);
        var c = new WndClass { Proc = Marshal.GetFunctionPointerForDelegate(Proc), Instance = module, Name = "LastroOverlay" };
        RegisterClassW(ref c);
        // Em camadas, transparente ao mouse, sempre no topo, fora da barra de tarefas e sem tomar o foco do jogo
        _hwnd = CreateWindowExW(0x80000 | 0x20 | 0x8 | 0x80 | 0x8000000, "LastroOverlay", "Lastro overlay", unchecked((int)0x80000000), 0, 0, 1, 1, 0, 0, module, 0);
        SetTimer(_hwnd, 1, 250, 0);
        while (GetMessageW(out var m, 0, 0, 0) > 0) DispatchMessageW(ref m);
        _bridge?.Dispose();
        Canvas.Dispose();
    }

    private static nint Window(nint h, int msg, nint w, nint l)
    {
        if (msg == WmTimer) { Tick(); return 0; }
        if (msg == 2) { PostQuitMessage(0); return 0; }
        return DefWindowProcW(h, msg, w, l);
    }

    private static void Tick()
    {
        var prefs = UserPrefs.Refresh().OverlayNow; Lang.Follow(UserPrefs.Now.Language);
        if (!prefs.On || Environment.TickCount64 - _lastOn > 15_000) { DestroyWindow(_hwnd); return; }
        Fetch(prefs);
        if (_frames is not { } f) { if (_shown) { ShowWindow(_hwnd, 0); _shown = false; } _bridge?.Dispose(); _bridge = null; return; }
        if (f.On) _lastOn = Environment.TickCount64;
        var now = Environment.TickCount64;
        var rows = OverlayText.Rows(f, now - Interlocked.Read(ref _liveReceived) <= 3000 ? _live : null, prefs,
            now - Interlocked.Read(ref _heatReceived) <= 6000 ? _heat : null, UserPrefs.Now.Fahrenheit);
        if (rows.Count == 0)
        {
            if (_shown) { ShowWindow(_hwnd, 0); _shown = false; }
            _bridge?.Dispose(); _bridge = null;
            return;
        }
        Bridge(prefs, rows);
        // Só por cima do jogo medido. Com outra janela na frente, some
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out var pid);
        var visible = f.On && f.Pid is { } p && p == pid;
        if (!visible) { if (_shown) { ShowWindow(_hwnd, 0); _shown = false; } return; }
        if (_excluded != prefs.HideFromCapture) { SetWindowDisplayAffinity(_hwnd, prefs.HideFromCapture ? 0x11u : 0); _excluded = prefs.HideFromCapture; }
        Draw(rows, f, prefs, fg);
        if (!_shown) { ShowWindow(_hwnd, 4); _shown = true; }
        // Jogo que se põe no topo tiraria o overlay da frente: reafirma de vez em quando, sem foco
        if (Environment.TickCount64 - _lastTop > 1000) { _lastTop = Environment.TickCount64; SetWindowPos(_hwnd, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }
    }

    private static void Fetch(OverlayPrefs prefs)
    {
        if (_busy) return;
        _busy = true;
        var shown = prefs.Shown;
        var wantGraph = shown.Contains("grafico");
        var needLive = shown.Any(x => x is "gputemp" or "gpuuse" or "cpuuse" or "ram" or "vram" or "gpuclock" or "cpuclock" or "gpuw" or "cpuw" or "download" or "upload" or "energia");
        var needHeat = shown.Any(x => x is "cputemp" or "memtemp" or "fan1" or "fan2");
        var wantLive = needLive && Environment.TickCount64 - _lastLive >= 1000;
        if (wantLive) _lastLive = Environment.TickCount64;
        var wantHeat = needHeat && Environment.TickCount64 - _lastHeat >= 3000;
        if (wantHeat) _lastHeat = Environment.TickCount64;
        _ = Task.Run(async () =>
        {
            try
            {
                _frames = await _pipe.AskAsync<FramesLive>(Op.FramesLive, new FramesLiveRequest(wantGraph));
                if (wantLive) { _live = await _pipe.AskAsync<LiveReply>(Op.Live); Interlocked.Exchange(ref _liveReceived, Environment.TickCount64); }
                if (wantHeat)
                {
                    try
                    {
                        var heat = await _pipe.AskAsync<ThermalLive>(Op.ThermalLive, false); var at = Environment.TickCount64;
                        if (OverlayText.Replaces(heat, _heat, at - Interlocked.Read(ref _heatReceived))) { _heat = heat; Interlocked.Exchange(ref _heatReceived, at); }
                        else _lastHeat = at - 2000;
                    }
                    catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or ServiceError or UnauthorizedAccessException) { _lastHeat = Environment.TickCount64 - 2000; } // pergunta de novo em 1 s; o número anterior vence sozinho
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or ServiceError or UnauthorizedAccessException) { _frames = null; }
            finally { _busy = false; }
        });
    }

    private static void Bridge(OverlayPrefs prefs, List<OverlayRow> rows)
    {
        if (!prefs.Rtss) { _bridge?.Dispose(); _bridge = null; return; }
        _bridge ??= new ScreenBridge();
        _bridge.Write(OverlayText.Plain(rows));
    }

    /// <summary>Desenha com dados de exemplo e grava um BMP sobre fundo de jogo, para revisar o visual sem jogo aberto.</summary>
    private static void Sample(string file)
    {
        var r = new Random(3);
        var g = Enumerable.Range(0, 400).Select(i => 6.9 + r.NextDouble() * 0.8 + (i % 97 == 0 ? 14 : 0)).ToArray();
        var f = new FramesLive(true, 1, "Jogo", 143.6, 98.4, 6.9, g, "Hardware: Independent Flip", null, 1, 23_000, 60);
        var live = new LiveReply(0, 88, 214, 71, 1.2, 0.4, 38, 97, 28160, 0, null, GpuMhz: 2650, VramMib: 7936, CpuGhz: 5.25);
        var prefs = new OverlayPrefs(Items: [.. OverlayPrefs.DetailedItems], Font: "Bahnschrift", Layout: "Detalhado");
        Render(OverlayText.Rows(f, live, prefs), f, prefs, 1.0);
        var (w, h) = (Canvas.Width + 40, Canvas.Height + 40);
        using var o = new BinaryWriter(File.Create(file));
        o.Write((ushort)0x4D42); o.Write(54 + w * h * 4); o.Write(0); o.Write(54);
        o.Write(40); o.Write(w); o.Write(-h); o.Write((short)1); o.Write((short)32); o.Write(0); o.Write(w * h * 4); o.Write(0); o.Write(0); o.Write(0); o.Write(0);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                // Fundo de cena clara e colorida, o caso difícil para leitura
                double t = (x + y) / (double)(w + h);
                uint bb = (uint)(200 - 120 * t), bg = (uint)(170 + 60 * t), br = (uint)(120 + 120 * t);
                uint px = x >= 20 && y >= 20 && x < 20 + Canvas.Width && y < 20 + Canvas.Height ? Canvas.Pixel(x - 20, y - 20) : 0;
                uint a = px >> 24;
                uint B = (px & 0xff) + bb * (255 - a) / 255, G = (px >> 8 & 0xff) + bg * (255 - a) / 255, R = (px >> 16 & 0xff) + br * (255 - a) / 255;
                o.Write(B | G << 8 | R << 16 | 0xFF000000);
            }
    }

    private static void Draw(List<OverlayRow> rows, FramesLive f, OverlayPrefs prefs, nint game)
    {
        var mon = MonitorFromWindow(game, 2);
        var info = new MonitorInfo { Size = 40 };
        GetMonitorInfoW(mon, ref info);
        GetDpiForMonitor(mon, 0, out var dpi, out _);
        var k = prefs.Size / 100.0 * Math.Max(96, dpi) / 96.0;
        var style = (prefs.Size, prefs.Opacity, prefs.Font, prefs.Palette, prefs.Layout, prefs.Corner, prefs.OffsetX, prefs.OffsetY, dpi, info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
        var graph = rows.Any(r => r.Kind == "grafico") ? f.Graph : [];
        if (_shown && _drawnStyle == style && _drawnRows is not null && rows.SequenceEqual(_drawnRows) && _drawnGraph is not null && graph.AsSpan().SequenceEqual(_drawnGraph)) return;
        var (width, height) = Render(rows, f, prefs, k);
        int S(double v) => (int)Math.Round(v * k);
        var (x0, y0) = prefs.Corner switch
        {
            "Superior direito" => (info.Monitor.Right - width - S(prefs.OffsetX), info.Monitor.Top + S(prefs.OffsetY)),
            "Inferior esquerdo" => (info.Monitor.Left + S(prefs.OffsetX), info.Monitor.Bottom - height - S(prefs.OffsetY)),
            "Inferior direito" => (info.Monitor.Right - width - S(prefs.OffsetX), info.Monitor.Bottom - height - S(prefs.OffsetY)),
            _ => (info.Monitor.Left + S(prefs.OffsetX), info.Monitor.Top + S(prefs.OffsetY)),
        };
        x0 = Math.Clamp(x0, info.Monitor.Left, Math.Max(info.Monitor.Left, info.Monitor.Right - width));
        y0 = Math.Clamp(y0, info.Monitor.Top, Math.Max(info.Monitor.Top, info.Monitor.Bottom - height));
        var pos = new Point { X = x0, Y = y0 }; var size = new Point { X = width, Y = height }; var src = new Point();
        var blend = 0x01FF0000u; // AC_SRC_OVER, sem alfa global extra, com alfa por pixel
        if (UpdateLayeredWindow(_hwnd, 0, ref pos, ref size, Canvas.Dc, ref src, 0, ref blend, 2))
        {
            _drawnStyle = style; _drawnRows = [.. rows]; _drawnGraph = graph;
        }
        else _drawnStyle = null;
    }

    private static (int W, int H) Render(List<OverlayRow> rows, FramesLive f, OverlayPrefs prefs, double k)
    {
        int S(double v) => (int)Math.Round(v * k);

        var pad = S(10); var rowH = S(prefs.Layout == "Detalhado" ? 23 : 19); var bigH = S(42); var graphH = S(34);
        var label = Canvas.Font(S(12.5), 400, prefs.Font); var value = Canvas.Font(S(13.5), 600, prefs.Font);
        var big = Canvas.Font(S(34), 600, prefs.Font); var unit = Canvas.Font(S(12), 600, prefs.Font);
        var accent = prefs.Palette switch { "Branco" => Ink, "Azul" => 0x80B8FFu, "Âmbar" => 0xFFD18Au, _ => Acc };
        var width = S(prefs.Layout == "Detalhado" ? 234 : 196);
        foreach (var r in rows)
            width = Math.Max(width, 2 * pad + S(18) + Canvas.Measure(r.Label, label).W + Canvas.Measure(r.Value, value).W);
        var height = pad * 2 + rows.Sum(r => r.Kind switch { "fps" => bigH, "grafico" => graphH + S(6), _ => rowH });
        Canvas.Resize(width, height);
        Canvas.Clear();
        Canvas.FillRound(0, 0, width, height, S(8), Bg, (byte)(prefs.Opacity * 255 / 100));
        
        var y = pad;
        foreach (var r in rows)
        {
            switch (r.Kind)
            {
                case "fps":
                    Canvas.Text(r.Value, big, pad, y - S(3), Ink);
                    var (bw, _) = Canvas.Measure(r.Value, big);
                    Canvas.Text("FPS", unit, pad + bw + S(5), y + S(17), accent);
                    y += bigH;
                    break;
                case "medindo":
                    Canvas.FillRound(pad, y + S(5), S(9), S(9), (float)(4.5 * k), Red, 255);
                    Canvas.Text(r.Label, label, pad + S(15), y + S(1), Ink);
                    var (mw, _) = Canvas.Measure(r.Value, value);
                    Canvas.Text(r.Value, value, width - pad - mw, y, Ink);
                    y += rowH;
                    break;
                case "grafico":
                    Graph(f.Graph, pad, y + S(2), width - 2 * pad, graphH, k, accent);
                    y += graphH + S(6);
                    break;
                default:
                    Canvas.Text(r.Label, label, pad, y + S(1), Ink2);
                    var (vw, _) = Canvas.Measure(r.Value, value);
                    Canvas.Text(r.Value, value, width - pad - vw, y, r.Warn ? Warn : Ink);
                    y += rowH;
                    break;
            }
        }
        return (width, height);
    }

    /// <summary>Tempo de quadro, uma coluna por quadro, o mais novo à direita. Engasgo, pela mesma regra das partidas, em cor de aviso.</summary>
    private static void Graph(double[] g, int x, int y, int w, int h, double k, uint accent)
    {
        Canvas.Fill(x, y + h - 1, w, 1, Ink2, 60);
        var step = Math.Max(1, (int)Math.Round(k));
        var n = Math.Min(g.Length, w / step);
        if (n < 2) return;
        var recent = g.AsSpan(^n..);
        Span<double> sorted = n <= 512 ? stackalloc double[n] : new double[n];
        recent.CopyTo(sorted);
        sorted.Sort();
        var median = sorted[n / 2];
        // Escala até 2,5× a mediana: o ritmo normal fica no meio, e o pico estoura o topo em vez de achatar o resto
        var top = Math.Max(median * 2.5, 1);
        for (var i = 0; i < n; i++)
        {
            var v = recent[i];
            var bar = (int)Math.Clamp(Math.Round(v / top * (h - 2)), 1, h - 2);
            var spike = Lastro.Core.Frames.FrameMath.IsStutter(v, median);
            var left = x + w - (n - i) * step;
            // Área clara e borda forte: lê como linha de ritmo, e o pico salta em outra cor
            Canvas.Fill(left, y + h - 1 - bar, step, bar, spike ? Warn : accent, (byte)(spike ? 230 : 55));
            if (!spike) Canvas.Fill(left, y + h - 1 - bar, step, Math.Min(bar, step + 1), accent, 255);
        }
    }

    private delegate nint WndProc(nint h, int msg, nint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WndClass { public uint Style; public nint Proc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public string? Menu; public string Name; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public nint Hwnd; public int Message; public nint W, L; public int Time, X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [DllImport("user32")] private static extern bool SetProcessDpiAwarenessContext(nint v);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? n);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WndClass c);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32")] private static extern nint DefWindowProcW(nint h, int msg, nint w, nint l);
    [DllImport("user32")] private static extern int GetMessageW(out Msg m, nint h, int min, int max);
    [DllImport("user32")] private static extern nint DispatchMessageW(ref Msg m);
    [DllImport("user32")] private static extern nint SetTimer(nint h, nint id, int ms, nint proc);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("user32")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, int flags);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern int GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] private static extern bool SetWindowDisplayAffinity(nint h, uint affinity);
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint h, int flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint mon, ref MonitorInfo info);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint mon, int type, out uint x, out uint y);
    [DllImport("user32")] private static extern bool UpdateLayeredWindow(nint h, nint dst, ref Point pos, ref Point size, nint src, ref Point srcPos, uint key, ref uint blend, int flags);
}
