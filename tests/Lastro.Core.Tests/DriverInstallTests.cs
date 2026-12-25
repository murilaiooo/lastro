using Lastro.Core.Machine;

namespace Lastro.Core.Tests;

public sealed class DriverInstallTests
{
    [Fact]
    public void Porcentagem_so_aparece_quando_o_Windows_disse_uma()
    {
        Assert.Equal("Baixando", DriverInstall.Read("0 B", 1)!.Text); Assert.Null(DriverInstall.Read("0 B 0", 1)!.Percent);
        Assert.Equal("Baixando, 37 %", DriverInstall.Read("0 B 37", 1)!.Text); Assert.Equal(37, DriverInstall.Read("0 B 37", 1)!.Percent);
        Assert.Equal("Instalando, 80 %", DriverInstall.Read("1 I 80", 2)!.Text); Assert.False(DriverInstall.Read("1 I 100", 2)!.Final);
    }
    [Fact]
    public void O_andamento_de_um_driver_nunca_volta()
    {
        var s = new[] { "0 R", "0 P", "0 B", "0 B 50", "0 B 100", "0 I", "0 I 50", "0 I 100", "0 F 0" }.Select(l => DriverInstall.Read(l, 1)!.Share).ToArray();
        Assert.Equal(s.Order(), s); Assert.Equal(1, s[^1]);
    }
    [Fact]
    public void O_fim_diz_se_deu_certo_se_falta_reiniciar_e_por_que_falhou()
    {
        Assert.True(DriverInstall.Read("0 F 0", 1) is { Final: true, Ok: true, Restart: false });
        Assert.True(DriverInstall.Read("0 F 10", 1) is { Final: true, Ok: true, Restart: true });
        Assert.True(DriverInstall.Read("0 F 13 80070103", 1) is { Ok: false } a && a.Text.Contains("igual ou melhor"));
        Assert.True(DriverInstall.Read("0 F 13 80240022", 1) is { Ok: false } b && b.Text.Contains("80240022"));
        Assert.DoesNotContain("Código", DriverInstall.Read("0 F 12 00000000", 1)!.Text);
    }
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("oi")] [InlineData("-1 P")] [InlineData("2 P")] [InlineData("0 X 1")] [InlineData("0 F x")] [InlineData("0 F 13 1 2")]
    public void Linha_estranha_nao_vira_estado(string? line) => Assert.Null(DriverInstall.Read(line, 2));
    [Fact]
    public void O_roteiro_leva_so_os_identificadores_e_pede_ponto_de_restauracao_so_quando_da()
    {
        var (a, b, pipe) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var s = DriverInstall.Script([a, b], pipe, false);
        Assert.Contains($"@('{a:D}','{b:D}')", s); Assert.Contains(DriverInstall.Name(pipe), s); Assert.DoesNotContain("Checkpoint-Computer", s); Assert.Contains("Checkpoint-Computer", DriverInstall.Script([a], pipe, true));
    }
}
