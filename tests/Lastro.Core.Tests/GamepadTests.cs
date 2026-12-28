using Lastro.Core.Machine;
namespace Lastro.Core.Tests;

public sealed class GamepadTests
{
    [Theory]
    [InlineData(0x0001, "Cima")] [InlineData(0x0008, "Direita")] [InlineData(0x0010, "Menu")] [InlineData(0x0020, "Exibir")] [InlineData(0x0100, "LB")] [InlineData(0x0200, "RB")] [InlineData(0x1000, "A")] [InlineData(0x2000, "B")] [InlineData(0x4000, "X")] [InlineData(0x8000, "Y")]
    public void Botao_do_XInput_tem_o_nome_certo(int bit, string name)
    {
        var s = Gamepad.FromXInput((ushort)bit, 0, 255, short.MinValue, 32767, 0, 0);
        Assert.Equal([name], s.Names.Where((_, i) => s.Is(i))); Assert.Equal((-1, 1, 1), (s.LeftX, s.LeftY, s.RightTrigger));
    }
    [Theory]
    [InlineData(65535, "")] [InlineData(0, "Cima")] [InlineData(4500, "Cima,Direita")] [InlineData(9000, "Direita")] [InlineData(18000, "Baixo")] [InlineData(22500, "Baixo,Esquerda")] [InlineData(27000, "Esquerda")] [InlineData(31500, "Cima,Esquerda")]
    public void Direcional_sem_XInput(int hat, string want)
    {
        foreach (var sony in new[] { true, false })
        {
            var s = Gamepad.FromJoystick(32767, 0, 65535, 32768, 65535, 0, 0, (uint)hat, sony, 10);
            Assert.Equal(want.Split(',', StringSplitOptions.RemoveEmptyEntries), s.Names.Where((_, i) => s.Is(i))); Assert.Equal(1, s.LeftY, 3); Assert.Equal(1, s.RightX, 3); Assert.Equal(sony ? 1 : 0, s.LeftTrigger);
        }
    }
    [Fact] public void Folga_da_alavanca()
    {
        Assert.Equal(0, Gamepad.Drift([])); Assert.Equal(50, Gamepad.Drift([(0, 0), (.3, -.4)]), 6); Assert.Equal(100, Gamepad.Drift([(1, 1)]));
        Assert.Equal(["Normal", "Folga pequena", "Folga grande"], new[] { 9.9, 23.9, 24 }.Select(Gamepad.Verdict));
    }
    [Fact] public void Ajuste_dentro_de_um_texto_nao_mexe_nos_vizinhos()
    {
        const string all = "VRROptimizeEnable=1;AutoHDREnable=1;";
        Assert.Equal("1", Inside.Get(all, "VRROptimizeEnable")); Assert.Null(Inside.Get(all, "SwapEffectUpgradeEnable")); Assert.Null(Inside.Get(null, "x"));
        var on = Inside.Set(all, "SwapEffectUpgradeEnable", "1"); Assert.Equal(all + "SwapEffectUpgradeEnable=1;", on); Assert.Equal(all, Inside.Set(on, "SwapEffectUpgradeEnable", null));
        Assert.Equal("a=2;", Inside.Set("a=1;", "a", "2")); Assert.Null(Inside.Set("a=1;", "a", null)); Assert.Equal("a=1;", Inside.Set(null, "a", "1"));
    }
}
