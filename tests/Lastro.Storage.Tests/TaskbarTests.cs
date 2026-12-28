using Lastro.Contracts;
using Xunit;

namespace Lastro.Storage.Tests;

public class TaskbarTests
{
    // Barra de 1920: Iniciar, busca e apps à esquerda, relógio a partir de 1694
    private static readonly (int, int)[] Left = [(0, 43), (43, 75), (75, 363)];

    [Fact] public void Fica_colado_ao_relogio() => Assert.Equal(1694 - 4 - 300, TaskbarText.Spot(Left, 0, 1694, 300, 4));
    [Fact] public void Pula_o_clima_que_fica_antes_do_relogio() => Assert.Equal(1540 - 4 - 300, TaskbarText.Spot([.. Left, (1540, 1694)], 0, 1694, 300, 4));
    [Fact] public void Com_a_barra_cheia_nao_cabe() => Assert.Null(TaskbarText.Spot([(0, 1500)], 0, 1694, 300, 4));
    [Fact] public void Usa_o_vao_da_esquerda_quando_o_da_direita_e_pequeno() => Assert.Equal(796, TaskbarText.Spot([(1100, 1500)], 0, 1694, 300, 4));
    [Fact] public void Pecas_sobrepostas_contam_uma_vez() => Assert.Equal(1396, TaskbarText.Spot([(100, 1200), (300, 900)], 0, 1700, 300, 4));
    [Fact] public void Relogio_nao_conta_como_peca_da_esquerda() => Assert.Equal(1390, TaskbarText.Spot([.. Left, (1694, 1800)], 0, 1694, 300, 4));

    [Fact] public void Bateria_vira_texto_e_nivel()
    {
        var i = Assert.Single(TaskbarText.Items(new UserPrefs(), null, null, [new("a", "Mouse", "mouse", 77, null, true)]));
        Assert.Equal(("77%", .77, true), (i.Text, i.Level, i.Charging));
    }
    [Theory] [InlineData("cpu", false)] [InlineData("cpu", true)] [InlineData("mouse", false)] [InlineData("mouse", true)] [InlineData("baixa", false)] [InlineData("baixa", true)] [InlineData("envia", false)] [InlineData("envia", true)]
    public void A_cor_nunca_da_salto(string kind, bool light)
    {
        for (var v = 0; v < 1000; v++)
        {
            uint a = BarColors.Of(kind, v / 1000.0, light), b = BarColors.Of(kind, (v + 1) / 1000.0, light);
            foreach (var sh in new[] { 0, 8, 16 }) Assert.InRange(Math.Abs((int)(a >> sh & 255) - (int)(b >> sh & 255)), 0, 6);
        }
    }
    [Fact] public void Quente_e_vazio_ficam_vermelhos_frio_e_cheio_nao()
    {
        static bool Red(uint c) => (c >> 16 & 255) > 2 * (c >> 8 & 255);
        Assert.True(Red(BarColors.Of("cpu", .94, false)) && Red(BarColors.Of("mouse", .05, false)));
        Assert.False(Red(BarColors.Of("cpu", .25, false)) || Red(BarColors.Of("mouse", .9, false)));
        Assert.Equal((0, 1), (BarColors.Urgent("mouse", .5), BarColors.Urgent("mouse", .1)));
        Assert.Equal((0, 1), (BarColors.Urgent("gpu", .5), BarColors.Urgent("gpu", .9)));
    }
    [Fact] public void Internet_aparece_com_o_gravador_e_sai_quando_desligada()
    {
        var l = new LiveReply(0, null, null, null, 87.44, null, null, null, null, 0, null);
        var i = TaskbarText.Items(new UserPrefs(), l, null, []);
        Assert.Equal(["baixa", "envia"], i.Select(x => x.Kind)); Assert.Equal(("87,4", "–"), (i[0].Text, i[1].Text)); Assert.All(i, x => Assert.Equal("Mbps", x.Unit));
        Assert.Empty(TaskbarText.Items(new UserPrefs(BarNet: false), l, null, []));
        Assert.Equal((0, 0), (BarColors.Urgent("baixa", 1), BarColors.Urgent("envia", 0)));
    }
    [Theory] [InlineData(0, "0,0")] [InlineData(99.94, "99,9")] [InlineData(99.96, "100")] [InlineData(940.6, "941")] [InlineData(25000, "9999")]
    public void Velocidade_cabe_sempre_em_quatro_sinais(double v, string s) => Assert.Equal(s, TaskbarText.Speed(v));
    [Fact] public void O_anel_da_internet_vai_de_vazio_a_cheio() { Assert.Equal((0, 1), (TaskbarText.Fill(0), TaskbarText.Fill(5000))); Assert.InRange(TaskbarText.Fill(30), .45, .55); }
    [Fact] public void Internet_primeiro_e_todos_com_a_palavra_embaixo()
    {
        var l = new LiveReply(0, null, 40, null, 1, 2, null, null, null, 0, null);
        var i = TaskbarText.Items(new UserPrefs(), l, null, [new("a", "Mouse", "mouse", 77, null, true)]);
        Assert.Equal(["baixa", "envia"], i.Take(2).Select(x => x.Kind)); Assert.Equal("Mouse", i[^1].Unit); Assert.All(i, x => Assert.NotEmpty(x.Unit));
    }
    [Fact] public void Sem_gravador_nao_inventa_temperatura() => Assert.Empty(TaskbarText.Items(new UserPrefs(), null, null, []));
    [Fact] public void Idade_aparece_so_quando_importa()
    {
        var b = new WirelessBattery("a", "Mouse", "mouse", 77, null, false);
        Assert.Equal("77 %", b.Full);
        Assert.Equal("77 %, lida há 12 min", (b with { AgeMin = 12 }).Full);
    }

    [Fact] public void Pergunta_do_receptor_tem_o_formato_do_protocolo() =>
        Assert.Equal("1101000B10040000000000000000000000000000", Convert.ToHexString(HidPp.Ask(1, 0, 0, 0x10, 0x04)));
    [Fact] public void Resposta_de_outra_conversa_e_ignorada()
    {
        var ask = HidPp.Ask(1, 6, 1); var got = new byte[20]; (got[0], got[1], got[2], got[3], got[4]) = (0x11, 1, 6, 0x1B, 77);
        Assert.Equal(77, HidPp.Answer(got, ask)![0]);
        got[3] = 0x1A; Assert.Null(HidPp.Answer(got, ask)); // marca de outro programa
        got[3] = 0x1B; got[1] = 2; Assert.Null(HidPp.Answer(got, ask)); // outro aparelho
        (got[1], got[2], got[3], got[4]) = (1, 0xFF, 6, 0x1B); Assert.Empty(HidPp.Answer(got, ask)!); // recusou
    }
    [Fact] public void Le_porcentagem_e_carga()
    {
        Assert.Equal((77, "média", false), HidPp.Reading(HidPp.Unified, [77, 4, 0]));
        Assert.Equal((null, "baixa", true), HidPp.Reading(HidPp.Unified, [0, 2, 1])); // só faixas: zero não vira 0 %
        Assert.Equal((50, null, true), HidPp.Reading(HidPp.Level, [50, 20, 1]));
        Assert.Null(HidPp.Reading(HidPp.Unified, []));
    }
}

public class AppleBudsTests
{
    [Fact] public void Le_o_lado_em_uso_e_o_modelo()
    {
        var n = AppleBuds.Decode(Convert.FromHexString("071901242022F98F100005"))!;
        Assert.Equal((0x2024, 90, null, null, 90), (n.Model, n.Left, n.Right, n.Case, n.Percent));
        Assert.Equal("esquerdo 90 %", n.Detail);
    }
    [Fact] public void Quem_anuncia_troca_a_ordem_dos_lados()
    {
        var n = AppleBuds.Decode(Convert.FromHexString("071901242002F98F100005"))!;
        Assert.Equal((null, 90), (n.Left, n.Right));
    }
    [Fact] public void Vale_o_menor_dos_dois() => Assert.Equal(40, AppleBuds.Decode(Convert.FromHexString("0719012420224A05100005"))!.Percent);
    [Fact] public void O_que_carrega_no_estojo_nao_puxa_o_numero()
    {
        var n = AppleBuds.Decode(Convert.FromHexString("0719012420225915100005"))!; // esquerdo 90 carregando, direito 50
        Assert.Equal((90, 50, 50, true, false), (n.Left, n.Right, n.Case, n.LeftCharging, n.Charging));
        Assert.Equal(50, n.Percent);
    }
    [Theory] [InlineData("")] [InlineData("1005031C2B")] [InlineData("0701")] [InlineData("071907242022F98F10")]
    public void Outro_anuncio_e_ignorado(string hex) => Assert.Null(AppleBuds.Decode(Convert.FromHexString(hex)));
    [Fact] public void Sem_nenhum_lado_nao_ha_numero() => Assert.Null(AppleBuds.Decode(Convert.FromHexString("071901242022FFFF100005"))!.Percent);
    [Theory] [InlineData(@"BTHENUM\{0000110C-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2024\7&1", 0x2024)] [InlineData(@"BTHENUM\DEV_001122334455\8", 0)] [InlineData("VID&0001004C_PID&", 0)]
    public void Modelo_vem_do_caminho(string id, int model) => Assert.Equal(model, Wireless.Model(id));
}
