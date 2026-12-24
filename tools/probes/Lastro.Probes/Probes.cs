using System.Diagnostics;
using Lastro.Core;

namespace Lastro.Probes;

internal static class Probes
{
    private const double PwhPerJ = 1e12 / 3600;

    public static int Sources()
    {
        using var emi = EmiPackage.Open();
        Console.WriteLine($"EMI: {emi.Description}");
        using var gpu = new Nvml();
        Console.WriteLine($"NVML: {gpu.Batch()}");
        for (var i = 0; i < 12; i++)
        {
            using var d = new DiskCounters(i);
            if (d.Exists) Console.WriteLine($"Disco {i}: mecânico={d.Mechanical()} ligado={d.SpinningOrOn()}");
        }
        return 0;
    }

    /// <summary>P1 e P2. Delta do contador contra a integral da potência instantânea. Não prova exatidão.</summary>
    public static int EnergyConsistency(string csv, double minutes)
    {
        using var emi = EmiPackage.Open();
        using var gpu = new Nvml();
        using var w = new StreamWriter(csv);
        w.WriteLine("ms,cpu_pwh,cpu_t100ns,gpu_mj,gpu_mw,gpu_c,gpu_util,pstate,mhz,emi_us,nvml_us");
        List<double> emiUs = [], nvmlUs = [];
        var end = Native.InterruptMs() + (long)(minutes * 60_000);
        double gpuIntegralMj = 0; long lastMs = 0; uint lastMw = 0;
        ulong e0 = 0, g0 = 0, e1 = 0, g1 = 0, t0 = 0, t1 = 0;
        for (var n = 0; ; n++)
        {
            var ms = Native.InterruptMs();
            if (ms > end) break;
            var a = Stopwatch.GetTimestamp();
            var (pwh, t) = emi.Read();
            var b = Stopwatch.GetTimestamp();
            var g = gpu.Batch();
            var c = Stopwatch.GetTimestamp();
            emiUs.Add(Us(a, b)); nvmlUs.Add(Us(b, c));
            if (n == 0) (e0, g0, t0) = (pwh, g.Mj, t);
            else gpuIntegralMj += (g.Mw + lastMw) / 2.0 * (ms - lastMs) / 1000.0;
            (e1, g1, t1, lastMs, lastMw) = (pwh, g.Mj, t, ms, g.Mw);
            w.WriteLine($"{ms},{pwh},{t},{g.Mj},{g.Mw},{g.C},{g.Util},{g.Pstate},{g.Mhz},{emiUs[^1]:F0},{nvmlUs[^1]:F0}");
            w.Flush();
            SleepTo(ms + 2000);
        }
        var secs = (t1 - t0) / 1e7;
        Console.WriteLine($"CPU: {(e1 - e0) / PwhPerJ / secs:F2} W de média em {secs:F0} s");
        Console.WriteLine($"GPU: contador {(g1 - g0) / 1000.0:F1} J, integral {gpuIntegralMj / 1000:F1} J, diferença {100.0 * ((g1 - g0) / gpuIntegralMj - 1):F2}%");
        Console.WriteLine($"Leitura EMI em us: {Dist(emiUs)}");
        Console.WriteLine($"Lote NVML em us: {Dist(nvmlUs)}");
        return 0;
    }

    /// <summary>
    /// P1, voltas. Mede a potência por 3 min, fica sem ler, mede mais 3 min. Se o Windows perdesse uma volta de 65.536 J,
    /// a média da lacuna cairia muito abaixo do que o uso da CPU explica. O uso da CPU é lido durante a lacuna, porque não toca no EMI.
    /// </summary>
    public static int EmiGap(string csv, double minutes)
    {
        using var emi = EmiPackage.Open();
        using var w = new StreamWriter(csv);
        w.WriteLine("ms,pwh,busy");
        List<(double Busy, double Watts)> cal = [];
        (ulong, ulong) Dense(double min)
        {
            var (p0, t0) = emi.Read(); var i0 = Cpu();
            var until = Native.InterruptMs() + (long)(min * 60_000);
            while (Native.InterruptMs() < until)
            {
                SleepTo(Native.InterruptMs() + 10_000);
                var (p1, t1) = emi.Read(); var i1 = Cpu();
                var busy = Busy(i0, i1);
                cal.Add((busy, (p1 - p0) / PwhPerJ / ((t1 - t0) / 1e7)));
                w.WriteLine($"{Native.InterruptMs()},{p1},{busy:F5}"); w.Flush();
                (p0, t0, i0) = (p1, t1, i1);
            }
            return (p0, t0);
        }
        var (a, ta) = Dense(5);
        var c0 = Cpu();
        SleepTo(Native.InterruptMs() + (long)(minutes * 60_000));
        var (b, tb) = emi.Read();
        var gapBusy = Busy(c0, Cpu());
        Dense(5);
        var secs = (tb - ta) / 1e7;
        var joules = (b - a) / PwhPerJ;
        // Reta potência = p + q * uso, por mínimos quadrados
        double mx = cal.Average(x => x.Busy), my = cal.Average(x => x.Watts);
        var q = cal.Sum(x => (x.Busy - mx) * (x.Watts - my)) / cal.Sum(x => (x.Busy - mx) * (x.Busy - mx));
        var expected = (my + q * (gapBusy - mx)) * secs;
        Console.WriteLine($"Lacuna de {secs:F0} s: {joules:F0} J, {joules / secs:F1} W. Uso {gapBusy:P2}. Voltas de 65.536 J contidas: {joules / 65536:F2}");
        Console.WriteLine($"Esperado pelo uso: {expected:F0} J. Faltam {(expected - joules) / 65536:F2} voltas.");
        Console.WriteLine($"Vizinhança: {cal.Min(x => x.Watts):F1} a {cal.Max(x => x.Watts):F1} W, uso {cal.Min(x => x.Busy):P2} a {cal.Max(x => x.Busy):P2}");
        return 0;
    }

    /// <summary>P2. Blocos alternados, com e sem leitura a cada 2 s. O contador só é lido nas bordas.</summary>
    public static int GpuReadCost(string csv, int blocks, double minutes)
    {
        using var gpu = new Nvml();
        using var w = new StreamWriter(csv);
        w.WriteLine("bloco,lendo,segundos,watts");
        // Ordem ABBA para cancelar deriva lenta
        var res = new List<(bool On, double W)>();
        for (var i = 0; i < blocks; i++)
        {
            var on = i % 4 is 1 or 2;
            Thread.Sleep(5000);
            var ms0 = Native.InterruptMs(); var e0 = gpu.EnergyMj();
            var end = ms0 + (long)(minutes * 60_000);
            if (on) while (Native.InterruptMs() < end) { gpu.Batch(); SleepTo(Native.InterruptMs() + 2000); }
            else SleepTo(end);
            var e1 = gpu.EnergyMj(); var ms1 = Native.InterruptMs();
            var watts = (e1 - e0) / (double)(ms1 - ms0);
            res.Add((on, watts));
            w.WriteLine($"{i},{(on ? 1 : 0)},{(ms1 - ms0) / 1000.0:F1},{watts:F4}"); w.Flush();
        }
        double[] A = [.. res.Where(r => r.On).Select(r => r.W)], B = [.. res.Where(r => !r.On).Select(r => r.W)];
        var diff = A.Average() - B.Average();
        var se = Math.Sqrt(Var(A) / A.Length + Var(B) / B.Length);
        Console.WriteLine($"Lendo {A.Average():F3} W, sem ler {B.Average():F3} W, diferença {diff:F3} W, erro padrão {se:F3} W, n {A.Length}+{B.Length}");
        return 0;
    }

    /// <summary>P7. 30 min só olhando o estado, depois o mesmo tempo lendo contadores a cada 2 s.</summary>
    public static int Disks(string csv, double minutes)
    {
        var disks = Enumerable.Range(0, 12).Select(i => new DiskCounters(i)).Where(d => d.Exists).ToArray();
        using var w = new StreamWriter(csv);
        w.WriteLine("ms,fase,disco,mecanico,ligado,lidos_b,gravados_b,us");
        var start = Native.InterruptMs();
        var total = (long)(minutes * 60_000);
        var last = new bool?[disks.Length];
        List<double> us = [];
        var n = 0;
        while (true)
        {
            var ms = Native.InterruptMs();
            if (ms - start > total) break;
            var polling = ms - start > total / 2;
            for (var i = 0; i < disks.Length; i++)
            {
                var on = disks[i].SpinningOrOn();
                DiskCounters.Performance p = default;
                double t = 0;
                if (polling || n % 150 == 0)
                {
                    var a = Stopwatch.GetTimestamp();
                    p = disks[i].Read();
                    t = Us(a, Stopwatch.GetTimestamp());
                    if (polling) us.Add(t);
                }
                if (on != last[i] || n % 150 == 0)
                    w.WriteLine($"{ms},{(polling ? "lendo" : "olhando")},{disks[i].Number},{disks[i].Mechanical()},{on},{p.BytesRead},{p.BytesWritten},{t:F0}");
                last[i] = on;
            }
            w.Flush(); n++;
            SleepTo(ms + 2000);
        }
        Console.WriteLine($"Contador por disco em us: {Dist(us)}");
        return 0;
    }

    internal static string Dist(List<double> v)
    {
        if (v.Count == 0) return "sem amostras";
        var s = v.Order().ToArray();
        double P(double q) => s[Math.Min(s.Length - 1, (int)(q * s.Length))];
        return $"n {s.Length}, mediana {P(.5):F0}, p95 {P(.95):F0}, p99 {P(.99):F0}, máximo {s[^1]:F0}";
    }

    internal static double Us(long a, long b) => (b - a) * 1e6 / Stopwatch.Frequency;
    internal static void SleepTo(long ms) { var d = ms - Native.InterruptMs(); if (d > 0) Thread.Sleep((int)d); }
    private static double Var(double[] x) { var m = x.Average(); return x.Sum(v => (v - m) * (v - m)) / (x.Length - 1); }

    private static (long Idle, long Total) Cpu()
    {
        GetSystemTimes(out var idle, out var kernel, out var user);
        return (idle, kernel + user); // kernel já inclui o tempo ocioso
    }
    private static double Busy((long Idle, long Total) a, (long Idle, long Total) b) => 1 - (b.Idle - a.Idle) / (double)(b.Total - a.Total);

    [System.Runtime.InteropServices.DllImport("kernel32")]
    private static extern int GetSystemTimes(out long idle, out long kernel, out long user);
}
