using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.Storage.Tests;

public sealed class LookupTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 15, 0, 0, DateTimeKind.Utc);
    private static Lookup Found(double daysAgo, double? tried = null) => new(Now.AddDays(-(tried ?? daysAgo)), false, new(Now.AddDays(-daysAgo), [], [], 0), new(Now.AddDays(-daysAgo), [], null, null));

    [Fact]
    public void Procura_na_primeira_vez_e_depois_no_intervalo()
    {
        Assert.True(Lookup.Due(7, new(), Now));
        Assert.False(Lookup.Due(7, Found(6.9), Now));
        Assert.True(Lookup.Due(7, Found(7), Now));
        Assert.True(Lookup.Due(1, Found(1), Now));
        Assert.False(Lookup.Due(30, Found(8), Now));
    }

    [Fact]
    public void Desligada_nunca_procura() => Assert.False(Lookup.Due(0, new(), Now));

    [Fact]
    public void Sem_resposta_espera_o_dia_seguinte()
    {
        Assert.False(Lookup.Due(7, new(Now.AddHours(-2)), Now));
        Assert.True(Lookup.Due(7, new(Now.AddDays(-1)), Now));
        Assert.False(Lookup.Due(7, Found(8, .1), Now));
    }

    [Fact]
    public void Termos_sem_aceite_nao_viram_procura_todo_dia()
    {
        var l = new Lookup(Now.AddDays(-2), true, null, new(Now.AddDays(-2), [], null, null));
        Assert.False(Lookup.Due(7, l, Now)); Assert.True(Lookup.Due(7, l, Now.AddDays(6)));
    }

    [Fact]
    public void Relogio_que_voltou_no_tempo_nao_trava_a_procura() => Assert.True(Lookup.Due(7, Found(-30), Now));

    [Fact]
    public void Conta_sem_ignorados_sem_monitor_e_com_a_placa()
    {
        DriverOffer D(string cls) => new(new("id", "t", "m", "m", null, "hw"), new("peça", cls, "m", "1", null, 0, []));
        var l = new Lookup(Now, false, new(Now, [new("A", "a.a", "1", "2"), new("B", "b.b", "1", "2")], null, 0), new(Now, [D("Net"), D("Monitor")], new("600.10", null, null), "590.00"));
        Assert.Equal((1, 2), l.Count(["b.b"]));
    }

    [Fact]
    public void Procura_sem_resposta_nao_repete_o_aviso_velho()
    {
        var l = new Lookup(Now, false, new(Now.AddDays(-7), [new("A", "a.a", "1", "2")], null, 0));
        Assert.Equal((0, 0), l.Latest().Count([])); Assert.Equal((1, 0), (l with { TriedUtc = Now.AddDays(-7) }).Latest().Count([]));
    }

    [Fact]
    public void Aviso_so_quando_ha_novidade_e_abre_a_tela_certa()
    {
        Assert.Null(Lookup.Notice((0, 0)));
        Assert.Equal("Drivers", Lookup.Notice((0, 2))!.Value.Place);
        Assert.Equal("1 programa tem versão nova. Clique para ver.", Lookup.Notice((1, 0))!.Value.Text);
        Assert.Contains("(3)", Lookup.Notice((3, 1))!.Value.Text);
    }

    [Fact]
    public void Padrao_e_toda_semana() => Assert.Equal(7, new UserPrefs().LookEvery);
}
