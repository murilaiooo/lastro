using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Core.Tests;

/// <summary>Placa que o Lastro nunca viu: a ventoinha precisa mostrar que obedece, e qualquer dúvida termina com a placa no comando.</summary>
public class UnprovenTests
{
    private const string Cpu = "lhm:/amdcpu/0/temperature/2", Gpu = "nvml:aa/temperature/0";
    private sealed class Pc : IControlWriter
    {
        public double CpuC = 50, GpuC = 45, Pct = 40; public bool Obeys = true, Tach = true, Mine, Refuses, CpuGone; public double? Asked; public long Now = 1000; private long _seq; public readonly List<double> Sent = []; public double Rpm = 800;
        public readonly ControlEngine E; public readonly Inventory Inv; public readonly ThermalProfile P; public readonly List<ControlEvent> Events = [];
        public Pc()
        {
            Inv = new(1, [new(Cpu, SensorKind.Temperature, "s", "h", "Processador", 1000, 95), new(Gpu, SensorKind.Temperature, "s", "h", "Núcleo", 1000, 90), new("f", SensorKind.Rpm, "s", "h", "Conector 1", 1000)],
                [new("c", "s", "h", "Conector 1", "f", 30, 100, false, true, null, "p", false)]);
            P = Starter.Make(Inv, StarterKind.Standard, "x")!; E = new(this); E.SetInventory(Inv, Now, _ => null); E.Activate(P, Now);
        }
        public WriteOutcome Set(string c, double pct, int ms) { Sent.Add(pct); (Mine, Asked) = (true, pct); return WriteOutcome.Done; }
        public bool Release(string c) { if (Refuses) return false; Mine = false; return true; }
        public void Run(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                Now += 1000; if (Obeys && Mine) Pct = Asked!.Value; else if (!Mine) Pct = 40; Rpm = Pct * 20;
                var s = new Dictionary<string, SensorReading> { [Cpu] = CpuGone ? new(Cpu, null, Quality.Timeout, Now) : new(Cpu, (long)(CpuC * 1000), Quality.Good, Now), [Gpu] = new(Gpu, (long)(GpuC * 1000), Quality.Good, Now), ["f"] = Tach ? new("f", (long)Rpm, Quality.Good, Now) : new("f", null, Quality.Missing, Now) };
                E.Tick(new(++_seq, 1, Now, s, new Dictionary<string, ControlReading> { ["c"] = new("c", Mine ? Asked : null, Mine ? ControlOwner.Lastro : ControlOwner.Firmware, Quality.Good, Now) }), Now, _ => default);
                Events.AddRange(E.TakeEvents());
            }
        }
        public ControlEngine.View V => E.Channels[0];
    }

    [Fact]
    public void Ventoinha_que_obedece_passa_na_conferencia_e_segue_a_curva()
    {
        var pc = new Pc(); pc.Run(40);
        Assert.Equal(ChannelState.Curve, pc.V.State); Assert.Contains(pc.Events, e => e.Kind == "resposta" && e.Severity == 0);
        Assert.True(pc.Sent.Max() >= 74 && pc.Sent.Min() >= 30, $"{pc.Sent.Min()} a {pc.Sent.Max()}"); Assert.Null(pc.V.Note);
        pc.CpuC = 90; pc.Run(30); Assert.Equal(100, pc.Asked);
    }

    [Fact]
    public void Ventoinha_que_nao_obedece_volta_para_a_placa_e_nao_e_tentada_de_novo_sozinha()
    {
        var pc = new Pc { Obeys = false }; pc.Run(40);
        Assert.False(pc.Mine); Assert.Equal((ChannelState.Firmware, true), (pc.V.State, pc.V.Muted)); Assert.Contains("Ficou com a placa-mãe", pc.V.Note);
        Assert.False(ProfileKeeper.Lost(pc.P, pc.E.Channels));
        pc.E.Activate(pc.P, pc.Now, true); var sent = pc.Sent.Count; pc.Run(20); Assert.Equal(sent, pc.Sent.Count); // o Lastro religando sozinho
        pc.Obeys = true; pc.E.Activate(pc.P, pc.Now); pc.Run(40); Assert.Equal((ChannelState.Curve, false), (pc.V.State, pc.V.Muted)); // a pessoa pediu
    }

    [Fact]
    public void Esquentar_antes_da_conferencia_devolve_na_hora()
    {
        var pc = new Pc(); pc.Run(8); Assert.True(pc.Mine); pc.CpuC = 96; pc.Run(1);
        Assert.False(pc.Mine); Assert.True(pc.V.Muted);
    }

    [Fact]
    public void Depois_de_conferida_o_calor_leva_a_100_e_a_leitura_que_some_devolve()
    {
        var pc = new Pc(); pc.Run(40); pc.CpuC = 97; pc.Run(2); Assert.Equal((100.0, true), (pc.Asked, pc.Mine));
        pc.CpuC = 50; pc.Run(30); pc.CpuGone = true; pc.Run(9); Assert.False(pc.Mine);
    }

    [Fact]
    public void Sem_medidor_de_rotacao_a_conferencia_desiste()
    {
        var pc = new Pc { Tach = false }; pc.Run(80); Assert.False(pc.Mine); Assert.True(pc.V.Muted);
    }

    [Fact]
    public void Devolucao_recusada_pede_o_maximo_e_insiste()
    {
        var pc = new Pc { Obeys = false, Refuses = true }; pc.Run(40); Assert.Equal((ChannelState.Releasing, 100.0), (pc.V.State, pc.Asked));
        pc.Refuses = false; pc.Run(4); Assert.False(pc.Mine);
    }

    [Fact]
    public void Peca_conferida_nao_passa_por_nada_disto()
    {
        var inv = new Pc().Inv; var d = inv.Controls[0] with { Proven = true };
        Assert.True(d.Proven); Assert.True(new ControlDescriptor("a", "s", "h", "n", null, 0, 100, true, false, null, "p").Proven);
    }

    // A curva que já vem ligada -----------------------------------------------------------------
    private static Inventory Of(double? cpu, double? gpu, params ControlDescriptor[] c) => new(1, [new(Cpu, SensorKind.Temperature, "s", "h", "P", 1000, cpu), .. gpu is null ? Array.Empty<SensorDescriptor>() : [new(Gpu, SensorKind.Temperature, "s", "h", "N", 1000, gpu)]], c);
    private static ControlDescriptor Fan(string k, bool proven = false, bool critical = true) => new(k, "s", "h", k, k + "r", critical ? 20 : 0, 100, !critical, critical, null, "p", proven);

    [Theory]
    [InlineData(95.0), InlineData(89.0), InlineData(90.0), InlineData(100.0), InlineData(105.0), InlineData(110.0), InlineData(null), InlineData(20.0)]
    public void Padrao_chega_a_100_antes_do_limite_e_nunca_cai(double? limit)
    {
        var inv = Of(limit, 90, Fan("a"), Fan("b", true)) is var x ? x with { Sensors = [.. x.Sensors, new("ar", SensorKind.Rpm, "s", "h", "r", 1), new("br", SensorKind.Rpm, "s", "h", "r", 1)] } : x;
        var p = Starter.Make(inv, StarterKind.Standard, "modelo-padrao")!; Assert.Empty(p.Check(inv, new HashSet<string>()));
        var top = Math.Clamp(limit ?? 90, 70, 105); var c = p.Nodes.OfType<GraphCurve>().First();
        Assert.Equal(100, CurveMath.Graph(c.Points, top - 5)); Assert.True(CurveMath.Graph(c.Points, top - 60) == 30);
        for (var t = 0.0; t < 120; t++) Assert.True(CurveMath.Graph(c.Points, t + 1) >= CurveMath.Graph(c.Points, t));
        Assert.All(p.Channels, ch => Assert.True(ch.MinPct >= 30 && ch.EmergencyC == top));
        Assert.Equal(["gabinete", "processador"], p.Channels.Select(ch => ch.Curve));
    }

    [Fact]
    public void O_que_parece_bomba_fica_com_a_placa()
    {
        var inv = Of(95, null, Fan("ventoinha"), Fan("cheia"), Fan("rapida"));
        var p = Starter.Make(inv, StarterKind.Standard, "x", k => k switch { "cheia" => (100, 1500), "rapida" => (null, 2900), _ => (45, 900) })!;
        Assert.Equal(["ventoinha"], p.Channels.Select(c => c.Control));
        Assert.Null(Starter.Make(Of(95, null, Fan("cheia")), StarterKind.Standard, "x", _ => (100, 1500)));
    }

    [Fact]
    public void Os_outros_modos_ficam_iguais_em_processador_de_95_graus()
    {
        foreach (var k in new[] { StarterKind.Quiet, StarterKind.Balanced, StarterKind.Cool })
        {
            string Json(double? l) => Starter.Make(Of(l, 90, Fan("a", true), Fan("b", true, false)), k, "x")!.ToJson();
            Assert.Equal(Json(null), Json(95)); Assert.NotEqual(Json(95), Json(100));
        }
    }
}
