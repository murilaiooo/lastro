using System.Text;
using Lastro.Core.Machine;

namespace Lastro.Core.Tests;

public sealed class MachineTests
{
    private static byte[] Struct(int type, int len, Action<byte[]> fill, params string[] texts)
    {
        var b = new byte[len]; b[0] = (byte)type; b[1] = (byte)len; fill(b);
        return [.. b, .. texts.SelectMany(t => Encoding.Latin1.GetBytes(t).Append((byte)0)), .. texts.Length == 0 ? new byte[] { 0, 0 } : [0]];
    }
    private static void W(byte[] b, int at, int v) => BitConverter.GetBytes((ushort)v).CopyTo(b, at);
    private static byte[] Raw(params byte[][] s) { var t = s.SelectMany(x => x).ToArray(); return [0, 3, 6, 0, .. BitConverter.GetBytes(t.Length), .. t]; }

    [Fact]
    public void Ficha_da_bios_traz_placa_caches_e_pentes_sem_numero_de_serie()
    {
        var b = Smbios.Read(Raw(
            Struct(0, 24, x => { x[4] = 1; x[5] = 2; x[8] = 3; }, "Marca B", "7.10", "05/20/2026"),
            Struct(2, 15, x => { x[4] = 1; x[5] = 2; x[7] = 3; }, "Marca P", "Placa X", "SERIE-SECRETA"),
            Struct(4, 48, x => { x[4] = 1; x[0x23] = 16; x[0x25] = 32; }, "AM5"),
            Struct(7, 27, x => { W(x, 5, 0x180); W(x, 9, 1280); }), Struct(7, 27, x => { W(x, 5, 0x181); W(x, 9, 16384); }),
            Struct(7, 27, x => { W(x, 5, 0x182); W(x, 9, 0x8000 | 1024); }),
            Struct(16, 23, x => { x[5] = 3; BitConverter.GetBytes(0x8000000u).CopyTo(x, 7); W(x, 0xD, 4); }),
            Struct(17, 40, x => { W(x, 0xC, 16384); x[0x10] = 1; x[0x12] = 0x22; W(x, 0x15, 4800); x[0x17] = 2; x[0x18] = 3; x[0x1A] = 4; W(x, 0x20, 6000); W(x, 0x26, 1350); }, "DIMM 1", "Marca M", "SERIE-SECRETA", "KIT-6000"),
            Struct(17, 40, x => { x[0x10] = 1; }, "DIMM 2"), Struct(127, 4, _ => { })))!;
        Assert.Equal(("Marca P", "Placa X", "7.10", "AM5", 16, 32), (b.Maker, b.Model, b.BiosVersion, b.Socket, b.Cores, b.Threads));
        Assert.Equal((1280, 16384, 65536), (b.L1Kb, b.L2Kb, b.L3Kb)); // 1024 blocos de 64 KB
        Assert.Equal((4, 131072L), (b.Slots, b.MaxMemoryMb));
        Assert.Equal(new MemoryStick("DIMM 1", 16384, "DDR5", "Marca M", "KIT-6000", 4800, 6000, 1.35), Assert.Single(b.Memory));
        Assert.DoesNotContain("SECRETA", System.Text.Json.JsonSerializer.Serialize(b));
    }
    [Fact]
    public void Ficha_cortada_ou_absurda_nao_derruba()
    {
        Assert.Null(Smbios.Read([]));
        Assert.Null(Smbios.Read([0, 3, 6, 0, 255, 255, 0, 0, 1, 1, 1, 1]));
        var ok = Raw(Struct(17, 40, x => W(x, 0xC, 16384), "A"));
        for (var n = 8; n < ok.Length; n++) { var cut = ok[..n]; BitConverter.GetBytes(n - 8).CopyTo(cut, 4); _ = Smbios.Read(cut); }
    }

    private static byte[] Page(params (byte Id, uint Raw)[] a) { var p = new byte[512]; for (var i = 0; i < a.Length; i++) { p[2 + i * 12] = a[i].Id; BitConverter.GetBytes(a[i].Raw).CopyTo(p, 7 + i * 12); } return p; }
    [Fact]
    public void Nota_do_disco_sai_do_que_ele_informa()
    {
        var good = DiskHealth.Read(false, Page((5, 0), (9, 20260), (0xC5, 0), (0xC6, 0), (0xC7, 3)))!;
        Assert.Equal((20260L, 3L, Health.Good), (good.Hours, good.CableErrors, DiskHealth.Of(good).Level));
        Assert.Equal(Health.Watch, DiskHealth.Of(DiskHealth.Read(false, Page((5, 0), (0xC5, 1)))).Level);
        Assert.Contains("1 setor esperando", DiskHealth.Of(DiskHealth.Read(false, Page((0xC5, 1)))).Why);
        Assert.Equal(Health.Bad, DiskHealth.Of(DiskHealth.Read(true, Page((5, 0)))).Level);
        Assert.Equal(Health.Unknown, DiskHealth.Of(DiskHealth.Read(false, Page((9, 100)))).Level); // sem os contadores não existe "bom"
        Assert.Null(DiskHealth.Read(false, new byte[512])); Assert.Null(DiskHealth.Read(false, new byte[10]));
        Assert.Null(DiskHealth.Read(false, Page((9, 0xFFFFFF00)))!.Hours);
        Assert.Equal((Health.Good, Health.Watch, Health.Watch, Health.Unknown), (DiskHealth.Of(3, 0).Level, DiskHealth.Of(3, 2).Level, DiskHealth.Of(100, 0).Level, DiskHealth.Of(null, null).Level));
    }

    private const string Table = "\r   - \r   \\ \rNome                 ID                Versão    Disponível Origem\r\n----------------------------------------------------------------------\r\nEditor de Exemplo®   Exemplo.Editor    1.0.2     1.1        winget\r\nJogo                 Exemplo.Jogo      < 17.4    17.4       winget\r\nSem Versão           Exemplo.Sem       Unknown   3.0        winget\r\nLoja                 Exemplo.Loja      1.0       2.0        msstore\r\n4 atualizações disponíveis.\r\n";
    [Fact]
    public void Tabela_do_winget_e_lida_em_qualquer_idioma()
    {
        var r = Winget.Read(Table)!;
        Assert.Equal([new("Editor de Exemplo®", "Exemplo.Editor", "1.0.2", "1.1"), new("Jogo", "Exemplo.Jogo", "< 17.4", "17.4"), new("Sem Versão", "Exemplo.Sem", null, "3.0")], r.Items);
        Assert.Equal(1, r.Unread);
        Assert.Null(Winget.Read("Falha ao abrir a fonte")); Assert.Null(Winget.Read(""));
    }
    [Fact]
    public void Id_cortado_ou_com_comando_nao_vira_instalacao()
    {
        Assert.False(Winget.ValidId("Exemplo.Edi…")); Assert.False(Winget.ValidId("A.B --override x")); Assert.False(Winget.ValidId("--all")); Assert.True(Winget.ValidId("Notepad++.Notepad++"));
    }
    [Fact]
    public void Firmware_e_promessas_ficam_de_fora()
    {
        Assert.NotNull(Winget.Refused("Nvidia.DisplayPortFirmwareUpdater", "")); Assert.NotNull(Winget.Refused("Nvidia.UEFIFirmwareUpdater50xx", "")); Assert.NotNull(Winget.Refused("IObit.DriverBooster", "Driver Booster 13"));
        Assert.Null(Winget.Refused("Git.Git", "Git")); Assert.NotNull(Winget.Care("namazso.PawnIO"));
        Assert.True(Winget.Outcome(0).Ok); Assert.False(Winget.Outcome(unchecked((int)0x8A150011)).Ok); Assert.Contains("Cancelado", Winget.Outcome(1602).Text);
    }
    [Fact]
    public void Driver_oferecido_so_vale_para_peca_presente_e_mais_novo()
    {
        InstalledDriver net = new("Rede", "Net", "Marca", "1", new(2025, 1, 1), 0, [@"PCI\VEN_1&DEV_2"]), none = new("Leitor", "", "", null, null, 28, [@"USB\X"]);
        OfferedDriver O(string id, int year, string title = "t") => new("u", title, "Marca", "m", new(year, 1, 1), id);
        Assert.Empty(Drivers.Useful([O(@"pci\ven_9", 2026), O(@"pci\ven_1&dev_2", 2019), O(@"pci\ven_1&dev_2", 2026, "Marca - Firmware - 2")], [net, none]));
        Assert.Equal(2, Drivers.Useful([O(@"pci\ven_1&dev_2", 2026), O(@"usb\x", 2012)], [net, none]).Count);
        Assert.Null(Drivers.Trouble(0)); Assert.Equal("Sem driver instalado", Drivers.Trouble(28)); Assert.StartsWith("https://", Drivers.Site("NVIDIA"));
    }

    [Fact]
    public void Nvidia_so_vale_com_nome_identico_e_endereco_dela()
    {
        const string xml = "<R><LookupValue ParentID=\"131\"><Name>NVIDIA GeForce RTX 5060 Ti</Name><Value>1076</Value></LookupValue><LookupValue ParentID=\"131\"><Name>NVIDIA GeForce RTX 5060</Name><Value>1078</Value></LookupValue></R>";
        Assert.Equal(("131", "1078"), Nvidia.Product(xml, "GeForce RTX 5060")); Assert.Null(Nvidia.Product(xml, "GeForce RTX 5060 Laptop GPU")); Assert.Null(Nvidia.Product("<html>", "x"));
        string J(string url) => """{"IDS":[{"downloadInfo":{"Version":"621.47","ReleaseDateTime":"Tue%20Dec%2015%2C%202026","DetailsURL":"URL"}}]}""".Replace("URL\"}", url + "\"}");
        Assert.Equal(new LatestDriver("621.47", new(2026, 12, 15), "https://www.nvidia.com/d/1"), Nvidia.Latest(J("https://www.nvidia.com/d/1")));
        Assert.Null(Nvidia.Latest(J("https://nvidia.com.exemplo.net/x"))!.Page); Assert.Null(Nvidia.Latest("{}")); Assert.Null(Nvidia.Latest("""{"IDS":[]}"""));
        Assert.True(Nvidia.Newer("621.47", "616.02")); Assert.False(Nvidia.Newer("621.47", "621.47"));
    }

    [Fact]
    public void Winget_com_uma_fonte_so_nao_tem_a_ultima_coluna()
    {
        var r = Winget.Read("Name       Id              Version  Available\r\n---------------------------------------------\r\nEditor     Exemplo.Editor  1.0      1.1\r\nOutro Um   Exemplo.Outro   Unknown  2.0\r\n2 upgrades available.\r\n");
        Assert.NotNull(r); Assert.Equal(0, r.Unread);
        Assert.Equal([new("Editor", "Exemplo.Editor", "1.0", "1.1"), new("Outro Um", "Exemplo.Outro", null, "2.0")], r.Items);
    }

    // O formato do registro, com valores de exemplo: meteoro duplo, devagar, brilho máximo, nos dois conectores
    private static byte[] Light()
    {
        var r = new byte[761]; r[0] = 0x52;
        foreach (var z in new[] { 1, 11, 21, 64, 84, 94, 104, 114, 124, 134, 144, 154, 164, 174 }) (r[z], r[z + 4], r[z + 8]) = (1, 0x2A, 0x80);
        foreach (var z in new[] { 31, 42, 74 }) { byte[] x = [17, 10, 200, 30, 0x28, 10, 200, 30, 0]; x.CopyTo(r, z); }
        (r[41], r[52], r[78], r[82], r[83], r[58]) = (100, 100, 0xA8, 1, 4, 12); return r;
    }
    [Fact]
    public void O_tamanho_da_fila_de_luzes_so_muda_quando_pedido()
    {
        var old = Light(); Assert.Equal(100, LedBoard.Lights(old));
        var same = LedBoard.Apply(old, new(7, Rainbow: true)); Assert.Equal((100, 100), (LedBoard.Lights(same), LedBoard.Lights(same, 2)));
        var less = LedBoard.Apply(old, new(7, Rainbow: true, Lights: 16)); Assert.Equal((16, 16), (LedBoard.Lights(less), LedBoard.Lights(less, 2)));
        var one = LedBoard.Apply(old, new(7, Rainbow: true, Zone: 2, Lights: 16)); Assert.Equal((100, 16), (LedBoard.Lights(one), LedBoard.Lights(one, 2)));
        Assert.Equal(100, LedBoard.Lights(LedBoard.Apply(old, new(7, Lights: 900))));
        Assert.True(LedBoard.Known(less));
    }
    /// <summary>Tempos lidos no vídeo do PC de referência, no devagar, com a placa ajustada para 100 luzes e ventoinhas de 8.</summary>
    [Fact]
    public void O_meteoro_desenhado_anda_como_no_video()
    {
        static int On(int fan, double t, double strand = 12.5) => LightPreview.Frame(new(7, 0, 255, 0, 0), t, 8, null, fan, strand).Max(c => c.G);
        Assert.True(On(0, .3) > 150); Assert.True(On(1, .3) < 5);            // primeira ventoinha
        Assert.True(On(1, .9) > 150); Assert.True(On(0, 1.0) < 5);           // desce para a segunda
        foreach (var t in new[] { 2.0, 4, 6.5 }) Assert.True(On(0, t) + On(1, t) < 5); // quase seis segundos apagada
        Assert.True(On(0, 7.4) > 150);                                       // e volta
        Assert.True(Enumerable.Range(20, 60).All(i => On(0, i * .1, 2) + On(1, i * .1, 2) > 60)); // fila do tamanho certo não tem pausa
        var top = LightPreview.Frame(new(26, Speed: 0), 1, 8, null, 0, 12.5); var next = LightPreview.Frame(new(26, Speed: 0), 2.41, 8, null, 1, 12.5); // o arco-íris chega 1,4 s depois
        Assert.All(top.Zip(next), x => Assert.InRange(Math.Abs(x.First.R - x.Second.R) + Math.Abs(x.First.G - x.Second.G) + Math.Abs(x.First.B - x.Second.B), 0, 12));
    }
    // Segundos lidos nos quadros do vídeo, efeito no devagar: quando a ventoinha está acesa e quando está apagada
    [Theory]
    [InlineData(17, 0, 12.5, .8, 2.6)] [InlineData(17, 1, 12.5, 1.6, 3.5)]   // meteoro duplo
    [InlineData(2, 0, 12.5, 1.4, 3.05)] [InlineData(2, 1, 12.5, 4.7, 3.05)]  // respiração: volta a cada 3,35 s
    [InlineData(15, 0, 12.5, 1.5, 4.5)] [InlineData(15, 1, 12.5, 2, 5)]      // anel de cores
    [InlineData(23, 0, 2, 1.2, 3.4)] [InlineData(23, 1, 2, 3, 1)]            // onda de cor
    [InlineData(21, 0, 12.5, 1, 4)] [InlineData(21, 1, 12.5, 5.5, 4)]        // pulso de cor
    [InlineData(16, 0, 12.5, .5, 5)] [InlineData(16, 1, 12.5, 1.5, .1)]      // planetas
    [InlineData(20, 0, 2, 1.1, .1)] [InlineData(20, 1, 2, 2.1, 1)]           // relógio
    [InlineData(27, 0, 12.5, .4, 2)] [InlineData(27, 1, 12.5, .9, 3)]        // vaivém
    [InlineData(3, 0, 12.5, 1.6, .8)] [InlineData(3, 1, 12.5, 3.2, 2.4)]     // piscar
    public void Cada_efeito_desenhado_acende_e_apaga_como_no_video(int effect, int fan, double strand, double lit, double dark)
    {
        int At(double t) => LightPreview.Frame(new(effect, 0, 255, 0, 0), t, 8, null, fan, strand).Max(c => Math.Max(c.R, Math.Max(c.G, c.B)));
        Assert.True(At(lit) > 120, $"aceso {At(lit)}"); Assert.True(At(dark) < 8, $"apagado {At(dark)}");
    }
    [Theory] // o meteoro com 16 luzes voltou a cada 1,27 s, 0,90 s e 0,56 s
    [InlineData(0, 1.27)] [InlineData(1, .9)] [InlineData(2, .56)]
    public void Velocidades_do_meteoro_batem_com_o_video(int speed, double period)
    {
        var first = Enumerable.Range(1, 5000).Select(i => i * .001).First(t => LightPreview.Frame(new(7, Speed: speed, Rainbow: true), t, 8, null, 0, 2)[0] is var c && c.G > 40); // a segunda volta é laranja
        Assert.InRange(first, period * .95, period * 1.05);
    }
    [Fact]
    public void Opcoes_que_a_placa_ignora_nao_aparecem()
    {
        Assert.False(LedBoard.Effect(17)!.Color); Assert.False(LedBoard.Effect(4)!.Rainbow); Assert.Null(LedBoard.Effect(38)); // no vídeo: ignorou o verde, ficou apagado, ficou parado
        Assert.All(LightPreview.Frame(new(18, 0, 255, 0, 0), 1.6, 8, null, 0, 12.5), c => Assert.Equal((0, 255, 0), (c.R, c.G, c.B)));
    }
    [Fact]
    public void Luzes_leem_o_estado_da_placa() => Assert.Equal(new LightSetup(17, 10, 200, 30, 0, 10, true, 0), LedBoard.Read(Light()));
    [Fact]
    public void Luzes_so_mudam_o_que_foi_escolhido()
    {
        var a = Light(); var r = LedBoard.Apply(a, new(7, 1, 2, 3, 2, 5, false, 1)); Assert.Equal(185, r.Length);
        for (var i = 0; i < 185; i++) if (i is < 31 or > 39) Assert.Equal(a[i], r[i]);
        Assert.Equal([7, 1, 2, 3, 2 | 5 << 2, 1, 2, 3, 0x80, 0, 100], r[31..42]);
        var all = LedBoard.Apply(a, new(1, 9, 8, 7)); foreach (var z in new[] { 1, 31, 42, 74, 134 }) { Assert.Equal(1, all[z]); Assert.Equal(9, all[z + 1]); }
        Assert.Equal(new LightSetup(1, 9, 8, 7), LedBoard.Read(all)); Assert.Equal((100, 100, 4, 12, 0), (all[41], all[52], all[83], all[58], all[184]));
        Assert.Equal(1, LedBoard.Apply(a, new(1), true)[184]); Assert.True(LedBoard.Same(LedBoard.Apply(a, new(1), true), LedBoard.Apply(a, new(1))));
        Assert.Equal(0x80, LedBoard.Apply(a, new(26))[78] & 0x80); Assert.Equal(0, all[78] & 0x80);
    }
    [Theory, InlineData(0, 0x53), InlineData(31, 200), InlineData(35, 0x7C), InlineData(184, 7), InlineData(300, 1)]
    public void Registro_estranho_nunca_e_escrito(int at, byte v)
    {
        var a = Light(); a[at] = v; Assert.False(LedBoard.Known(a)); Assert.Null(LedBoard.Read(a)); Assert.Throws<InvalidDataException>(() => LedBoard.Apply(a, new()));
        Assert.False(LedBoard.Known(a.AsSpan(0, 100)));
    }
    [Fact]
    public void Efeito_que_a_placa_nao_faz_nunca_vai_para_ela()
    {
        foreach (var e in LedBoard.Effects.Where(e => e.Live)) Assert.Throws<ArgumentOutOfRangeException>(() => LedBoard.Apply(Light(), new(e.Id)));
        Assert.Throws<ArgumentOutOfRangeException>(() => LedBoard.Apply(Light(), new(37)));
        Assert.Equal(LedBoard.Effects.Length, LedBoard.Effects.Select(e => e.Id).Distinct().Count()); Assert.All(LedBoard.Mixed, i => Assert.False(LedBoard.Effect(i)!.Live));
    }
    [Fact]
    public void Desenho_das_luzes_segue_cor_e_brilho()
    {
        Assert.All(LightPreview.Frame(new(1, 200, 100, 50, 1, 5), 3, 12), c => Assert.Equal((100, 50, 25), (c.R, c.G, c.B)));
        Assert.All(LightPreview.Frame(new(0, 255, 255, 255), 3, 12), c => Assert.Equal((0, 0, 0), (c.R, c.G, c.B)));
        foreach (var e in LedBoard.Effects.Where(e => e.Id is not (0 or 1))) Assert.Contains(Enumerable.Range(1, 60), i => !LightPreview.Frame(new(e.Id, 0, 255, 0), i * .1, 12).SequenceEqual(LightPreview.Frame(new(e.Id, 0, 255, 0), 0, 12)));
        foreach (var e in LedBoard.Effects) for (var i = 0; i < 200; i++) Assert.All(LightPreview.Frame(new(e.Id, 0, 255, 0, 2, 0), i * .07, 12), c => Assert.Equal(0, c.R + c.G + c.B));
        Assert.Equal((0, 0, 255), LedBoard.Heat(30)); Assert.Equal((255, 0, 0), LedBoard.Heat(95));
    }

    [Fact]
    public void Aviso_de_disco_sai_so_quando_piora()
    {
        var k = new Dictionary<string, Health>(); Verdict V(Health h) => new(h, "x");
        Assert.Empty(DiskHealth.Worse(k, [("A", V(Health.Good)), ("B", V(Health.Unknown))]));
        Assert.Single(DiskHealth.Worse(k, [("A", V(Health.Watch))])); Assert.Empty(DiskHealth.Worse(k, [("A", V(Health.Watch))]));
        Assert.Empty(DiskHealth.Worse(k, [("A", V(Health.Unknown))])); Assert.Empty(DiskHealth.Worse(k, [("A", V(Health.Good)), ("A", V(Health.Unknown))]));
        Assert.Empty(DiskHealth.Worse(k, [("A", V(Health.Watch)), ("A", V(Health.Good))]));
        Assert.Equal(Health.Bad, Assert.Single(DiskHealth.Worse(k, [("A", V(Health.Bad))])).Now.Level);
        Assert.Empty(DiskHealth.Worse(k, [("A", V(Health.Good))])); Assert.Single(DiskHealth.Worse(k, [("A", V(Health.Watch))]));
        Assert.Single(DiskHealth.Worse(k, [("C", V(Health.Bad))]));
    }

    [Theory]
    [InlineData("32.0.16.2147", "621.47")]
    [InlineData("31.0.15.5222", "552.22")]
    [InlineData("10.0.1", null)]
    [InlineData(null, null)]
    public void Versao_do_windows_vira_a_da_nvidia(string? win, string? card) => Assert.Equal(card, Nvidia.FromWindows(win));

    [Theory]
    [InlineData("https://us.download.nvidia.com/Windows/621.47/a.exe", true)]
    [InlineData("http://us.download.nvidia.com/a.exe", false)]
    [InlineData("https://us.download.nvidia.com.mau.com/a.exe", false)]
    [InlineData("https://us.download.nvidia.com@mau.com/a.exe", false)]
    [InlineData("https://us.download.nvidia.com:8443/a.exe", false)]
    [InlineData("https://us.download.nvidia.com/a.zip", false)]
    [InlineData("https://us.download.nvidia.com/a.exe?x=1", false)]
    public void Instalador_so_do_servidor_da_nvidia(string url, bool ok) => Assert.Equal(ok, Nvidia.FileOf(url) is not null);

    [Fact]
    public void Luz_por_luz_usa_o_formato_da_placa_e_nunca_grava()
    {
        var a = Light(); a[184] = 1; Assert.False(LedBoard.Opened(a)); var r = LedBoard.Open(a);
        Assert.True(LedBoard.Known(r)); Assert.True(LedBoard.Opened(r)); Assert.Equal(0, r[184]); Assert.Equal((0x25, 0xBF, 40, 40), (r[74], r[82], r[41], r[52]));
        var back = LedBoard.Apply(r, new(7, 1, 2, 3, Lights: 100)); Assert.False(LedBoard.Opened(back)); Assert.Equal((7, 100, 100), (back[74], back[41], back[52]));
        var one = new (byte, byte, byte)[40]; var two = new (byte, byte, byte)[40]; one[0] = (1, 2, 3); one[39] = (4, 5, 6); two[0] = (7, 8, 9); two[39] = (10, 11, 12);
        var p = LedBoard.Picture(one, two); Assert.Equal(725, p.Length); Assert.Equal([0x53, 0x25, 0x06, 0, 0], p[..5]);
        Assert.Equal([1, 2, 3], p[11..14]); Assert.Equal([4, 5, 6, 7, 8, 9], p[128..134]); Assert.Equal([10, 11, 12], p[248..251]); Assert.All(p[251..], x => Assert.Equal(0, x));
        Assert.Throws<ArgumentOutOfRangeException>(() => LedBoard.Picture(new (byte, byte, byte)[41], two));
    }
    [Theory, MemberData(nameof(Desenhos))]
    public void Com_as_cores_do_desenho_a_cor_da_pessoa_nao_aparece(int effect)
    {
        // Um azul que sobrou de outro efeito não pode tingir o desenho
        for (var i = 0; i < 60; i++) Assert.Equal(LightArt.Frame(new(effect, 0, 200, 255, Rainbow: true), i * .7, LightArt.Home, 8, .5).SelectMany(x => x), LightArt.Frame(new(effect, 255, 0, 0, Rainbow: true), i * .7, LightArt.Home, 8, .5).SelectMany(x => x));
    }
    public static TheoryData<int> Desenhos => [.. LedBoard.Effects.Where(e => LightArt.Is(e.Id)).Select(e => e.Id)];
    [Theory, MemberData(nameof(Desenhos))]
    public void Desenho_usa_cada_ventoinha_para_uma_parte(int effect)
    {
        var s = new LightSetup(effect, 0, 200, 255); var differs = false; var lit = new bool[3];
        for (var i = 0; i < 280; i++)
        {
            var f = LightArt.Frame(s, i * .1, LightArt.Home, 8); Assert.Equal(3, f.Length); Assert.All(f, x => Assert.Equal(8, x.Length));
            Assert.Equal(f.SelectMany(x => x), LightArt.Frame(s, i * .1, LightArt.Home, 8).SelectMany(x => x)); // mesma hora, mesmo quadro
            differs |= !f[0].SequenceEqual(f[1]); for (var k = 0; k < 3; k++) lit[k] |= f[k].Any(c => Math.Max(c.R, Math.Max(c.G, c.B)) > 90);
        }
        Assert.True(differs); Assert.All(lit, Assert.True);
    }
    [Theory, MemberData(nameof(Desenhos))]
    public void Nenhuma_luz_salta_de_um_quadro_para_o_outro(int effect)
    {
        // Em 1/30 s, no máximo um quinto da escala, em qualquer velocidade e por mais de uma volta
        for (var speed = 0; speed < 3; speed++)
        {
            var s = new LightSetup(effect, 0, 255, 255, speed); var last = LightArt.Frame(s, 0, LightArt.Home, 8); var worst = 0; var at = 0d;
            for (var i = 1; i < 2400; i++)
            {
                var now = LightArt.Frame(s, i / 30.0, LightArt.Home, 8);
                for (var f = 0; f < 3; f++) for (var k = 0; k < 8; k++) { var (a, b) = (last[f][k], now[f][k]); var d = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B))); if (d > worst) (worst, at) = (d, i / 30.0); }
                last = now;
            }
            if (effect != LedBoard.Music) Assert.True(worst <= 51, $"salto de {worst} em {at:0.0} s, velocidade {speed}"); // a música segue o som; quem amacia é o ícone
        }
    }
    [Fact]
    public void Arranjo_aceita_de_uma_a_oito_ventoinhas_e_ignora_o_que_nao_existe()
    {
        Assert.Equal([new("Frente, em cima", 0, -1.07, 2, 0), new("Frente, embaixo", 0, 1.07, 2, 1), new("Trás", -4.2, -1.07, 1, 0)], LightArt.Home);
        Assert.Equal(LightArt.Home, LightArt.Arrange(null)); Assert.Equal(LightArt.Home, LightArt.Arrange([])); Assert.Equal(LightArt.Home, LightArt.Arrange([new(3, 0, 0), new(1, 9, 0), new(1, 0, 99), null!]));
        // Quem ligou primeiro a de baixo continua com o papel principal na de cima
        Assert.Equal([(2, 1), (2, 0)], LightArt.Arrange([new(2, 0, 2), new(2, 1, 0)]).Select(f => (f.Wire, f.At)));
        var all = Enumerable.Range(0, 8).Select(i => new FanSeat(i < 4 ? 2 : 1, i % 4, i)).ToArray(); var spots = LightArt.Arrange(all); Assert.Equal(8, spots.Length);
        foreach (var a in spots) foreach (var b in spots) if (a != b) Assert.True(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) >= 2.13, $"{a.Name} por cima de {b.Name}");
        foreach (var n in new[] { 1, 2, 4, 5, 8 })
        {
            var fans = LightArt.Arrange(all[..n]); foreach (var e in LedBoard.Effects.Where(e => LightArt.Is(e.Id)))
            {
                var lit = new bool[n]; for (var i = 0; i < 120; i++) { var f = LightArt.Frame(new(e.Id, 0, 200, 255, Rainbow: true), i * .25, fans, 12, e.Id == LedBoard.Temperature ? 80 : .8); Assert.Equal(n, f.Length); for (var k = 0; k < n; k++) lit[k] |= f[k].Any(c => Math.Max(c.R, Math.Max(c.G, c.B)) > 60); }
                Assert.True(lit.All(x => x), $"{e.Name} deixou uma de {n} ventoinhas apagada");
            }
        }
        var find = LightArt.Frame(new(LightArt.Locate), 0, spots, 8); Assert.Equal(8, find.Select(f => f[0]).Distinct().Count()); Assert.All(find, f => Assert.Single(f.Distinct())); Assert.DoesNotContain(LedBoard.Effects, e => e.Id == LightArt.Locate); Assert.True(LedBoard.Effect(LightArt.Locate)!.Live);
    }
    [Theory]
    [InlineData(100ul << 16, 0x8000_0000ul | 58ul << 16, 42)]
    [InlineData(105ul << 16, 0x8000_0000ul | 0ul, 105)]
    public void Temperatura_Intel_conta_do_limite_para_baixo(ulong target, ulong status, double c) => Assert.Equal(c, Lastro.Core.Thermal.IntelTemp.Read(Lastro.Core.Thermal.IntelTemp.Limit(target)!.Value, status));
    [Fact]
    public void Temperatura_Intel_sem_validade_nao_vira_numero()
    {
        Assert.True(double.IsNaN(Lastro.Core.Thermal.IntelTemp.Read(100, 58ul << 16))); Assert.Null(Lastro.Core.Thermal.IntelTemp.Limit(0)); Assert.Null(Lastro.Core.Thermal.IntelTemp.Limit(200ul << 16));
    }
    [Fact]
    public void Fios_da_placa_recebem_cada_ventoinha_no_lugar()
    {
        (byte, byte, byte)[][] f = [[.. Enumerable.Repeat(((byte)255, (byte)0, (byte)0), 8)], [.. Enumerable.Repeat(((byte)128, (byte)0, (byte)0), 8)], [.. Enumerable.Repeat(((byte)64, (byte)0, (byte)0), 8)]];
        var (one, two) = LightArt.Wires(f, LightArt.Home); Assert.All(one, c => Assert.Equal(21, c.R)); Assert.All(two[..8], c => Assert.Equal(255, c.R)); Assert.All(two[8..], c => Assert.Equal(74, c.R)); // 255 × (valor / 255)^1,8
    }
    [Fact]
    public void Termometro_e_volume_sobem_de_baixo_para_cima()
    {
        static int Sum((byte R, byte G, byte B)[] l) => l.Sum(c => c.R + c.G + c.B);
        var t = new LightSetup(LedBoard.Temperature); var cold = LightArt.Frame(t, 1, LightArt.Home, 8, 45); var hot = LightArt.Frame(t, 1, LightArt.Home, 8, 90);
        Assert.True(Sum(cold[1]) > 4 * Sum(cold[0])); Assert.True(Sum(hot[0]) > 4 * Sum(cold[0])); Assert.True(hot[1][3].R > 200 && hot[1][3].B < 40);
        Assert.All(LightArt.Frame(t, 1, LightArt.Home, 8, double.NaN).SelectMany(x => x), c => Assert.True(c.R == c.G && c.G == c.B && c.R < 20)); // sem leitura não inventa cor
        var m = new LightSetup(LedBoard.Music, 0, 255, 0); Assert.True(Sum(LightArt.Frame(m, 1, LightArt.Home, 8, 0)[1]) < 5 * 8 * 3); Assert.True(Sum(LightArt.Frame(m, 1, LightArt.Home, 8, .4)[1]) > 4 * Sum(LightArt.Frame(m, 1, LightArt.Home, 8, .4)[0])); Assert.True(Sum(LightArt.Frame(m, 1, LightArt.Home, 8, 1)[0]) > 1000);
    }
    [Fact]
    public void Meteoro_do_Lastro_guarda_o_passo_e_a_pausa_da_placa()
    {
        static bool On(int fan, double t) => LightArt.Frame(new(LightArt.Meteor, 0, 255, 0, 0), t, LightArt.Home, 8)[fan].Any(c => c.G > 120);
        Assert.True(On(2, .3)); Assert.True(On(0, .85)); Assert.True(On(1, 1.42)); Assert.False(On(0, .3) || On(1, .85));
        foreach (var t in new[] { 3.0, 5, 7 }) Assert.False(On(0, t) || On(1, t) || On(2, t)); Assert.True(On(2, 7.4));
    }
}
