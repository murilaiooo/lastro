using Lastro.Core;

namespace Lastro.Core.Tests;

/// <summary>O que entra do log Application e o detalhe do reinício da GPU. Campos montados à mão como o Windows os escreve.</summary>
public sealed class EventCatalogTests
{
    private static List<(string?, string)> Data(params string[] v) => [.. v.Select(x => ((string?)null, x))];

    [Fact]
    public void Travamento_de_programa_guarda_so_nome_versao_modulo_e_codigo()
    {
        var e = EventCatalog.Filter("Application Error", 1000, 7, 0, 2,
            Data("Jogo.exe", "0.7.6.0", "6740a1b2", "d3d12core.dll", "10.0.26100.1", "abcd", "c0000005", "0x1234", "1a2b", "133", @"C:\Users\pessoa\Jogos\Jogo.exe", @"C:\Windows\System32\d3d12core.dll"), null);
        Assert.NotNull(e);
        Assert.Equal("app_crash", e.Kind);
        Assert.Equal(["app", "code", "module", "version"], e.Fields.Keys.Order());
        Assert.Equal("Jogo.exe", e.Fields["app"]);
        Assert.DoesNotContain(e.Fields.Values, v => v.Contains("pessoa"));
        var (title, detail) = EventCatalog.Describe(e.Kind, e.Fields);
        Assert.Equal("Jogo.exe fechou com erro", title);
        Assert.Equal("módulo d3d12core.dll, código c0000005", detail);
    }

    [Theory]
    [InlineData("LiveKernelEvent", "141", true)]
    [InlineData("LiveKernelEvent", "1A8", true)]
    [InlineData("LiveKernelEvent", "15e", false)]
    public void LiveKernelEvent_entra_e_diz_se_e_da_placa_de_video(string name, string code, bool gpu)
    {
        var e = EventCatalog.Filter("Windows Error Reporting", 1001, 9, 0, 4, Data("0", "5", name, "Não disponível", "0", code, "x"), null);
        Assert.NotNull(e);
        Assert.Equal(gpu, e.Fields.ContainsKey("gpu"));
        Assert.Equal(code.ToLowerInvariant(), e.Fields["code"]);
        Assert.False(e.Fields.ContainsKey("name"));
    }

    [Fact]
    public void Relatorio_de_travamento_comum_do_WER_nao_repete_o_1000()
    {
        Assert.Null(EventCatalog.Filter("Windows Error Reporting", 1001, 9, 0, 4, Data("0", "5", "APPCRASH", "x", "0", "Jogo.exe"), null));
    }

    [Fact]
    public void Reinicio_da_GPU_traz_dispositivo_e_motivo()
    {
        var e = EventCatalog.Filter("nvlddmkm", 153, 3, 0, 2, Data(@"\Device\Video3", "Error occurred on GPUID: 100"), null)!;
        Assert.Equal(("Driver de vídeo reiniciou", "Video3, Error occurred on GPUID: 100"), EventCatalog.Describe(e.Kind, e.Fields));
        var d = EventCatalog.Filter("Display", 4101, 4, 0, 3, Data("nvlddmkm", ""), null)!;
        Assert.Equal("nvlddmkm", EventCatalog.Describe(d.Kind, d.Fields).Detail);
    }

    [Fact]
    public void Cada_canal_so_pede_os_seus()
    {
        Assert.All(EventCatalog.Of("Application"), d => Assert.Equal("Application", d.Channel));
        Assert.Equal(EventCatalog.All.Length, EventCatalog.Channels.Sum(c => EventCatalog.Of(c).Length));
    }
}

public sealed class EventCollapseTests
{
    private sealed record E(string Kind, string Title, long UtcMs, int Count = 1, long? First = null);

    [Fact]
    public void Rajada_do_mesmo_evento_vira_uma_linha_com_contagem()
    {
        // Mais nova primeiro: três reinícios do driver em 5 s, uma atualização no meio de outra rajada separada por mais de 10 min
        E[] l = [new("gpu_reset", "Driver", 10_000), new("gpu_reset", "Driver", 8_000), new("gpu_reset", "Driver", 5_000), new("update", "KB1", 4_000), new("gpu_reset", "Driver", -700_000)];
        var c = Lastro.Core.EventCatalog.Collapse(l, e => (e.Kind, e.Title, "", e.UtcMs), (e, n, first) => e with { Count = n, First = first });
        Assert.Equal([3, 1, 1], c.Select(x => x.Count));
        Assert.Equal((10_000L, 5_000L), (c[0].UtcMs, c[0].First!.Value));
    }

    [Fact]
    public void Dica_nunca_afirma_a_causa()
    {
        foreach (var k in new[] { "gpu_reset", "live_kernel", "app_crash", "app_hang", "hardware_error", "nvme_error", "dirty_stop" })
        {
            var h = Lastro.Core.EventCatalog.Hint(k)!;
            Assert.DoesNotContain("a causa é", h, StringComparison.OrdinalIgnoreCase);
            Assert.True(h.Length < 400);
        }
        Assert.Null(Lastro.Core.EventCatalog.Hint("boot"));
    }
}
