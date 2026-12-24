using Lastro.Core.Frames;

namespace Lastro.Core.Tests;

/// <summary>Valores esperados feitos à mão, por outro caminho que não a fórmula.</summary>
public sealed class FrameMathTests
{
    private static List<Frame> Steady(int n, double ms) => [.. Enumerable.Range(0, n).Select(i => new Frame(i * ms, ms, ms, "Hardware: Independent Flip"))];

    [Fact]
    public void Ritmo_constante_de_60_da_60_em_tudo()
    {
        var s = FrameMath.Summarize(Steady(1200, 1000.0 / 60));
        Assert.Equal(60, s.AvgFps!.Value, 6);
        Assert.Equal(60, s.Low1Fps!.Value, 6);
        Assert.Equal(60, s.Low01Fps!.Value, 6);
        Assert.Equal(0, s.Stutters);
        Assert.Equal("Hardware: Independent Flip", s.PresentMode);
    }

    [Fact]
    public void FPS_medio_pondera_pelo_tempo_e_nao_pela_media_dos_FPS()
    {
        // 90 quadros de 10 ms (900 ms) e 10 de 100 ms (1000 ms): 100 quadros em 1,9 s = 52,63 FPS.
        // A média dos FPS instantâneos daria (90 × 100 + 10 × 10) ÷ 100 = 91, o que engana.
        var f = Steady(90, 10).Concat(Enumerable.Range(0, 10).Select(i => new Frame(900 + i * 100, 100, 100, null))).ToList();
        Assert.Equal(100 / 1.9, FrameMath.Summarize(f).AvgFps!.Value, 6);
    }

    [Fact]
    public void Um_por_cento_baixo_e_o_percentil_99_do_tempo_de_quadro()
    {
        // 200 quadros: 197 de 10 ms e 3 de 40 ms. Posição ceil(0,99 × 200) = 198 na lista ordenada: o primeiro de 40 ms
        var f = Steady(197, 10).Concat([new(0, 40, 40, null), new(0, 40, 40, null), new(0, 40, 40, null)]).ToList();
        var s = FrameMath.Summarize(f);
        Assert.Equal(25, s.Low1Fps!.Value, 6);
        Assert.Null(s.Low01Fps); // menos de 1000 quadros
        Assert.Equal(40, s.FrameMsMax);
    }

    [Fact]
    public void Poucos_quadros_nao_dao_percentil()
    {
        var s = FrameMath.Summarize(Steady(50, 10));
        Assert.Null(s.Low1Fps);
        Assert.Null(s.FrameMsP99);
        Assert.Equal(100, s.AvgFps!.Value, 6);
    }

    [Fact]
    public void Engasgo_precisa_de_2_vezes_e_meia_a_mediana_e_20_ms_a_mais()
    {
        // Mediana 10 ms. 40 ms conta (4× e +30 ms). 24 ms não (2,4×). Com mediana 4 ms, 20 ms não (só +16 ms)
        var f = Steady(30, 10).Append(new(0, 40, 40, null)).Concat(Steady(30, 10)).Append(new(0, 24, 24, null)).ToList();
        var s = FrameMath.Summarize(f);
        Assert.Equal(1, s.Stutters);
        Assert.Equal(30, s.StutterMs, 6);
        Assert.False(FrameMath.IsStutter(20, 4));
    }

    [Fact]
    public void Quadros_longos_seguidos_sao_um_engasgo_e_ritmo_irregular_nao_conta()
    {
        // Três quadros de 60 ms seguidos: um engasgo só, e a mediana não sobe por causa deles
        var hitch = Steady(30, 10).Concat(Enumerable.Repeat(new Frame(0, 60, 60, null), 3)).Concat(Steady(30, 10)).ToList();
        Assert.Equal(1, FrameMath.Summarize(hitch).Stutters);
        // Alternância 8, 8, 24 ms, o caso de um jogo: ritmo ruim, que aparece no 1 % baixo, mas não é engasgo
        var uneven = Enumerable.Range(0, 900).Select(i => i % 3 == 2 ? 24.0 : 8.0).Select(ms => new Frame(0, ms, ms, null)).ToList();
        var u = FrameMath.Summarize(uneven);
        Assert.Equal(0, u.Stutters);
        Assert.Equal(1000 / 24.0, u.Low1Fps!.Value, 6);
    }

    [Fact]
    public void Quadros_entregues_em_grupo_sao_ritmo_e_a_pausa_de_verdade_ainda_conta()
    {
        // 1, 1, 36 ms sem parar: 79 FPS de média, nenhum engasgo. O método 2 contava 1 em cada 3 quadros
        static IEnumerable<double> Groups(int n) => Enumerable.Range(0, n).Select(i => i % 3 == 2 ? 36.0 : 1.0);
        static FrameSummary Of(IEnumerable<double> ms) => FrameMath.Summarize([.. ms.Select(x => new Frame(0, x, x, null))]);
        Assert.Equal(0, Of(Groups(3000)).Stutters);
        // O mesmo jogo trava 150 ms duas vezes: são dois
        Assert.Equal(2, Of(Groups(300).Append(150).Concat(Groups(300)).Append(150).Concat(Groups(300))).Stutters);
        Assert.Null(FrameMath.Believable(78_407, 231_000)); Assert.Equal(12, FrameMath.Believable(12, 231_000)); Assert.Null(FrameMath.Believable(null, 10));
    }

    [Fact]
    public void Mediana_sem_alocacao_conserva_a_regra_v3()
    {
        var old = new Queue<double>(); var all = new List<double>();
        var expected = 0; var extra = 0.0; var inside = false;
        var actual = new StutterCounter();
        var rng = new Random(317);
        for (var i = 0; i < 10000; i++)
        {
            var ms = i % 3 == 0 ? 0.4 + rng.NextDouble() : 12 + rng.NextDouble() * 35;
            if (old.Count == 30)
            {
                var a = old.Order().ToArray(); var median = (a[14] + a[15]) / 2;
                var hit = median > 0 && ms >= 2.5 * median && ms - median >= 20 && ms >= 1.5 * all.TakeLast(30).Order().ElementAt(26);
                if (hit) { if (!inside) expected++; extra += ms - median; }
                inside = hit;
                if (!hit) { old.Dequeue(); old.Enqueue(ms); }
            }
            else old.Enqueue(ms);
            actual.Add(ms); all.Add(ms);
        }
        Assert.True(expected > 0);
        Assert.Equal(expected, actual.Count);
        Assert.Equal(extra, actual.ExtraMs, 9);
    }

    [Fact]
    public void Quadro_que_nao_chegou_a_tela_conta_a_parte()
    {
        var f = Steady(10, 10).Append(new(0, 10, null, null)).ToList();
        Assert.Equal(1, FrameMath.Summarize(f).NotShown);
    }

    [Fact]
    public void Percentil_cacheado_conserva_resultado_apos_girar_a_janela()
    {
        var w = new FrameWindow(128);
        for (var i = 0; i < 300; i++)
        {
            w.Add(new(i * 10, 5 + i % 49, null, null));
            var graph = w.Graph();
            if (graph.Length < 100) Assert.Null(w.Low1Fps);
            else
            {
                var sorted = graph.Order().ToArray();
                var expected = 1000.0 / sorted[(int)Math.Ceiling(.99 * sorted.Length) - 1];
                Assert.Equal(expected, w.Low1Fps!.Value, 9);
                Assert.Equal(expected, w.Low1Fps!.Value, 9);
            }
        }
    }

    [Fact]
    public void Janela_ao_vivo_da_o_FPS_do_ultimo_segundo_e_o_grafico_em_ordem()
    {
        var w = new FrameWindow(4);
        for (var i = 0; i < 200; i++) w.Add(new(i * 10.0, 10, 10, null));
        Assert.Equal(100, w.Fps!.Value, 6);
        w.Add(new(2000, 20, 20, null));
        Assert.Equal([10, 10, 10, 20], w.Graph());
    }
}

public sealed class BenchRunTests
{
    [Fact]
    public void Medicao_para_quando_os_quadros_cobrem_o_tempo_pedido()
    {
        var b = new BenchRun(1, "Jogo", 10, 0, 0, 2);
        for (var i = 0; i < 199; i++) b.Add(new(0, 10, 10, null));
        Assert.False(b.Due(1990));
        b.Add(new(0, 10, 10, null));
        Assert.True(b.Due(2000)); // 200 × 10 ms = 2 s
        Assert.Equal(100, b.Summary().AvgFps!.Value, 6);
    }

    [Fact]
    public void Linha_do_tempo_guarda_o_pico_de_cada_fatia()
    {
        var b = new BenchRun(1, "Jogo", 10, 0, 0, 0);
        for (var i = 0; i < 1200; i++) b.Add(new(0, i == 777 ? 50 : 10, 10, null));
        var t = b.Timeline();
        Assert.Equal(600, t.Length);
        Assert.Equal(50f, t.Max());
        Assert.Equal(1, t.Count(x => x == 50f));
        Assert.True(new BenchRun(1, "x", 1, 0, 0, 0).Due(1_800_000)); // teto de 30 min
    }
}
