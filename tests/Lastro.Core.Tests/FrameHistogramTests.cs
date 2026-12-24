using Lastro.Core.Frames;

namespace Lastro.Core.Tests;

public sealed class FrameHistogramTests
{
    [Fact]
    public void Percentil_das_faixas_fica_a_1_por_cento_do_exato()
    {
        var r = new Random(7);
        var times = Enumerable.Range(0, 20_000).Select(_ => 4 + r.NextDouble() * 12 + (r.Next(200) == 0 ? 40 : 0)).ToList();
        var exact = FrameMath.Summarize([.. times.Select(t => new Frame(0, t, t, null))]);
        var b = new FrameMinuteBuilder();
        var minutes = new List<FrameMinute>();
        for (var i = 0; i < times.Count; i++) { b.Add(new(0, times[i], times[i], null)); if (i % 3000 == 2999) minutes.Add(b.Take(1, i)!); }
        minutes.Add(b.Take(1, 0)!);
        var s = FrameMinuteBuilder.Summarize(minutes);
        Assert.Equal(exact.Frames, s.Frames);
        Assert.Equal(exact.AvgFps!.Value, s.AvgFps!.Value, 3);
        Assert.InRange(s.Low1Fps!.Value / exact.Low1Fps!.Value, 0.99, 1.01);
        Assert.InRange(s.Low01Fps!.Value / exact.Low01Fps!.Value, 0.99, 1.01);
        Assert.Equal(exact.Stutters, s.Stutters); // a janela continua entre os minutos
    }

    [Fact]
    public void Minuto_de_60_FPS_cabe_em_poucos_bytes_e_volta_igual()
    {
        var b = new FrameMinuteBuilder();
        var r = new Random(1);
        for (var i = 0; i < 3600; i++) b.Add(new(0, 16.6 + r.NextDouble(), 16.6, "Hardware: Independent Flip"));
        var m = b.Take(3, 1000)!;
        Assert.True(m.Histogram.Length < 64, $"{m.Histogram.Length} bytes");
        Assert.Equal(3600, FrameHistogram.Decode(m.Histogram).Count);
        Assert.Null(b.Take(3, 2000)); // zerou
    }

    [Fact]
    public void Formato_desconhecido_ou_cortado_e_recusado()
    {
        Assert.Throws<FormatException>(() => FrameHistogram.Decode([2, 1, 1]));
        Assert.Throws<FormatException>(() => FrameHistogram.Decode([1, 0x81]));
    }

    [Fact]
    public void Linha_do_PresentMon_e_lida_pelo_nome_da_coluna()
    {
        var h = PresentMonCsv.Header("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,FrameType,CPUStartQPCTime,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,DisplayedTime")!;
        var ok = h.Parse("Jogo.exe,4242,0x1,DXGI,0,0,1,Hardware: Independent Flip,Application,123456.5,NA,6.94,6.94,0.2,6.94")!.Value;
        Assert.Equal(4242, ok.Pid);
        Assert.Equal(new Frame(123456.5, 6.94, 6.94, "Hardware: Independent Flip"), ok.Frame);
        var dropped = h.Parse("Jogo.exe,4242,0x1,DXGI,0,0,1,Composed: Flip,Application,123460,NA,7.1,NA,0.2,NA")!.Value;
        Assert.Null(dropped.Frame.DisplayedMs);
        Assert.Null(h.Parse("Jogo.exe,4242,0x1"));
        Assert.Null(PresentMonCsv.Header("warning: something"));
    }
}
