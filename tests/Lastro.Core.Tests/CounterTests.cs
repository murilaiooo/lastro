using Lastro.Core;

namespace Lastro.Core.Tests;

public class CounterTrackerTests
{
    // CPU: 400 W em pWh por segundo. 400 W = 400/3600 Wh/s = 1,111e11 pWh/s. Volta: 65.536 J = 1,8204e13 pWh.
    private static CounterRules Cpu => new(2000, 400.0 / 3600 * 1e12, 65536 / 3600.0 * 1e12);
    private static readonly CounterRules Simple = new(2000, 1000);

    [Fact]
    public void Primeira_leitura_nao_tem_delta() =>
        Assert.Equal(DeltaKind.Start, new CounterTracker(Simple).Next(new(0, 500)).Kind);

    [Theory]
    [InlineData(2000, DeltaKind.Normal)]
    [InlineData(5000, DeltaKind.Normal)] // exatamente 2,5 vezes a cadência
    [InlineData(5001, DeltaKind.Bulk)]
    public void Espacamento_decide_se_e_lacuna(long dt, DeltaKind expected)
    {
        var t = new CounterTracker(Simple);
        t.Next(new(0, 0));
        var d = t.Next(new(dt, 70));
        Assert.Equal((expected, 70L), (d.Kind, d.Amount));
    }

    [Fact]
    public void Queda_abre_segmento_e_a_conta_segue_do_valor_novo()
    {
        var t = new CounterTracker(Simple);
        t.Next(new(0, 900));
        Assert.Equal(new CounterDelta(DeltaKind.Decrease, 0, 2000, 0, false), t.Next(new(2000, 10)));
        Assert.Equal(new CounterDelta(DeltaKind.Normal, 2000, 4000, 30, false), t.Next(new(4000, 40)));
    }

    [Theory]
    [InlineData(2200, DeltaKind.Normal)] // 1,1 * 1000/s * 2 s
    [InlineData(2201, DeltaKind.Implausible)]
    public void Trava_de_valor_absurdo(long amount, DeltaKind expected)
    {
        var t = new CounterTracker(Simple);
        t.Next(new(0, 0));
        Assert.Equal(expected, t.Next(new(2000, amount)).Kind);
    }

    [Fact]
    public void Carga_maxima_sustentada_nao_e_rejeitada()
    {
        var t = new CounterTracker(Cpu);
        // 400 W durante 1 h: 400 Wh = 4e14 pWh.
        long value = 0, sum = 0;
        t.Next(new(0, 0));
        for (var i = 1; i <= 1800; i++)
        {
            value = (long)(4e14 * i / 1800);
            var d = t.Next(new(i * 2000, value));
            Assert.Equal(DeltaKind.Normal, d.Kind);
            sum += d.Amount;
        }
        Assert.Equal(400_000_000_000_000, sum);
    }

    [Theory]
    [InlineData(163_000, false)]
    [InlineData(164_000, true)] // 65.536 J / 400 W = 163,84 s
    public void Lacuna_que_pode_esconder_volta_vira_pelo_menos(long dt, bool lower)
    {
        var t = new CounterTracker(Cpu);
        t.Next(new(0, 0));
        Assert.Equal(lower, t.Next(new(dt, 1_000_000)).LowerBound);
    }

    [Fact]
    public void Quebra_de_segmento_nao_gera_delta()
    {
        var t = new CounterTracker(Simple);
        t.Next(new(0, 100));
        t.BreakSegment();
        Assert.Equal(DeltaKind.Start, t.Next(new(2000, 150)).Kind);
    }

    [Fact]
    public void Tempo_parado_e_erro()
    {
        var t = new CounterTracker(Simple);
        t.Next(new(10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => t.Next(new(10, 1)));
    }
}

public class ApportionTests
{
    [Fact]
    public void Exemplo_feito_a_mao() =>
        // 10 em pesos 1,1,1: 3,33 cada. O resto vai para a parte mais antiga.
        Assert.Equal([4L, 3, 3], Apportion.ByWeight(10, [1, 1, 1]));

    [Fact]
    public void Peso_zero_nao_recebe() =>
        Assert.Equal([0L, 7, 0], Apportion.ByWeight(7, [0, 5, 0]));

    [Fact]
    public void A_soma_sempre_fecha_e_ninguem_erra_mais_de_um()
    {
        var r = new Random(1);
        for (var n = 0; n < 10_000; n++)
        {
            var w = Enumerable.Range(0, r.Next(1, 8)).Select(_ => (long)r.Next(0, 60_001)).ToArray();
            if (w.Sum() == 0) w[0] = 1;
            var amount = r.NextInt64(0, 1L << 55);
            var p = Apportion.ByWeight(amount, w);
            Assert.Equal(amount, p.Sum());
            for (var i = 0; i < w.Length; i++)
                Assert.True(Int128.Abs((Int128)p[i] * w.Sum() - (Int128)amount * w[i]) < w.Sum());
        }
    }

    [Fact]
    public void Sem_peso_e_erro() => Assert.Throws<ArgumentException>(() => Apportion.ByWeight(1, [0, 0]));
}

public class PcTimeTests
{
    [Fact]
    public void Ida_e_volta_nos_limites()
    {
        foreach (var (b, m) in new[] { (1L, 0L), (185, 123_456), (PcTime.MaxBootId, PcTime.MsMask) })
            Assert.Equal((b, m), PcTime.Split(PcTime.Key(b, m)));
    }

    [Fact]
    public void Partida_seguinte_vem_sempre_depois() =>
        Assert.True(PcTime.Key(8, 0) > PcTime.Key(7, PcTime.MsMask));

    [Fact]
    public void Fora_do_limite_e_erro()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PcTime.Key(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PcTime.Key(1, PcTime.MsMask + 1));
    }
}
