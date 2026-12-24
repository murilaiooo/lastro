using Lastro.Core;
using Xunit;

public class SmoothTests
{
    private static double At(double[] x, double[] y, double[] m, int i, double t)
    {
        double h = x[i + 1] - x[i], u = 1 - t;
        double p1 = y[i] + m[i] * h / 3, p2 = y[i + 1] - m[i + 1] * h / 3; // a mesma conta de Bézier que a tela desenha
        return u * u * u * y[i] + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * y[i + 1];
    }

    [Fact]
    public void A_curva_nunca_passa_dos_vizinhos()
    {
        var r = new Random(7);
        for (var k = 0; k < 200; k++)
        {
            var x = new double[30]; var y = new double[30]; for (var i = 0; i < 30; i++) { x[i] = (i == 0 ? 0 : x[i - 1]) + .2 + r.NextDouble() * 5; y[i] = r.NextDouble() < .1 ? 100 : r.NextDouble() * 20; }
            var m = Smooth.Slopes(x, y);
            for (var i = 0; i < 29; i++) for (var t = 0.0; t <= 1; t += .05) Assert.InRange(At(x, y, m, i, t), Math.Min(y[i], y[i + 1]) - 1e-9, Math.Max(y[i], y[i + 1]) + 1e-9);
        }
    }

    [Fact]
    public void Pico_de_uma_leitura_continua_no_traco_e_no_lugar()
    {
        var p = Enumerable.Range(0, 1000).Select(i => ((double)i, i == 437 ? 95.0 : i == 612 ? 1 : 40 + i % 3)).ToArray();
        var g = Smooth.Group(p, 8);
        Assert.InRange(g.Length, 100, 140);
        Assert.Contains(g, q => q.X == 437 && q.Y == 95 && q.High == 95); Assert.Contains(g, q => q.X == 612 && q.Y == 1 && q.Low == 1);
        Assert.Equal((0, 40.0), (g[0].X, g[0].Y)); Assert.Equal(999, g[^1].X);
        Assert.True(g.Zip(g.Skip(1)).All(q => q.First.X < q.Second.X));
    }

    [Fact]
    public void A_faixa_guarda_todos_os_picos_e_nao_so_o_maior()
    {
        var p = Enumerable.Range(0, 400).Select(i => ((double)i, i is 100 ? 80.0 : i is 300 ? 90 : 10)).ToArray();
        Assert.Contains(Smooth.Group(p, 10), q => q.High == 80 && Math.Abs(q.X - 100) < 10);
    }

    [Fact]
    public void Poucas_leituras_ficam_como_vieram() => Assert.Equal([(0, 3), (20, 9), (40, 1)], Smooth.Group([(0, 3), (20, 9), (40, 1)], 5).Select(q => ((int)q.X, (int)q.Y)));

    [Fact]
    public void Um_ou_nenhum_ponto_nao_quebra() { Assert.Empty(Smooth.Group([], 5)); Assert.Single(Smooth.Group([(1, 2)], 5)); Assert.Equal([0.0], Smooth.Slopes([1], [2])); }
}
