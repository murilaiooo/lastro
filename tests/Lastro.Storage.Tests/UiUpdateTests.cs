using System.Security.Cryptography;
using Lastro.Contracts;

namespace Lastro.Storage.Tests;

public sealed class UiUpdateTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("telas-").FullName;
    private static readonly Version Now = new(2, 1, 0, 0);
    public void Dispose() => Directory.Delete(_home, true);

    private string Put(string version, bool list = true)
    {
        var d = Directory.CreateDirectory(Path.Combine(_home, version)).FullName;
        Directory.CreateDirectory(Path.Combine(d, "sub"));
        File.WriteAllText(Path.Combine(d, "Lastro.exe"), "a" + version); File.WriteAllText(Path.Combine(d, "sub", "x.dll"), "b");
        if (list) File.WriteAllLines(Path.Combine(d, UiUpdate.List), new[] { "Lastro.exe", "sub/x.dll" }.Select(n => $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(d, n))))}  {n}"));
        return d;
    }

    [Fact]
    public void Escolhe_a_mais_nova_da_mesma_familia()
    {
        Put("2.1.2"); var best = Put("2.1.10"); Put("2.2.0"); Put("3.0.0"); Put("2.0.9"); Put("2.1.0"); Directory.CreateDirectory(Path.Combine(_home, "lixo"));
        Assert.Equal(best, UiUpdate.Pick(_home, Now));
        Assert.Null(UiUpdate.Pick(_home, new(2, 3, 0, 0)));
        Assert.Null(UiUpdate.Pick(Path.Combine(_home, "nada"), Now));
    }

    [Fact]
    public void Arquivo_trocado_faltando_ou_a_mais_derruba_a_versao()
    {
        var old = Put("2.1.1");
        var d = Put("2.1.2"); File.AppendAllText(Path.Combine(d, "sub", "x.dll"), "!"); Assert.Equal(old, UiUpdate.Pick(_home, Now));
        d = Put("2.1.3"); File.Delete(Path.Combine(d, "sub", "x.dll")); Assert.Equal(old, UiUpdate.Pick(_home, Now));
        d = Put("2.1.4"); File.WriteAllText(Path.Combine(d, "intruso.dll"), "c"); Assert.Equal(old, UiUpdate.Pick(_home, Now));
        Put("2.1.5", list: false); Assert.Equal(old, UiUpdate.Pick(_home, Now));
        d = Put("2.1.6"); File.AppendAllText(Path.Combine(d, UiUpdate.List), new string('0', 64) + "  ../2.1.1/Lastro.exe"); Assert.Equal(old, UiUpdate.Pick(_home, Now));
    }

    [Fact]
    public void Versao_que_nao_ficou_de_pe_nao_abre_de_novo()
    {
        var old = Put("2.1.1"); var d = Put("2.1.2");
        Assert.True(UiUpdate.Begin(d)); Assert.Equal(old, UiUpdate.Pick(_home, Now));
        UiUpdate.Worked(d); Assert.Equal(d, UiUpdate.Pick(_home, Now));
    }
}
