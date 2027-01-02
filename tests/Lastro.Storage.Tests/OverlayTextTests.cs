using Lastro.Contracts;

namespace Lastro.Storage.Tests;

public sealed class OverlayTextTests
{
    private static readonly FramesLive Frames = new(true, 1, "Jogo", 143.6, 61.2, 6.96, [7, 7, 8], "Hardware: Independent Flip", null, 10);
    private static readonly LiveReply Live = new(0, 90, 210, 71, null, null, 38.4, 97, null, 0, null);

    [Fact]
    public void Linhas_seguem_a_ordem_escolhida_com_virgula_decimal()
    {
        var rows = OverlayText.Rows(Frames, Live, new(Items: ["tempo", "fps", "gpu", "energia", "modo"]));
        Assert.Equal(["Quadro 7,0 ms", "144 FPS", "Temp. GPU 71 °C", "Uso GPU 97 %", "CPU + GPU 300 W", "Tela Direta"], OverlayText.Plain(rows).Split('\n'));
    }

    [Fact]
    public void Um_por_cento_baixo_abaixo_da_metade_da_media_vira_aviso()
    {
        var rows = OverlayText.Rows(Frames with { Low1Fps = 60 }, Live, new(Items: ["baixo"]));
        Assert.True(Assert.Single(rows).Warn);
    }

    [Fact]
    public void Medicao_recusada_mostra_o_motivo_e_nada_mais()
    {
        var rows = OverlayText.Rows(Frames with { Why = "O Windows não autorizou" }, Live, new());
        Assert.Equal("O Windows não autorizou", Assert.Single(rows).Value);
    }

    [Fact]
    public void Memoria_e_clocks_usam_unidades_reais()
    {
        var data = Live with { RamMib = 16384, VramMib = 7680, GpuMhz = 2600, CpuGhz = 5.25 };
        var rows = OverlayText.Rows(Frames, data, new(Items: ["ram", "vram", "gpuclock", "cpuclock", "gpuw", "cpuw"]));
        Assert.Equal(["RAM 16,0 GiB", "VRAM 7,5 GiB", "Clock GPU 2600 MHz", "Clock CPU 5,25 GHz", "Potência GPU 210 W", "Potência CPU 90 W"], OverlayText.Plain(rows).Split('\n'));
    }

    [Fact]
    public void Ausencia_nao_vira_zero()
    {
        var rows = OverlayText.Rows(Frames, null, new(Items: ["cputemp", "cpuuse", "ram", "memtemp", "fan1", "fan2"]));
        Assert.All(rows, r => Assert.Equal("-", r.Value));
    }

    [Fact]
    public void Cpu_temperatura_so_com_sensor_real_e_recente()
    {
        var sensor = new SensorRow(9, "lhm:/amdcpu/0/temperature/2", Lastro.Core.Thermal.SensorKind.Temperature, "CPU", "AMD Ryzen", "Core (Tctl/Tdie)", null, false, false, 49.0, Lastro.Core.Thermal.Quality.Good, 1000, 3000, true);
        var heat = new ThermalLive(1, 1, 0, [sensor], [], null, false, null, [], [], []);
        var prefs = new OverlayPrefs(Items: ["cputemp"]);
        Assert.Equal("49 °C", Assert.Single(OverlayText.Rows(Frames, Live, prefs, heat)).Value);
        Assert.Equal("-", Assert.Single(OverlayText.Rows(Frames, Live, prefs, heat with { Simulated = true })).Value);
        Assert.Equal("-", Assert.Single(OverlayText.Rows(Frames, Live, prefs, heat with { Sensors = [sensor with { AgeMs = 10_000 }] })).Value);
    }

    [Fact]
    public void Selecao_vazia_nao_reativa_padrao_e_ordem_e_independente()
    {
        Assert.Empty(new OverlayPrefs(Items: []).Valid().Shown);
        Assert.Empty(OverlayText.Rows(Frames with { BenchMs = 1000 }, Live, new(Items: [])));
        var p = new OverlayPrefs(Items: ["gpu", "cpu"]).Valid();
        Assert.Equal(["gputemp", "gpuuse", "cputemp", "cpuuse"], p.Shown);
        Assert.Equal(["gpuuse", "gputemp", "cputemp", "cpuuse"], p.MoveItem("gpuuse", -1).Shown);
        Assert.Equal("38 %", Assert.Single(OverlayText.Rows(Frames, Live, new(Items: ["cpuuse"]))).Value);
    }

    [Fact]
    public void Preferencia_fora_da_faixa_volta_para_o_limite()
    {
        var p = new OverlayPrefs(Corner: "meio", Size: 900, Opacity: -5, Items: ["fps", "xyz", "fps"]).Valid();
        Assert.Equal(("Superior esquerdo", 200, 0), (p.Corner, p.Size, p.Opacity));
        Assert.Equal(["fps"], p.Shown);
    }
}
