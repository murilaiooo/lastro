using Lastro.Core.Machine;

namespace Lastro.Core.Tests;

public class ProgramsTests
{
    private static InstalledProgram P(string name, string? version = "1.0", bool store = false) => new(name, "Marca", version, null, store, null);
    private static Fresh Of(IReadOnlyList<ProgramRow> l, string name) => l.Single(r => r.Program.Name == name).State;

    [Fact]
    public void Em_dia_so_quando_o_catalogo_conhece_e_nao_tem_mais_nova()
    {
        InstalledProgram[] have = [P("Editor"), P("Tocador"), P("Fora"), P("Loja", "2.0", true), P("Firme"), P("Lastro"), P("Calado")];
        ProgramUpdate[] ups = [new("Editor", "Ex.Editor", "1.0", "1.1"), new("Calado", "Ex.Calado", "1.0", "2.0"), new("So No Winget", "Ex.So", "3", "4")];
        CatalogProgram[] cat = [new("Editor", "Ex.Editor", "1.0", "1.1"), new("Tocador", "Ex.Tocador", "1.0", null), new("Firme", "Ex.UEFIFirmware", "1.0", "2.0")];
        var l = Programs.Merge(have, ups, cat, ["Ex.Calado"], true);
        Assert.Equal((Fresh.New, Fresh.Current, Fresh.Outside, Fresh.Store), (Of(l, "Editor"), Of(l, "Tocador"), Of(l, "Fora"), Of(l, "Loja")));
        Assert.Equal((Fresh.Unsure, Fresh.Self, Fresh.Ignored, Fresh.New), (Of(l, "Firme"), Of(l, "Lastro"), Of(l, "Calado"), Of(l, "So No Winget")));
        Assert.Contains("firmware", l.Single(r => r.Program.Name == "Firme").Why); Assert.Equal(8, l.Count);
    }
    [Theory]
    [InlineData("\"C:\\Pasta Um\\sair.exe\" /a \"b c\"", "C:\\Pasta Um\\sair.exe", "/a \"b c\"")]
    [InlineData("C:\\Pasta Um\\sair.exe /S", "C:\\Pasta Um\\sair.exe", "/S")]
    [InlineData("C:\\Pasta\\sair.exe", "C:\\Pasta\\sair.exe", "")]
    [InlineData("MsiExec.exe /I{12345678-ABCD-abcd-1234-1234567890AB}", "msiexec.exe", "/x {12345678-ABCD-abcd-1234-1234567890AB} /qb /norestart")]
    [InlineData("\"C:\\Windows\\System32\\msiexec.exe\" /X {12345678-ABCD-abcd-1234-1234567890AB}", "msiexec.exe", "/x {12345678-ABCD-abcd-1234-1234567890AB} /qb /norestart")]
    public void Comando_de_desinstalar_e_separado(string s, string file, string args) { var r = Programs.Remover(s)!.Value; Assert.Equal((file, args), (r.File, r.Args)); }
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("sair.exe")] [InlineData("\\\\fora\\pasta\\sair.exe")] [InlineData("\"C:\\sem fim.exe")] [InlineData("C:\\a\\..\\b.exe")] [InlineData("MsiExec.exe /X{torto}")] [InlineData("https://exemplo/sair.exe")]
    public void Comando_estranho_nao_abre_nada(string? s) => Assert.Null(Programs.Remover(s));
    [Fact]
    public void So_nome_exato_de_pacote_passa()
    {
        Assert.True(Programs.Package("Exemplo.Notas_11.2.0.0_x64__0123456789abc") && Programs.Package("Exemplo.Notas_1.0.0.0_neutral_~_0123456789abc"));
        foreach (var bad in new[] { "Exemplo.Notas", "Exemplo'; calc_1.0.0.0_x64__0123456789abc", "Exemplo.Notas_1.0.0.0_x64__0123456789abc'", "Exemplo.Notas_1.0_x64__0123456789abc" }) Assert.False(Programs.Package(bad));
        Assert.True(Programs.Needed("Microsoft.WindowsStore_1.0.0.0_x64__8wekyb3d8bbwe") && Programs.Needed("Microsoft.DesktopAppInstaller_1.0.0.0_x64__8wekyb3d8bbwe") && !Programs.Needed("Exemplo.Notas_1.0.0.0_x64__0123456789abc"));
    }
    [Fact]
    public void So_mede_pasta_de_um_programa_so()
    {
        string[] system = ["C:\\Windows", "C:\\Program Files"]; InstalledProgram F(string n, string? f) => P(n) with { Folder = f };
        var a = F("A", "C:\\Program Files\\A\\"); var b = F("B", "D:\\Tudo"); var c = F("C", "D:\\Tudo\\C"); InstalledProgram[] all = [a, b, c];
        Assert.Equal("C:\\Program Files\\A", Programs.Measurable(a, all, system)); Assert.Null(Programs.Measurable(b, all, system)); Assert.Equal("D:\\Tudo\\C", Programs.Measurable(c, all, system));
        foreach (var f in new[] { null, "", "C:\\", "D:\\", "C:\\Program Files", "\\\\fora\\x", "relativa" }) Assert.Null(Programs.Measurable(F("X", f), [], system));
    }
    [Fact]
    public void Sem_resposta_do_catalogo_ninguem_esta_em_dia()
    {
        Assert.Equal(Fresh.Unasked, Programs.Merge([P("Editor")], null, null, [], false)[0].State);
        Assert.Equal(Fresh.Unsure, Programs.Merge([P("Editor")], [], null, [], true)[0].State);
        Assert.Empty(Programs.Merge([], null, null, [], true));
    }
    [Fact]
    public void Mesmo_nome_com_versoes_diferentes_nao_troca_a_atualizacao()
    {
        var l = Programs.Merge([P("Pacote", "9.0"), P("Pacote", "8.0"), P("pacote ", "9.0")], [new("Pacote", "Ex.Pacote.8", "8.0", "8.1")], [new("Pacote", "Ex.Pacote.9", "9.0", null)], [], true);
        Assert.Equal(2, l.Count); Assert.Equal("8.0", l.Single(r => r.State == Fresh.New).Program.Version); Assert.Equal("9.0", l.Single(r => r.State == Fresh.Current).Program.Version);
    }
    [Fact]
    public void Lista_do_winget_com_e_sem_a_coluna_de_versao_nova()
    {
        const string head = "\r - \rNome     Id           Versão  ";
        var with = Winget.ReadCatalog(head + "Disponível\r\n-----------------------------------------\r\nEditor   Ex.Editor    1.0     1.1\r\nTocador  Ex.Tocador   2.0     \r\nPlano    Ex.Plano     3\r\n")!;
        Assert.Equal([new("Editor", "Ex.Editor", "1.0", "1.1"), new("Tocador", "Ex.Tocador", "2.0", null), new("Plano", "Ex.Plano", "3", null)], with);
        var without = Winget.ReadCatalog("Name     Id           Version\r\n-----------------------------\r\nEditor   Ex.Editor    Unknown\r\n")!;
        Assert.Equal([new("Editor", "Ex.Editor", null, null)], without);
        Assert.Null(Winget.ReadCatalog("Falha ao abrir a fonte"));
    }
    [Fact]
    public void Porcentagem_vem_dos_bytes_que_o_winget_conta()
    {
        Assert.Equal(25, Winget.Downloaded("  ███▒▒▒  12.5 MB / 50.0 MB")); Assert.Equal(50, Winget.Downloaded("512 KB / 1,00 MB")); Assert.Equal(100, Winget.Downloaded("80 MB / 80 MB"));
        Assert.Null(Winget.Downloaded("Baixando https://exemplo/1 / 2")); Assert.Null(Winget.Downloaded("5 MB / 0 B")); Assert.Null(Winget.Downloaded("9 MB / 5 MB")); Assert.Null(Winget.Downloaded(""));
    }
    [Fact]
    public void Registro_mal_escrito_nao_inventa_data_versao_nem_sai_do_pc()
    {
        DateOnly today = new(2026, 12, 27);
        Assert.Equal(new DateOnly(2026, 12, 1), Programs.Day("20261201", today)); Assert.Null(Programs.Day("12/01/2026", today)); Assert.Null(Programs.Day("20270101", today)); Assert.Null(Programs.Day("00000000", today)); Assert.Null(Programs.Day(null, today));
        Assert.Equal(@"C:\Ex\app.exe", Programs.IconFile("\"C:\\Ex\\app.exe\",0")); Assert.Equal(@"C:\Ex, Y\a.ico", Programs.IconFile(@"C:\Ex, Y\a.ico")); Assert.Null(Programs.IconFile(@"\\servidor\a.ico")); Assert.Null(Programs.IconFile("")); Assert.Null(Programs.IconFile(null));
        Assert.Equal("1.2.3.0", Programs.PackageVersion("Ex.App_1.2.3.0_x64__abc")); Assert.Null(Programs.PackageVersion("Ex.App_abc")); Assert.Null(Programs.PackageVersion(null));
        Assert.True(Programs.Component("Microsoft Visual C++ 2015")); Assert.False(Programs.Component("Microsoft Edge"));
    }
    [Fact]
    public void Instalador_que_desiste_diz_o_que_fazer() { var (ok, text) = Winget.Outcome(unchecked((int)0x8A150006)); Assert.False(ok); Assert.Contains("feche e tente de novo", text); }
}
