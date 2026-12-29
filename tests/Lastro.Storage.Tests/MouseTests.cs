using Lastro.Contracts;
using Xunit;

namespace Lastro.Storage.Tests;

/// <summary>As respostas são as que os projetos abertos citados em third_party/licencas capturaram em aparelhos de verdade, ou montadas no mesmo formato.</summary>
public class MouseTests
{
    private static byte[] F(string hex, int size = 0) { var b = Convert.FromHexString(hex.Replace(" ", "")); if (size > b.Length) Array.Resize(ref b, size); return b; }

    [Fact]
    public void CompX_pergunta_e_le_como_o_Kysona()
    {
        Assert.Equal(F("08 03 00 00 00 00 00 00 00 00 00 00 00 00 00 00 4A"), MouseTalk.CompXHere); Assert.Equal(F("08 04 00 00 00 00 00 00 00 00 00 00 00 00 00 00 49"), MouseTalk.CompXLevel);
        Assert.Equal(new MouseSay(95), MouseTalk.CompXSays(F("08 04 00 00 00 02 5F 00 0F F4", 17))); Assert.Equal(new MouseSay(60, true), MouseTalk.CompXSays(F("08 04 00 00 00 02 3C 01", 17)));
        Assert.Equal(new MouseSay(100), MouseTalk.CompXSays(F("08 04 00 00 00 02 64 01", 17))); // cheio no cabo não está carregando
        Assert.Null(MouseTalk.CompXSays(F("08 04", 17))); Assert.Null(MouseTalk.CompXSays(F("08 04 00 00 00 02 C8 00", 17))); Assert.Null(MouseTalk.CompXSays([]));
        Assert.Equal(new MouseSay(70), MouseTalk.CompXSays(F("09 04 00 00 00 02 07 00", 17), true)); Assert.Equal(new MouseSay(80, true), MouseTalk.CompXSays(F("09 04 00 00 0A 02 88 00", 17)));
        Assert.True(MouseTalk.CompXAwake(F("08 03 00 00 00 01 01 00 00 00 00 00 00 00 00 00 48"))); Assert.False(MouseTalk.CompXAwake(F("08 03 00 00 00 01 00 00 00 00 00 00 00 00 00 00 49")));
        Assert.Null(MouseTalk.CompXAwake(F("08 03 00 00 00 01 01 00 00 00 00 00 00 00 00 00 49"))); // soma errada
        Assert.True(MouseTalk.IsCompX(0x3554, 0xF58A, false, false)); Assert.False(MouseTalk.IsCompX(0x3554, 0xFA09, false, false)); Assert.False(MouseTalk.IsCompX(0x25A7, 1, false, false)); Assert.True(MouseTalk.IsCompX(0x25A7, 1, true, false)); Assert.True(MouseTalk.IsCompX(0x046A, 0x0330, false, false)); Assert.False(MouseTalk.IsCompX(0x046A, 1, true, true));
    }

    [Fact]
    public void Razer_soma_certo_e_nao_aceita_resposta_de_outra_pergunta()
    {
        var q = MouseTalk.RazerAsk(0x00B7, 0x80); Assert.Equal((91, 0x1F, 2, 7, 0x80, 2 ^ 7 ^ 0x80), (q.Length, q[2], q[6], q[7], q[8], q[89])); Assert.Equal(0xFF, MouseTalk.RazerAsk(0x7B, 0x84)[2]);
        var a = (byte[])q.Clone(); (a[1], a[10]) = (2, 0xE6); Assert.Equal((byte)0xE6, MouseTalk.RazerSays(a, 0x80)); Assert.Null(MouseTalk.RazerSays(a, 0x84)); a[1] = 1; Assert.Null(MouseTalk.RazerSays(a, 0x80));
        Assert.Equal(new MouseSay(90), MouseTalk.RazerLevel(0xE6, false)); Assert.Equal(new MouseSay(100), MouseTalk.RazerLevel(255, true)); Assert.Equal(MouseSay.Away, MouseTalk.RazerLevel(0, true));
        Assert.True(MouseTalk.IsRazer(0x1532, 0xB7)); Assert.False(MouseTalk.IsRazer(0x1532, 0x0084)); Assert.False(MouseTalk.IsRazer(0x1533, 0xB7));
    }

    [Fact]
    public void As_outras_marcas_leem_a_propria_resposta()
    {
        Assert.Equal(new MouseSay(80, true), MouseTalk.SteelSays(0x1830, F("50 00 01"))); Assert.Equal(new MouseSay(75), MouseTalk.SteelSays(0x1838, F("D2 10 00"))); Assert.Equal(new MouseSay(75, true), MouseTalk.SteelSays(0x183A, F("92 90 00")));
        Assert.Equal(MouseSay.Away, MouseTalk.SteelSays(0x1838, F("40 FF 00"))); Assert.Null(MouseTalk.SteelSays(0x1838, F("92 10 00"))); Assert.Equal(new MouseSay(64, true), MouseTalk.SteelSays(0x1890, F("D2 01 40"))); Assert.Null(MouseTalk.Steel(0x1038, 1));
        Assert.Equal(new MouseSay(53), MouseTalk.AsusSays(0x1AD0, F("03 12 07 00 00 35 02 14 FD 0E 00"))); Assert.Equal(new MouseSay(75, true), MouseTalk.AsusSays(0x18E5, F("12 07 00 00 03 00 00 00 00 01"))); Assert.Equal(MouseSay.Away, MouseTalk.AsusSays(0x1A1A, F("FF AA")));
        Assert.Equal(new MouseSay(96, true), MouseTalk.SinoSays(F("00 A1 00 02 02 00 83 01 60"))); Assert.Equal(MouseSay.Away, MouseTalk.SinoSays(F("00 A4 00 02 02 00 83 00 00"))); Assert.Null(MouseTalk.SinoSays(F("00 A0 00 02 02 00 83 00 60")));
        Assert.Equal(new MouseSay(90), MouseTalk.BekenSays(0xFA60, F("03 10 40 01 09"))); Assert.Equal(new MouseSay(9), MouseTalk.BekenSays(0xFA60, F("03 45 40 01 09"))); Assert.Equal(new MouseSay(50, true), MouseTalk.BekenSays(0xFA60, F("03 45 40 03 32"))); Assert.Null(MouseTalk.BekenSays(0xFA60, F("03 45 01 00 00"))); Assert.Equal(new MouseSay(75), MouseTalk.BekenSays(0xFA60, F("03 00 40 73 00")));
        Assert.Equal(new MouseSay(42, true), MouseTalk.HyperXSays(0x03F0, F("51 02 2A 01 00 00"))); Assert.Equal(MouseSay.Away, MouseTalk.HyperXSays(0x03F0, F("53 01 00 00 00 00"))); Assert.Equal(new MouseSay(66), MouseTalk.HyperXSays(0x0951, F("51 00 00 03 42 02"))); Assert.Null(MouseTalk.HyperXSays(0x0951, F("51 00 02 EC 05 00")));
        Assert.All(new Func<MouseSay?>[] { () => MouseTalk.SteelSays(0x1830, []), () => MouseTalk.AsusSays(0x1A1A, []), () => MouseTalk.SinoSays([]), () => MouseTalk.BekenSays(0xFA60, []), () => MouseTalk.HyperXSays(0x03F0, []) }, f => Assert.Null(f()));
    }

    [Theory]
    [InlineData("2.4G Wireless Receiver", true, "Mouse sem fio")] [InlineData("Kysona Mars SE", false, "Kysona Mars SE")] [InlineData("ATK 4K Dongle", true, "ATK 4K Dongle")] [InlineData("USB Receiver", true, "Mouse sem fio")] [InlineData("USB Optical Mouse", false, "USB Optical Mouse")] [InlineData("", false, "Mouse sem fio")]
    public void Nome_que_nao_diz_nada_vira_um_que_se_entende(string product, bool air, string name) { Assert.Equal(air, MouseTalk.SaysWireless(product)); Assert.Equal(name, MouseTalk.Name(product)); }

    private static WirelessBattery B(int? pct, bool charging = false, int age = 0, string? word = null) => new("m", "Mouse", "mouse", pct, word, charging, age);

    [Fact]
    public void Sem_numero_aparece_um_traco_e_o_motivo_nunca_um_numero()
    {
        var b = new WirelessBattery("m", "Mouse sem fio", "mouse", null, null, false, Note: "sem resposta agora"); Assert.Equal("sem resposta agora", b.Full);
        var i = Assert.Single(TaskbarText.Items(new UserPrefs { BarBatteries = true, BarNet = false }, null, null, [b])); Assert.Equal(("–", 0.0, false), (i.Text, i.Level, i.Charging));
    }

    [Fact]
    public void Avisa_uma_vez_com_pouca_e_uma_vez_cheia()
    {
        var n = new BatteryNotices(); string? Say(WirelessBattery b) => n.Next([b])?.Title;
        Assert.Null(Say(B(16))); Assert.Equal("Pouca bateria", Say(B(15))); Assert.Null(Say(B(15))); Assert.Null(Say(B(9))); Assert.Null(Say(B(16))); Assert.Null(Say(B(15))); // oscilar em volta do limite não repete
        Assert.Null(Say(B(20, true))); Assert.Null(Say(B(99, true))); Assert.Equal("Bateria cheia", Say(B(100))); Assert.Null(Say(B(100))); Assert.Null(Say(B(98))); Assert.Null(Say(B(100)));
        Assert.Null(Say(B(50))); Assert.Equal("Pouca bateria", Say(B(14)));
    }

    [Fact]
    public void Nao_avisa_por_leitura_velha_sem_numero_carregando_ou_cheia_desde_o_comeco()
    {
        var n = new BatteryNotices(); Assert.Null(n.Next([B(5, age: 6)])); Assert.Null(n.Next([B(null)])); Assert.Null(n.Next([B(5, true)])); Assert.Null(new BatteryNotices().Next([B(100)]));
        Assert.Equal("Pouca bateria", new BatteryNotices().Next([B(null, word: "vazia")])?.Title); Assert.Null(new BatteryNotices().Next([B(null, word: "baixa")]));
    }
}
