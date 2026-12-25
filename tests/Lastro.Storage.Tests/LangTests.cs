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
    [Fact] public void Quem_ja_usava_continua_em_portugues()
    {
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<UserPrefs>("{\"Theme\":\"escuro\"}")!.Language);
        Assert.Equal("", UserPrefs.First("US").Language);
        Lang.Set(true); try { Assert.True(Lang.Follow(null)); Assert.False(Lang.English); } finally { Lang.Set(false); }
    }
    [Fact] public void Todo_texto_do_codigo_tem_ingles()
    {
        var have = Have;
        var miss = Texts.All().Where(t => !have.Contains(System.Text.RegularExpressions.Regex.Replace(t.Key, @"\{(\d+)\|.*?\}", "{$1}").Replace("\n", "\\n").Replace("\t", "\\t"))).ToArray();
        if (Environment.GetEnvironmentVariable("LASTRO_TEXTOS") is { Length: > 0 } to) File.WriteAllLines(to, miss.Select(m => m.Value + "\t" + m.Key.Replace("\n", "\\n").Replace("\t", "\\t")));
        Assert.True(miss.Length == 0, $"{miss.Length} textos sem inglês em en.tsv. Primeiros:\n" + string.Join("\n", miss.Take(10).Select(m => m.Value + "  " + m.Key)));
    }
}
