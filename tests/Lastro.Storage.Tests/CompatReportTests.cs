using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.Storage.Tests;

public sealed class CompatReportTests
{
    private static readonly CompatFacts Pc = new("9.9.9", "Windows 11 25H2", "Processador X", "Marca", "Placa Y", "1.0 de 01/02/2026", [("Placa Z", "1.2.3")], 1, 2, false, false);

    [Fact]
    public void Nomes_da_pessoa_chaves_pastas_e_contas_ficam_de_fora()
    {
        var sensor = new SensorRow(1, "lastro:/intelcpu/0/temperature/0", SensorKind.Temperature, "F", "Peça secreta", "Processador", "Apelido da pessoa", false, false, 50, Quality.Good, 0, 3000, true);
        var fan = new ControlRow("nvml:abcd1234/control/0", "F", "Peça", "Ventoinha 1", "Nome dado", null, 30, 900, default, default, "Curva da pessoa", null, 0, 100, false, false, null, false, "nota", 2);
        var h = new ThermalLive(1, 1, 0, [sensor], [fan], null, false, 7, [new("Placa-mãe", false, @"Falhou em C:\Users\alguem\x para PC\alguem, S-1-5-21-1 e {0f8fad5b-d9cb-469f-a165-70867728950e}, eu@casa.com https://a.b/c")], [], []);
        var s = CompatReport.Write(Pc, h);
        foreach (var no in new[] { "Apelido", "Nome dado", "Curva", "nota", "abcd1234", "secreta", "alguem", "S-1-5", "0f8fad5b", "casa.com", "a.b/c" }) Assert.DoesNotContain(no, s);
        Assert.Contains("processador: 1 de 1 com leitura", s); Assert.Contains("Ventoinha 1: 900 RPM, aceita comando", s); Assert.Contains("Falhou em [removido]", s); Assert.Contains("Driver PawnIO: não instalado", s);
    }
    [Fact]
    public void Fonte_que_o_PC_nao_tem_nao_aparece_como_lendo_e_placa_integrada_conta_o_que_o_Windows_le()
    {
        var h = new ThermalLive(1, 1, 0, [], [], null, false, null, [new("Discos", true, "Lendo"), new("Interior", true, "Este PC não tem temperatura interna")], [], []);
        var s = CompatReport.Write(Pc with { GpuC = 51 }, h);
        Assert.Contains("Discos: lendo", s); Assert.Contains("Interior: Este PC não tem temperatura interna", s); Assert.DoesNotContain("Interior: lendo", s);
        Assert.Contains("placa de vídeo: lida pelo Windows", s); Assert.Contains("placa de vídeo: nenhuma", CompatReport.Write(Pc, h));
    }
    [Fact]
    public void Pc_sem_peca_conhecida_diz_isso_em_vez_de_inventar()
    {
        var s = CompatReport.Write(Pc with { Gpus = [], Maker = null, Model = null, Bios = null }, new(1, 1, 0, [], [], "motivo", false, null, [], [], []));
        Assert.Contains("Placa-mãe: não informado", s); Assert.Contains("processador: nenhuma", s); Assert.Contains("nenhuma que aceite comando", s); Assert.Contains("não respondeu", CompatReport.Write(Pc, null));
    }
}
