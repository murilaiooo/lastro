using System.Text.RegularExpressions;
using Lastro.Core;

namespace Lastro.Core.Tests;

public class MinuteEngineTests
{
    private const long Utc0 = 1_765_000_000_000 / 60_000 * 60_000;

    private sealed class Run(double gpuMaxW = 900)
    {
        public readonly MinuteEngine Engine = new(gpuMaxW);
        public readonly List<MinuteRow> Minutes = [];
        public readonly List<BulkDelta> Bulk = [];
        public readonly List<SegmentStart> Segments = [];
        public void Add(Sample s) => Take(Engine.Add(s));
        public Run End() { Take(Engine.Flush()); return this; }
        private void Take(EngineOutput o) { Minutes.AddRange(o.Minutes); Bulk.AddRange(o.Bulk); Segments.AddRange(o.Segments); }
        public long Sum(Host c) => Minutes.Sum(m => m[c] ?? 0);
    }

    // CPU a 36 W: 36/3600 Wh/s = 1e10 pWh/s = 36.000 mJ/s. GPU a 20 W = 20.000 mJ/s. Rede: 1000 B/s.
    private static Sample At(long ms, UseState state = UseState.Input, long? unbiased = null, long utcShift = 0, bool gpu = true, int epoch = 1) => new()
    {
        Clock = new(ms, unbiased ?? ms, Utc0 + ms + utcShift), EpochId = epoch, State = state,
        CpuPwh = ms * 10_000_000, CpuSrc100ns = ms * 10_000, GpuMj = gpu ? ms * 20 : null, GpuC = gpu ? 40 : null,
        SysIdle100ns = ms * 10_000 * 24, SysTotal100ns = ms * 10_000 * 32, RamMib = 8000, RxB = ms, TxB = ms / 2,
    };

    [Fact]
    public void Dez_minutos_de_uso_normal_fecham_com_a_conta_a_mao()
    {
        var r = new Run();
        for (long t = 0; t <= 600_000; t += 2000) r.Add(At(t));
        r.End();
        Assert.Equal(10, r.Minutes.Count);
        Assert.All(r.Minutes, m =>
        {
            Assert.Equal(60_000, m.LenMs);
            Assert.Equal(36_000 * 60, m[Host.cpu_mj]);
            Assert.Equal(20_000 * 60, m[Host.gpu_mj]);
            Assert.Equal((36_000L * 60, 20_000L * 60, 60_000L), (m[Host.both_cpu_mj]!.Value, m[Host.both_gpu_mj]!.Value, m[Host.both_cov_ms]!.Value));
            Assert.Equal(36_000, m[Host.cpu_mw_max]);
            Assert.Equal(15_000, m[Host.cpu_busy_ms]); // 25% de 60 s
            Assert.Equal(60_000, m[Host.input_ms]);
            Assert.Equal(60_000, m[Host.rx_b]);
            Assert.Equal(400L * 60_000, m[Host.gpu_c10_ms]);
            Assert.Equal(0, m[Host.away_both_mj]);
        });
    }

    [Fact]
    public void Lacuna_entra_no_total_e_fica_fora_das_medias()
    {
        var r = new Run();
        for (long t = 0; t <= 60_000; t += 2000) r.Add(At(t));
        for (long t = 60_000 + 22 * 60_000; t <= 30 * 60_000; t += 2000) r.Add(At(t));
        r.End();
        Assert.Equal(30, r.Minutes.Count);
        var gap = r.Minutes.Skip(1).Take(22).ToArray();
        Assert.All(gap, m =>
        {
            Assert.Equal(60_000, m[Host.awake_ms]);
            Assert.Equal(60_000, m[Host.agentlost_ms]);
            Assert.Equal(0, m[Host.cpu_cov_ms]);
            Assert.Null(m[Host.cpu_mj]);
            Assert.Null(m[Host.ram_mib_ms]);
        });
        var b = Assert.Single(r.Bulk, x => x.Source == "cpu");
        Assert.Equal((60_000L, 23 * 60_000L, 36_000L * 22 * 60, true), (b.FromMs, b.ToMs, b.Amount, b.LowerBound));
        Assert.Equal(36_000L * 1800, r.Sum(Host.cpu_mj) + b.Amount);
        Assert.False(r.Bulk.Single(x => x.Source == "rx").LowerBound);
    }

    [Fact]
    public void Suspensao_vira_uma_linha_por_minuto_e_nao_inventa_energia()
    {
        var r = new Run();
        for (long t = 0; t <= 60_000; t += 2000) r.Add(At(t));
        const long wake = 60_000 + 8 * 3_600_000;
        for (long t = wake; t <= wake + 60_000; t += 2000) r.Add(At(t, unbiased: t - 8 * 3_600_000 + 500));
        r.End();
        Assert.Equal(482, r.Minutes.Count);
        Assert.All(r.Minutes, m => Assert.Equal(m.LenMs, m[Host.awake_ms] + m[Host.asleep_ms]));
        Assert.Equal(8 * 3_600_000 - 500, r.Sum(Host.asleep_ms));
        Assert.DoesNotContain(r.Bulk, b => b.Source == "cpu");
        Assert.Contains(r.Segments, s => s is { Source: "cpu", Reason: "resume" });
    }

    [Fact]
    public void Placa_lida_a_cada_5_ou_10_s_nao_vira_lacuna()
    {
        var r = new Run();
        for (long t = 0; t <= 300_000; t += 2000) r.Add(At(t, gpu: t % 10_000 == 0));
        r.End();
        Assert.Equal(5, r.Minutes.Count);
        Assert.All(r.Minutes, m => Assert.Equal((60_000L, 1_200_000L, 60_000L), (m[Host.gpu_cov_ms]!.Value, m[Host.gpu_mj]!.Value, m[Host.both_cov_ms]!.Value)));
        Assert.DoesNotContain(r.Bulk, b => b.Source == "gpu");
    }

    [Fact]
    public void Cpu_e_gpu_sem_sobreposicao_nao_somam_juntas()
    {
        var r = new Run();
        for (long t = 0; t <= 30_000; t += 2000) r.Add(At(t) with { GpuMj = null });
        for (long t = 32_000; t <= 60_000; t += 2000) r.Add(At(t) with { CpuPwh = null });
        r.End();
        var m = Assert.Single(r.Minutes);
        Assert.Equal(0, m[Host.both_cov_ms]);
        Assert.Null(m[Host.both_cpu_mj]);
        Assert.Equal(36_000 * 30, m[Host.cpu_mj]);
    }

    [Fact]
    public void Ligado_sem_ninguem_conta_so_o_trecho_sem_entrada()
    {
        var r = new Run();
        for (long t = 0; t <= 60_000; t += 2000) r.Add(At(t, t > 40_000 ? UseState.Locked : UseState.Input));
        var m = Assert.Single(r.End().Minutes);
        Assert.Equal((20_000L, 56_000L * 20), (m[Host.away_both_cov_ms]!.Value, m[Host.away_both_mj]!.Value));
    }

    [Fact]
    public void Os_60_s_de_espera_voltam_para_sem_entrada()
    {
        // Última entrada aos 100 s: o agente só percebe aos 160 s
        var r = new Run();
        for (long t = 0; t <= 300_000; t += 2000) r.Add(At(t, t < 160_000 ? UseState.Input : UseState.NoInput));
        r.End();
        Assert.Equal((100_000L, 200_000L), (r.Sum(Host.input_ms), r.Sum(Host.noinput_ms)));
        Assert.Equal(200_000, r.Sum(Host.away_both_cov_ms));
    }

    /// <summary>R05: refazer a partir do bruto dá o mesmo que ter ficado ligado.</summary>
    [Fact]
    public void Retomar_do_bruto_da_o_mesmo_resultado()
    {
        var all = Enumerable.Range(0, 400).Select(i => At(700 + i * 2003, i % 90 < 60 ? UseState.Input : UseState.Locked)).ToArray();
        var whole = new Run();
        foreach (var s in all) whole.Add(s);
        whole.End();
        for (var cut = 60; cut < 400; cut += 47)
        {
            var first = new Run();
            foreach (var s in all[..cut]) first.Add(s); // morre sem Flush
            var end = first.Minutes.Count > 0 ? first.Minutes[^1].EndMs : 0;
            var engine = new MinuteEngine(900, end);
            var rows = new List<MinuteRow>(first.Minutes);
            foreach (var s in all.Where(s => s.Clock.InterruptMs >= all.Last(x => x.Clock.InterruptMs <= Math.Max(end, 700)).Clock.InterruptMs)) rows.AddRange(engine.Add(s).Minutes);
            rows.AddRange(engine.Flush().Minutes);
            Assert.Equal(whole.Minutes.Select(m => (m.StartMs, m.LenMs, m[Host.locked_ms])), rows.Select(m => (m.StartMs, m.LenMs, m[Host.locked_ms])));
            Assert.Equal(whole.Sum(Host.cpu_mj), rows.Sum(m => m[Host.cpu_mj] ?? 0), 80.0);
        }
    }

    [Fact]
    public void Troca_de_epoca_corta_o_minuto()
    {
        var r = new Run();
        for (long t = 0; t <= 60_000; t += 2000) r.Add(At(t, epoch: t < 24_000 ? 1 : 2));
        r.End();
        Assert.Equal([(1, 24_000L), (2, 36_000L)], r.Minutes.Select(m => (m.EpochId, m.LenMs)));
        Assert.Equal(36_000 * 60, r.Sum(Host.cpu_mj));
    }

    [Fact]
    public void Driver_que_reinicia_nao_gera_delta_negativo()
    {
        var r = new Run();
        for (long t = 0; t <= 60_000; t += 2000) r.Add(At(t) with { GpuMj = t < 30_000 ? t * 20 + 9_000_000 : (t - 30_000) * 20 });
        r.End();
        Assert.Equal(58_000, r.Sum(Host.gpu_cov_ms));
        Assert.Equal(20_000 * 58, r.Sum(Host.gpu_mj));
        Assert.Contains(r.Segments, s => s is { Source: "gpu", Reason: "decrease" });
    }

    /// <summary>R04: o tempo fecha para qualquer sequência, com suspensão, lacuna, salto de relógio, época e deriva.</summary>
    [Fact]
    public void O_tempo_sempre_fecha()
    {
        var rnd = new Random(4);
        for (var n = 0; n < 2000; n++)
        {
            var r = new Run();
            long t = rnd.Next(100_000), start = t, sleep = 0, shift = 0;
            var epoch = 1;
            r.Add(At(t, unbiased: 0));
            for (var i = 0; i < 120; i++)
            {
                var dt = 2000L + rnd.Next(-20, 60);
                switch (rnd.Next(40))
                {
                    case 0: dt = rnd.Next(6000, 400_000); break;
                    case 1: dt = rnd.Next(6000, 900_000); sleep += dt - rnd.Next(1, 5000); break;
                    case 2: shift += rnd.Next(-12_000_000, 12_000_000); break;
                    case 3: epoch++; break;
                }
                t += dt;
                r.Add(At(t, (UseState)rnd.Next(1, 7), t - start - sleep, shift, rnd.Next(3) > 0, epoch));
            }
            r.End();
            Assert.Equal(t - start, r.Minutes.Sum(m => m.LenMs));
            var at = start;
            foreach (var m in r.Minutes)
            {
                Assert.Equal(at, m.StartMs);
                at += m.LenMs;
                Assert.True(m.LenMs is > 0 and <= 60_000);
                Assert.Equal(m.LenMs, m[Host.awake_ms] + m[Host.asleep_ms]);
                Assert.Equal(m[Host.awake_ms], Enumerable.Range((int)Host.input_ms, 6).Sum(c => m[(Host)c]));
                Assert.True(m[Host.both_cov_ms] <= Math.Min(m[Host.cpu_cov_ms]!.Value, m[Host.gpu_cov_ms]!.Value));
                Assert.True(m[Host.cpu_cov_ms] <= m[Host.awake_ms]);
            }
            Assert.Equal(sleep, r.Sum(Host.asleep_ms));
        }
    }

    [Fact]
    public void Colunas_sao_as_do_esquema()
    {
        var dir = Environment.GetEnvironmentVariable("LASTRO_RAIZ") ?? AppContext.BaseDirectory; // a saída da compilação pode estar em outro disco
        while (!File.Exists(Path.Combine(dir, "Lastro.sln"))) dir = Path.GetDirectoryName(dir)!;
        var sql = File.ReadAllText(Path.Combine(dir, "plan-v2", "schema", "schema_v1.sql"));
        var body = Regex.Match(sql, @"CREATE TABLE host_min\((.*?)\n  CHECK", RegexOptions.Singleline).Groups[1].Value;
        var cols = Regex.Matches(body, @"^  (\w+) INTEGER", RegexOptions.Multiline).Select(m => m.Groups[1].Value).SkipWhile(c => c != "awake_ms");
        Assert.Equal(HostColumns.All.Select(c => c.ToString()), cols);
    }
}
