using Lastro.Core.Machine;

namespace Lastro.Core.Tests;

public sealed class LaptopTests
{
    private const uint System = 0x8000_0000, Relative = 0x4000_0000, Ups = 0x2000_0000, None = uint.MaxValue;
    private static BatteryCell? Cell(uint caps, uint design, uint full, uint cycles, uint power, uint left, int rate)
    {
        var i = new byte[36]; var s = new byte[16];
        void P(byte[] b, int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
        P(i, 0, caps); P(i, 12, design); P(i, 16, full); P(i, 32, cycles); P(s, 0, power); P(s, 4, left); P(s, 8, 12_000); BitConverter.GetBytes(rate).CopyTo(s, 12);
        return Battery.Read(i, s);
    }

    [Fact]
    public void Bateria_em_uso_traz_carga_saude_e_gasto()
    {
        var b = Battery.Sum([Cell(System, 50_000, 40_000, 212, 2, 30_000, -12_500)!], 185)!;
        Assert.Equal((75.0, 80.0, -12.5, 212, 40.0, 50.0, 185), (b.Pct!.Value, b.HealthPct!.Value, b.RateW!.Value, b.Cycles!.Value, b.FullWh!.Value, b.DesignWh!.Value, b.MinutesLeft!.Value));
        Assert.False(b.Plugged); Assert.False(b.Charging);
    }
    [Fact]
    public void Na_tomada_nao_ha_tempo_restante()
    {
        var b = Battery.Sum([Cell(System, 50_000, 52_000, 0, 1 | 4, 52_000, 9_000)!], 185)!;
        Assert.True(b.Plugged && b.Charging); Assert.Null(b.MinutesLeft); Assert.Null(b.Cycles);
        Assert.Equal((100.0, 100.0), (b.Pct!.Value, b.HealthPct!.Value)); // cabe um pouco mais que o de fábrica: não passa de 100
    }
    [Fact]
    public void O_que_a_bateria_nao_informa_fica_sem_valor_e_nunca_vira_zero()
    {
        var b = Battery.Sum([Cell(System, None, None, None, 2, None, int.MinValue)!], null)!;
        Assert.Null(b.Pct); Assert.Null(b.HealthPct); Assert.Null(b.RateW); Assert.Null(b.FullWh); Assert.Null(b.Cycles); Assert.Null(b.MinutesLeft);
        var relative = Battery.Sum([Cell(System | Relative, 100, 90, 5, 2, 45, -10)!], null)!;
        Assert.Equal(50, relative.Pct!.Value); Assert.Null(relative.FullWh); Assert.Null(relative.RateW);
    }
    [Fact]
    public void Duas_baterias_somam_e_uma_muda_estraga_a_conta()
    {
        var one = Cell(System, 24_000, 20_000, 10, 1, 20_000, 0)!; var two = Cell(System, 48_000, 40_000, 90, 1 | 4, 10_000, 15_000)!;
        var b = Battery.Sum([one, two], null)!;
        Assert.Equal((50.0, 60.0, 15.0), (b.Pct!.Value, b.FullWh!.Value, b.RateW!.Value)); Assert.Null(b.Cycles);
        Assert.Null(Battery.Sum([one, two with { Full = null }], null)!.Pct);
    }
    [Fact]
    public void Nobreak_e_acessorio_nao_fazem_do_pc_um_notebook()
    {
        Assert.Null(Cell(0, 1000, 1000, 0, 2, 500, -1));
        Assert.Null(Battery.Sum([Cell(System | Ups, 9000, 9000, 0, 1, 9000, 0)!], null)); Assert.Null(Battery.Sum([], null));
        Assert.Null(Battery.Read(new byte[10], new byte[16]));
    }

    [Fact]
    public void Placa_parada_ganha_um_minuto_sem_perguntas_e_volta_quando_trabalha()
    {
        var n = new GpuNap();
        for (var ms = 0; ms < GpuNap.CalmMs; ms += 2000) { Assert.False(n.Skip(ms, false)); n.Saw(ms, 0); }
        Assert.False(n.Skip(GpuNap.CalmMs, false)); n.Saw(GpuNap.CalmMs, 0);
        Assert.True(n.Skip(GpuNap.CalmMs + 2000, false)); Assert.True(n.Resting);
        // Fim do descanso: uma pergunta. Continua parada, descansa de novo sem esperar outra vez
        var t = GpuNap.CalmMs + GpuNap.NapMs; Assert.False(n.Skip(t, false)); n.Saw(t, 0); Assert.True(n.Skip(t + 2000, false));
        t += GpuNap.NapMs; Assert.False(n.Skip(t, false)); n.Saw(t, 40); Assert.False(n.Skip(t + 2000, false)); n.Saw(t + 2000, 0); Assert.False(n.Skip(t + 4000, false));
    }
    [Fact]
    public void Placa_dormindo_nunca_recebe_pergunta()
    {
        var n = new GpuNap();
        for (var ms = 0; ms < 600_000; ms += 2000) Assert.True(n.Skip(ms, true));
        Assert.False(n.Skip(600_000, false)); Assert.False(n.Resting);
    }

    [Fact]
    public void Uso_da_placa_e_o_motor_mais_ocupado_somando_os_programas()
    {
        var u = new EngineLoad();
        Assert.Null(u.Step(new() { [(1, "3d")] = 0, [(2, "3d")] = 100, [(1, "video")] = 50 }, 1000));
        // Em 2 s: 3D com 0,5 s de um e 0,3 s do outro; vídeo com 1 s
        Assert.Equal(50, u.Step(new() { [(1, "3d")] = 5_000_000, [(2, "3d")] = 3_000_100, [(1, "video")] = 10_000_050 }, 3000));
        Assert.Equal(0, u.Step(new() { [(9, "3d")] = 90_000_000 }, 5000)); // programa novo: o que ele gastou antes não é deste trecho
        Assert.Null(u.Step(new() { [(9, "3d")] = 95_000_000 }, 5_000_000)); // depois de uma pausa longa não há conta
    }
}
