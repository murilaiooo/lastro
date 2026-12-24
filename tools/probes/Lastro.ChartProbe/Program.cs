using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lastro.ChartProbe;

/// <summary>P5 e P6. Protótipo descartável: dados inventados, nenhuma leitura do PC.</summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var app = new Application();
        if (args is ["--p6", var csv6]) { app.Run(new CrashTest(csv6)); return; }
        if (args is ["--p6-captura", var dir]) { var t = new CrashTest(Path.Combine(dir, "x.csv")); t.Capture(dir); app.Run(t); return; }
        var w = new ChartWindow();
        if (args is ["--quadros", var txt]) w.RunFrameTest(txt);
        if (args is ["--captura", var png]) w.Capture(png);
        app.Run(w);
    }

    public static void Save(FrameworkElement e, string path)
    {
        var bmp = new RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(e);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path); enc.Save(f);
    }
}

internal sealed class ChartWindow : Window
{
    private readonly RulerChart _chart = new(Demo.Origin);
    private readonly Step[] _steps;
    private int _i = 1;
    private bool _dark;
    private Point? _drag;
    private long _dragLeft;

    public ChartWindow()
    {
        var d = new Demo();
        _steps = [d.Step(15, "1 px = 15 s"), d.Step(60, "1 px = 1 min"), d.Step(420, "1 px = 7 min"), d.Step(1800, "1 px = 30 min")];
        Title = "Lastro, protótipo do gráfico. Dados de demonstração";
        Width = 1616; Height = 639; UseLayoutRounding = true; Content = _chart;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Loaded += (_, _) => { _chart.Show(_steps[_i], 29 * 1440, _dark); _chart.Focus(); };
        _chart.MouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) Zoom(e.Delta > 0 ? -1 : 1, (int)e.GetPosition(_chart).X - RulerChart.Head);
            else _chart.Left -= e.Delta / 2;
        };
        _chart.MouseLeftButtonDown += (_, e) => { _drag = e.GetPosition(_chart); _dragLeft = _chart.Left; _chart.CaptureMouse(); };
        _chart.MouseLeftButtonUp += (_, _) => { _drag = null; _chart.ReleaseMouseCapture(); };
        _chart.MouseMove += (_, e) => { if (_drag is { } p) _chart.Left = _dragLeft - (long)(e.GetPosition(_chart).X - p.X); };
        KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.PageUp: _chart.Left -= 1440; break;
                case Key.PageDown: _chart.Left += 1440; break;
                case Key.OemPlus or Key.Add: Zoom(-1, _chart.PlotWidth / 2); break;
                case Key.OemMinus or Key.Subtract: Zoom(1, _chart.PlotWidth / 2); break;
                case Key.F9: _dark = !_dark; _chart.Show(_steps[_i], _chart.Left, _dark); break;
            }
        };
    }

    private void Zoom(int by, int x)
    {
        var n = Math.Clamp(_i + by, 0, _steps.Length - 1);
        if (n == _i) return;
        var seconds = (_chart.Left + x) * (double)_steps[_i].SecondsPerPx;
        _i = n;
        _chart.Show(_steps[n], (long)Math.Round(seconds / _steps[n].SecondsPerPx) - x, _dark);
    }

    public void Capture(string png)
    {
        ShowActivated = false;
        ContentRendered += async (_, _) =>
        {
            await Task.Delay(500); Program.Save(_chart, png);
            _dark = true; _chart.Show(_steps[2], 23 * 1440 / 7, true); await Task.Delay(300);
            Program.Save(_chart, Path.ChangeExtension(png, null) + "-escuro.png");
            Close();
        };
    }

    /// <summary>
    /// 20 s de cursor, 20 s de arrasto e 20 s de troca de período. Mede o intervalo entre quadros do WPF e o tempo de desenho na
    /// thread da interface. Não é a apresentação no monitor: isso pede PresentMon com elevação.
    /// </summary>
    public void RunFrameTest(string txt)
    {
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = 100; Top = 100; // monitor principal
        ContentRendered += async (_, _) =>
        {
            await Task.Delay(1500);
            var lines = new List<string> { $"Janela {ActualWidth:F0} x {ActualHeight:F0}, DPI {VisualTreeHelper.GetDpi(this).DpiScaleX:P0}, nível de render {RenderCapability.Tier >> 16}" };
            var n = 0;
            foreach (var (name, act) in new (string, Action)[]
            {
                ("cursor", () => _chart.MoveCursor(n * 3 % _chart.PlotWidth)),
                ("arrasto", () => _chart.Left = 14 * 1440 + (long)(6000 * Math.Sin(n / 150.0))),
                ("período", () => { if (n % 10 == 0) _chart.Show(_steps[n / 10 % _steps.Length], 5000 / (n / 10 % _steps.Length + 1), false); }),
            })
            {
                _chart.Show(_steps[1], 14 * 1440, false);
                List<double> gaps = [], draw = [];
                var last = TimeSpan.Zero; n = 0;
                var done = new TaskCompletionSource();
                var sw = Stopwatch.StartNew();
                void Tick(object? s, EventArgs e)
                {
                    var t = ((RenderingEventArgs)e).RenderingTime;
                    if (t == last) return;
                    if (last != TimeSpan.Zero) gaps.Add((t - last).TotalMilliseconds);
                    last = t;
                    var a = Stopwatch.GetTimestamp(); act(); draw.Add((Stopwatch.GetTimestamp() - a) * 1000.0 / Stopwatch.Frequency); n++;
                    if (sw.Elapsed.TotalSeconds > 20) done.TrySetResult();
                }
                CompositionTarget.Rendering += Tick; await done.Task; CompositionTarget.Rendering -= Tick;
                string D(List<double> v) { var o = v.Order().ToArray(); double P(double q) => o[(int)(q * (o.Length - 1))]; return $"mediana {P(.5):F2}, p95 {P(.95):F2}, p99 {P(.99):F2}, máximo {o[^1]:F2} ms"; }
                var refresh = gaps.Order().ElementAt(gaps.Count / 2);
                lines.Add($"{name}: {gaps.Count} quadros. Intervalo: {D(gaps)}. Até 1,5 atualização de 144 Hz: {gaps.Count(g => g <= 1.5 * 1000 / 144) * 100.0 / gaps.Count:F1}%. Até 2,5: {gaps.Count(g => g <= 2.5 * 1000 / 144) * 100.0 / gaps.Count:F1}%. Desenho: {D(draw)}");
            }
            File.AppendAllLines(txt, lines);
            Close();
        };
    }
}
