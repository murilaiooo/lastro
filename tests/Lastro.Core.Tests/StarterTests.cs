using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Core.Tests;

public class StarterTests
{
    private const string Cpu = "lhm:/amdcpu/0/temperature/2", Gpu = "nvml:aa/temperature/0";
    private static SensorDescriptor T(string key) => new(key, SensorKind.Temperature, "s", "h", key, 3000);
    private static ControlDescriptor C(string key, bool critical = false, string? rpm = "r", string? blocked = null, double min = 0) => new(key, "s", "h", key, rpm is null ? null : key + rpm, min, 100, !critical, critical, blocked, "p");
    private static Inventory Pc(SensorDescriptor[] t, params ControlDescriptor[] c) => new(1, [.. t, .. c.Where(x => x.Rpm is not null).Select(x => new SensorDescriptor(x.Rpm!, SensorKind.Rpm, "s", "h", "r", 3000))], c);

    [Theory]
    [InlineData(StarterKind.Quiet), InlineData(StarterKind.Balanced), InlineData(StarterKind.Cool)]
    public void Pronto_para_ativar_e_nunca_cai_quando_esquenta(StarterKind k)
    {
        var inv = Pc([T(Cpu), T(Gpu)], C("cpu", true, min: 20), C("frente"), C("nvml:aa/duty/0"), C("solto", rpm: null), C("preso", blocked: "outro"));
        var p = Starter.Make(inv, k, "x")!;
        Assert.Empty(p.Check(inv, new HashSet<string>()));
        Assert.Equal(["cpu", "frente"], p.Channels.Select(c => c.Control));
        Assert.All(p.Channels, c => Assert.True(c is { MinPct: >= 20, AllowZero: false }));
        Assert.All(p.Nodes.OfType<GraphCurve>(), g => Assert.True(g.Points[^1] is { Y: 100, C: <= 88 }));
        Assert.Equal([Cpu, Gpu], p.Nodes.OfType<MixSensor>().Single().From);
    }

    [Fact]
    public void Mais_silencioso_nunca_pede_mais_que_o_equilibrado_nem_este_que_o_refrigerado()
    {
        var inv = Pc([T(Cpu), T(Gpu)], C("cpu", true), C("frente"));
        var all = new[] { StarterKind.Quiet, StarterKind.Balanced, StarterKind.Cool }.Select(k => Starter.Make(inv, k, "x")!.Nodes.OfType<GraphCurve>().ToArray()).ToArray();
        for (var i = 0; i < 2; i++)
            for (var t = 20.0; t <= 100; t += .5)
            {
                var y = all.Select(c => CurveMath.Graph(c[i].Points, t)).ToArray();
                Assert.True(y[0] <= y[1] && y[1] <= y[2], $"curva {i}, {t} °C: {string.Join(", ", y)}");
            }
    }

    [Fact]
    public void Sem_placa_de_video_segue_o_processador_e_sem_processador_nao_inventa()
    {
        var p = Starter.Make(Pc([T(Cpu)], C("frente")), StarterKind.Balanced, "x")!;
        Assert.Equal(Cpu, Assert.IsType<GraphCurve>(Assert.Single(p.Nodes)).From);
        Assert.Null(Starter.Make(Pc([T(Gpu)], C("frente")), StarterKind.Balanced, "x"));
        Assert.Null(Starter.Make(Pc([T(Cpu)], C("solto", rpm: null)), StarterKind.Balanced, "x"));
    }
}
