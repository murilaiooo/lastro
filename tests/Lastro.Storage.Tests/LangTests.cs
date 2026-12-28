using Lastro.Contracts;
namespace Lastro.Storage.Tests;

public sealed class LangTests
{
    private static string[] Lines => File.ReadAllLines(Path.Combine(Texts.Root, "src", "Lastro.Contracts", "en.tsv"));
    private static HashSet<string> Have => Lines.Select(l => l.Split('\t')[0]).ToHashSet(StringComparer.Ordinal);
    [Fact] public void Todo_aviso_do_instalador_tem_ingles()
    {
        var miss = new List<string>(); var have = Have;
        foreach (var f in new[] { "comum.ps1", "instalar.ps1", "remover.ps1" })
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(Texts.Root, "instalador", f)), @"(?:Passo \d+|Aviso|Erro|throw) (?:'([^']+)'|""((?:\$\((?:[^()]|\([^()]*\))*\)|[^""])+)"")"))
            {
                var i = 0; var s = m.Groups[1].Success ? m.Groups[1].Value : System.Text.RegularExpressions.Regex.Replace(m.Groups[2].Value, @"\$\((?:[^()]|\([^()]*\))*\)|\$\w+", _ => $"{{{i++}}}");
                if (s != "{0}" && !have.Contains(s)) miss.Add(f + "  " + s);
            }
        Assert.True(miss.Count == 0, string.Join("\n", miss));
    }
    [Theory]
    [InlineData("Ventoinhas", "Fans")]
    [InlineData("1 dia", "1 day")]
    [InlineData("3 dias", "3 days")]
    [InlineData("42 %", "42%")]
    [InlineData("Falhou: Manifesto inválido.", "Failed: Invalid manifest.")]
    [InlineData("Hoje.", "Today.")]
    [InlineData("Processador 42 °C, placa de vídeo 47 °C · há 2 min", "Processor 42 °C, graphics card 47 °C · 2 min ago")]
    [InlineData("Baixando 73.0 Mbps, enviando 0.7 Mbps · agora", "Downloading 73.0 Mbps, uploading 0.7 Mbps · now")]
    [InlineData("Placa de vídeo  59 °C", "Graphics card  59 °C")]
    [InlineData("Perfil 1: vazio", "Profile 1: empty")]
    [InlineData("Uso  88 %", "Usage  88%")]
    [InlineData("78 %. Dura cerca de 4 h 59, segundo o Windows", "78%. Lasts about 4 h 59, according to Windows")]
    [InlineData("Upload  0.37 Mbps  pico 0.58", "Upload  0.37 Mbps  peak 0.58")]
    [InlineData("Fri, Dec 25, 07:28 a 08:27", "Fri, Dec 25, 07:28 to 08:27")]
    [InlineData("Dec 3 a Dec 10", "Dec 3 to Dec 10")]
    [InlineData("91 eventos · Últimos 30 dias", "91 events · Last 30 days")]
    [InlineData("1 evento · Hoje", "1 event · Today")]
    [InlineData("374.0 GB livres de 999.0 GB · +33.6 GB em uso desde 24/11", "374.0 GB free of 999.0 GB · +33.6 GB in use since 11/24")]
    [InlineData("placa de vídeo: 2 de 2 com leitura", "graphics card: 2 of 2 with readings")]
    [InlineData("Direto, sem o compositor (Hardware: Independent Flip)", "Direct, without the compositor (Hardware: Independent Flip)")]
    [InlineData("até 9 ms", "up to 9 ms")]
    [InlineData("Tctl/Tdie  41 °C  máx. 44", "Tctl/Tdie  41 °C  max. 44")]
    [InlineData("Núcleo  40 °C  máx. 43", "Core  40 °C  max. 43")]
    [InlineData("Últimas 24 horas  53 W", "Last 24 hours  53 W")]
    [InlineData("Gráfico · agora 38 % · usada por Processador", "Graph · now 38% · used by Processor")]
    [InlineData("2,00 TB. Nenhum setor com defeito. 18,300 horas ligado.", "2,00 TB. No bad sectors. 18,300 hours on.")]
    [InlineData("No Windows Update", "On Windows Update")]
    [InlineData("Mostrar 2 ocultas", "Show 2 hidden")]
    [InlineData("0 s de uso · 00:50", "0 s of usage · 00:50")]
    [InlineData("jogo-exemplo.exe", "jogo-exemplo.exe")]
    [InlineData("Player de música", "Player de música")]
    [InlineData("", "")]
    public void Mostra_em_ingles_e_nao_mexe_em_nome_de_programa(string pt, string en)
    {
        Lang.Set(true);
        try { Assert.Equal(en, Lang.Show(pt)); } finally { Lang.Set(false); }
        Assert.Equal(pt, Lang.Show(pt));
    }
    [Fact] public void Novidades_da_versao_saem_no_idioma_da_tela()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var body = "Lastro, versão nova\nversao: 2.8.0\ntamanho: 90000000\nsha256: " + new string('a', 64) + "\nnovidade: Também em inglês\nnews: Also in English";
        var text = body + "\nassinatura: " + Convert.ToBase64String(key.SignData(System.Text.Encoding.UTF8.GetBytes(body), System.Security.Cryptography.HashAlgorithmName.SHA256));
        string[] keys = [Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())];
        Assert.Equal(["Também em inglês"], AppUpdate.Read(text, keys)!.News);
        Lang.Set(true); try { Assert.Equal(["Also in English"], AppUpdate.Read(text, keys)!.News); } finally { Lang.Set(false); }
    }
    [Theory]
    [InlineData(null, "pt", false)] [InlineData(null, "en", true)] [InlineData("", "pt", false)] [InlineData("", "de", true)] [InlineData("pt", "en", false)] [InlineData("en", "pt", true)]
    public void Idioma_segue_o_Windows_e_a_escolha_vale_mais(string? choice, string windows, bool english) => Assert.Equal(english, Lang.Wants(choice, windows));
    [Fact] public void Quem_ja_usava_nao_ve_a_configuracao_inicial()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<UserPrefs>("{\"Theme\":\"escuro\"}")!; Assert.Null(old.Setup); Assert.Null(old.Language);
        Assert.False(UserPrefs.First("US").Setup); Assert.Equal("", UserPrefs.First("US").Language);
    }
    [Fact] public void Todo_texto_do_codigo_tem_ingles()
    {
        var have = Have;
        var miss = Texts.All().Where(t => !have.Contains(System.Text.RegularExpressions.Regex.Replace(t.Key, @"\{(\d+)\|.*?\}", "{$1}").Replace("\n", "\\n").Replace("\t", "\\t"))).ToArray();
        if (Environment.GetEnvironmentVariable("LASTRO_TEXTOS") is { Length: > 0 } to) File.WriteAllLines(to, miss.Select(m => m.Value + "\t" + m.Key.Replace("\n", "\\n").Replace("\t", "\\t")));
        Assert.True(miss.Length == 0, $"{miss.Length} textos sem inglês em en.tsv. Primeiros:\n" + string.Join("\n", miss.Take(60).Select(m => m.Value + "  " + m.Key)));
    }
}
