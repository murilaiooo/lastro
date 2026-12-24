using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lastro.Core.Frames;
using Lastro.Core.Thermal;

static class Bench
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--nvml"])
        {
            using var provider = new Lastro.Sources.NvmlThermal();
            var inventory = provider.Discover();
            for (int i = 0; i < 5; i++)
            {
                if (i > 0) Thread.Sleep(5000);
                long now = Environment.TickCount64;
                long start = Stopwatch.GetTimestamp(), mem = GC.GetAllocatedBytesForCurrentThread();
                var sample = provider.Read(now);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - mem;
                double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                Console.WriteLine($"{us:F1} us {bytes} B {sample.Sensors.Count} sensores {sample.Controls.Count} controles");
                if (sample.Sensors.Count == 0 || sample.Sensors.Any(s => s.AtMs != now) ||
                    inventory.Sensors.Any(d => !sample.Sensors.Any(s => s.Key == d.Key)) ||
                    !inventory.Controls.Select(d => d.Key).SequenceEqual(sample.Controls.Select(c => c.Key)) ||
                    (i > 0 && bytes >= 500 + 100 * (sample.Sensors.Count + sample.Controls.Count)))
                    Environment.ExitCode = 1;
            }
            return;
        }
        var dir = Directory.CreateDirectory(args.Single()).FullName;
        var h = new FrameHistogram();
        for (int i = 0; i < 60; i++) h.Add(6 + i * .2);
        var minutes = Enumerable.Range(0, 120).Select(i => new FrameMinute(1, i * 60000, 60, 714000, 0, 0, 0, null, h.Encode())).ToArray();
        Measure("Histórico", 5, () => FrameMinuteBuilder.Summarize(minutes));
        Console.WriteLine(FrameMinuteBuilder.Summarize(minutes));
        var t = Enumerable.Range(0, 300).Select(i => (long)i * 2000).ToArray();
        var v = t.Select((_, i) => i % 7 == 0 ? null : (long?)(50 + i % 13)).ToArray();
        var block = new Block(0, 1, t, Enumerable.Repeat(v, 15).ToArray(), Enumerable.Repeat(v.Select(x => (byte)(x == null ? 2 : 0)).ToArray(), 15).ToArray());
        Measure("Sensores", 25, () => BlockCodec.Encode(block, false));
        File.WriteAllBytes(Path.Combine(dir, "thermal.bin"), BlockCodec.Encode(block, false));
        var overlay = Assembly.Load("Lastro.Overlay").GetType("Lastro.Overlay.Program")!;
        overlay.GetMethod("Sample", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [Path.Combine(dir, "overlay.bmp")]);
        var graph = overlay.GetMethod("Graph", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Action<double[], int, int, int, int, double, uint>>();
        var frames = t.Select((_, i) => 6.0 + i % 11).ToArray();
        var original = frames.ToArray();
        Measure("Overlay", 200, () => graph(frames, 0, 0, 160, 40, 1, 0x77d6c3));
        if (!frames.SequenceEqual(original)) throw new InvalidOperationException("Ordem dos quadros alterada.");
        var app = new Application();
        var asm = Assembly.Load("Lastro");
        var theme = asm.GetType("Lastro.App.Theme")!.GetMethod("Apply", [typeof(Application), typeof(bool?)])!;
        var type = asm.GetType("Lastro.App.TimeChart")!;
        var line = asm.GetType("Lastro.App.Line")!;
        foreach (bool dark in new[] { true, false })
        {
            theme.Invoke(null, [app, dark]);
            var chart = (FrameworkElement)Activator.CreateInstance(type)!;
            type.GetProperty("Fit")!.SetValue(chart, true);
            type.GetProperty("Unit")!.SetValue(chart, "°C");
            var lines = Array.CreateInstance(line, 3);
            var ground = new byte[1440];
            for (int j = 0; j < 3; j++)
            {
                var data = new float[1440];
                for (int i = 0; i < data.Length; i++)
                {
                    if (i >= 480 && i < 760) { ground[i] = 2; data[i] = float.NaN; }
                    else data[i] = (float)(48 + 9*j + 3*Math.Sin(i*.023+j) + Math.Cos(i*.11));
                }
                lines.SetValue(Activator.CreateInstance(line, "Sensor", $"S{j+1}", data, j == 1, false, null, ""), j);
            }
            var show = type.GetMethod("Show")!;
            object[] input = { 1704103200000L, 1704189600000L, ground, Array.Empty<double>(), lines };
            Measure("TimeChart.Show", 100, () => show.Invoke(chart, input));
            double Axis(string field) => (double)type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(chart)!;
            if (Axis("_min") != 40 || Axis("_max") != 80) throw new InvalidOperationException("Escala inesperada.");
            int w = dark ? 960 : 620;
            var root = new Border { Background = (Brush)app.Resources["Plot"], Child = chart, Padding = new Thickness(12) };
            root.Measure(new Size(w, 220));
            root.Arrange(new Rect(0, 0, w, 220));
            root.UpdateLayout();
            var bmp = new RenderTargetBitmap(w, 220, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(dir, dark ? "escuro.png" : "claro.png"));
            png.Save(f);
        }
    }

    static void Measure(string name, int n, Action run)
    {
        var times = new List<double>();
        for (int j = 0; j < 8; j++)
        {
            var start = Stopwatch.GetTimestamp();
            var mem = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) run();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - mem;
            if (j > 0) times.Add(Stopwatch.GetElapsedTime(start).TotalMicroseconds / n);
            if (j == 7 && bytes / n > (name switch { "Histórico" => 30000, "Sensores" => 100000, "Overlay" => 1000, _ => 500 })) Environment.ExitCode = 1;
            if (j == 7) Console.WriteLine($"{name} {times.Order().ElementAt(3):F2} us {bytes/(double)n:F0} B");
        }
    }
}
