using System.Security.Cryptography;
using System.Text;
using Lastro.Contracts;

namespace Lastro.Storage.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256), _other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string[] Keys => [Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo())];
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Body = "Lastro, versão nova\nversao: 2.7.0\ntamanho: 90000000\nsha256: " + Hash + "\nnovidade: Fecha por completo";
    private static string Sign(ECDsa k, string body) => $"{body}\nassinatura: {Convert.ToBase64String(k.SignData(Encoding.UTF8.GetBytes(body), HashAlgorithmName.SHA256))}\n";

    [Fact]
    public void Aceita_so_o_que_foi_assinado()
    {
        var r = AppUpdate.Read(Sign(_key, Body), Keys);
        Assert.NotNull(r); Assert.Equal((new Version(2, 7, 0), "Instalar-Lastro-2.7.0.exe", 90_000_000L, Hash), (r.Version, r.File, r.Size, r.Sha256)); Assert.Equal(["Fecha por completo"], r.News);
        Assert.NotNull(AppUpdate.Read(Sign(_key, Body).Replace("\n", "\r\n"), Keys));
        Assert.Null(AppUpdate.Read(Sign(_other, Body), Keys));
        Assert.Null(AppUpdate.Read(Sign(_key, Body).Replace("2.7.0", "2.8.0"), Keys));
        Assert.Null(AppUpdate.Read(Sign(_key, Body), []));
        Assert.NotNull(AppUpdate.Read(Sign(_other, Body), [.. Keys, Convert.ToBase64String(_other.ExportSubjectPublicKeyInfo())]));
    }

    [Theory]
    [InlineData("2.7.0", "../2.7")] [InlineData("2.7.0", "2.7")] [InlineData("90000000", "10")] [InlineData("90000000", "muito")]
    [InlineData("Lastro, versão nova", "Outra coisa")] [InlineData(Hash, "abc")] [InlineData("tamanho: ", "peso: ")]
    public void Assinado_mas_malfeito_nao_serve(string a, string b) => Assert.Null(AppUpdate.Read(Sign(_key, Body.Replace(a, b)), Keys));

    [Theory] [InlineData("")] [InlineData("assinatura: x")] [InlineData("a\nassinatura: %%")] [InlineData("a\nassinatura: ")]
    public void Lixo_nao_derruba(string text) => Assert.Null(AppUpdate.Read(text, Keys));

    [Fact]
    public async Task Arquivo_trocado_e_recusado()
    {
        var f = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(f, "conteúdo"); var bytes = await File.ReadAllBytesAsync(f);
            var r = new AppRelease(new(1, 0, 0), "x", bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)), []);
            await using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.True(await AppUpdate.Same(s, r)); s.Position = 0;
            Assert.False(await AppUpdate.Same(s, r with { Sha256 = Hash })); s.Position = 0;
            Assert.False(await AppUpdate.Same(s, r with { Size = 1 }));
            Assert.Throws<IOException>(() => File.Move(f, f + ".x")); // preso: ninguém troca enquanto abre
        }
        finally { File.Delete(f); }
    }

    [Fact]
    public void Procura_de_hora_em_hora_e_so_se_ligada()
    {
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(AppUpdate.Due(true, null, now)); Assert.True(AppUpdate.Due(true, now.AddHours(-25), now)); Assert.True(AppUpdate.Due(true, now.AddDays(3), now));
        Assert.False(AppUpdate.Due(true, now.AddMinutes(-30), now)); Assert.False(AppUpdate.Due(false, null, now));
        Assert.True(AppUpdate.Due(true, now.AddMinutes(-30), now, true)); Assert.False(AppUpdate.Due(true, now.AddMinutes(-3), now, true));
    }

    [Fact]
    public void Fechado_pela_pessoa_continua_fechado_ate_o_servico_ou_o_pc_voltar()
    {
        var boot = new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc);
        Assert.True(Awake.Rests(boot.AddHours(2), boot, true));
        Assert.False(Awake.Rests(boot.AddHours(2), boot, false)); Assert.False(Awake.Rests(boot.AddHours(2), boot, null));
        Assert.False(Awake.Rests(boot.AddHours(-2), boot, true)); Assert.False(Awake.Rests(null, boot, true));
    }
    public void Dispose() { _key.Dispose(); _other.Dispose(); }
}
