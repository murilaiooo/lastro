using Lastro.Core.Thermal;
using Xunit;

namespace Lastro.Core.Tests;

public class SimpleTests
{
    [Theory]
    [InlineData(Part.Cpu, 79.9, Comfort.Normal), InlineData(Part.Cpu, 80, Comfort.Hot), InlineData(Part.Cpu, 90, Comfort.VeryHot)]
    [InlineData(Part.Gpu, 86.9, Comfort.Hot), InlineData(Part.Gpu, 87, Comfort.VeryHot), InlineData(Part.Disk, 64, Comfort.Normal), InlineData(Part.Memory, 80, Comfort.VeryHot)]
    public void Palavra_da_temperatura(Part p, double c, Comfort esperado) => Assert.Equal(esperado, ComfortScale.Of(p, c));

    [Fact]
    public void Sem_leitura_nao_e_normal() { Assert.Null(ComfortScale.Of(Part.Cpu, null)); Assert.Null(ComfortScale.Of(Part.Cpu, double.NaN)); }

    private static readonly ThermalProfile Perfil = new("p", "P",
        [new MixSensor("quente", "Q", ["cpu", "gpu"], MixOp.Max), new GraphCurve("g", "G", "quente", [new(40, 20), new(60, 60)], new())],
        [new("a", ChannelMode.Curve, "g", MinPct: 30), new("b", ChannelMode.Manual, ManualPct: 45), new("c")]);

    [Fact]
    public void Previa_segue_a_peca_mais_quente_e_respeita_o_minimo()
    {
        double? Le(string k) => k switch { "cpu" => 50, "gpu" => 42, _ => null };
        Assert.Equal(40, Preview.Pct(Perfil, Le, Perfil.Channels[0])!.Value, 6); // meio do caminho entre 20 e 60
        Assert.Equal(30, Preview.Pct(Perfil, k => 40, Perfil.Channels[0])!.Value, 6); // a curva pede 20, o mínimo é 30
        Assert.Equal(45, Preview.Pct(Perfil, Le, Perfil.Channels[1]));
        Assert.Null(Preview.Pct(Perfil, Le, Perfil.Channels[2]));
    }

    [Fact]
    public void Previa_sem_um_dos_sensores_nao_inventa() => Assert.Null(Preview.Pct(Perfil, k => k == "cpu" ? 50 : null, Perfil.Channels[0]));
}
