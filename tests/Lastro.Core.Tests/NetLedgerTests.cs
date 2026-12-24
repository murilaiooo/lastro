using Lastro.Core;

namespace Lastro.Core.Tests;

/// <summary>Rede por aplicativo sem Windows: bytes conhecidos entram, trechos de 10 s saem. Contas feitas à mão.</summary>
public sealed class NetLedgerTests
{
    private static NetProcess P(int pid, long create, long startMs, int session = 1, string image = "a.exe") => new(pid, create, session, image, startMs);
    private static bool Yes(NetProcess _) => true;

    [Fact]
    public void Fixture_do_plano_fecha()
    {
        var l = new NetLedger();
        l.Known([P(10, 1, 0), P(20, 2, 0)], 1000);
        l.Listened(0, 10_000);
        l.Bytes(10, 1000, 1000, 0, false); l.Bytes(10, 2000, 0, 200, false);
        l.Bytes(20, 3000, 300, 50, false);
        l.Bytes(0, 4000, 100, 0, false);
        var s = Assert.Single(l.Take(19_000, Yes));
        Assert.Equal(1200, s.Uses.Single(u => u.Process.Pid == 10) is var a ? a.RxB + a.TxB : 0);
        Assert.Equal(350, s.Uses.Single(u => u.Process.Pid == 20) is var b ? b.RxB + b.TxB : 0);
        Assert.Equal(1550, s.Uses.Sum(u => u.RxB + u.TxB));
        Assert.Equal(100, s.UnRxB + s.UnTxB);
        Assert.Equal((10_000, 10_000L, 0L), (s.EndMs, s.CovMs, s.LostMs));
    }

    [Fact]
    public void Pid_reutilizado_separa_os_donos_pela_hora_do_evento()
    {
        var l = new NetLedger();
        l.Known([P(10, 1_000_000, 100)], 1000);
        l.Listened(0, 10_000);
        l.Bytes(10, 1000, 500, 0, false);
        l.Started(P(10, 50_000_000, 5000, image: "b.exe"), 0);
        l.Bytes(10, 4000, 7, 0, false);   // atrasado: ainda é do antigo
        l.Bytes(10, 6000, 30, 0, false);
        var s = Assert.Single(l.Take(19_000, Yes));
        Assert.Equal(507, s.Uses.Single(u => u.Process.Image == "a.exe").RxB);
        Assert.Equal(30, s.Uses.Single(u => u.Process.Image == "b.exe").RxB);
    }

    [Fact]
    public void Bytes_antes_do_nome_ficam_com_o_processo_e_sem_nome_vao_para_nao_atribuido()
    {
        var l = new NetLedger();
        l.Listened(0, 10_000);
        l.Bytes(30, 2000, 40, 2, false);
        l.Bytes(40, 3000, 9, 1, false);
        Assert.Empty(l.Take(20_000, Yes)); // espera o nome por até 30 s
        l.Known([P(30, 1, 1500)], 21_000);
        Assert.Empty(l.Take(21_000, Yes));
        var s = Assert.Single(l.Take(40_000, Yes));
        Assert.Equal(42, Assert.Single(s.Uses) is var u ? u.RxB + u.TxB : 0);
        Assert.Equal((9, 1), (s.UnRxB, s.UnTxB));
    }

    [Fact]
    public void Processo_curto_lembra_quem_o_abriu()
    {
        var l = new NetLedger();
        l.Known([P(10, 1000, 0, image: "pai.exe")], 100);
        l.Started(P(77, 2000, 3000, image: "filho.exe"), 10);
        l.Listened(0, 10_000);
        l.Bytes(77, 3100, 5, 5, false);
        Assert.Equal("pai.exe", Assert.Single(Assert.Single(l.Take(19_000, Yes)).Uses).Process.Parent?.Image);
    }

    [Fact]
    public void Perda_marca_o_trecho_e_nao_aumenta_os_bytes()
    {
        var l = new NetLedger();
        l.Known([P(10, 1, 0)], 0);
        l.Listened(0, 30_000);
        foreach (var ms in new[] { 5000, 15_000, 25_000 }) l.Bytes(10, ms, 100, 0, false);
        l.Lost(12_000, 14_000);
        var s = l.Take(39_000, Yes);
        Assert.Equal([10_000, 0, 10_000], s.Select(x => x.CovMs));
        Assert.Equal([0, 10_000, 0], s.Select(x => x.LostMs));
        Assert.All(s, x => Assert.Equal(100, x.Uses.Sum(u => u.RxB)));
    }

    [Fact]
    public void Sem_leitura_nao_ha_trecho_e_atraso_conta_como_perda()
    {
        var l = new NetLedger();
        l.Known([P(10, 1, 0)], 0);
        l.Listened(0, 10_000); l.Bytes(10, 5000, 1, 0, false);
        l.Listened(30_000, 34_000);
        l.Bytes(10, 31_000, 3, 0, false);
        var s = l.Take(60_000, Yes);
        Assert.Equal([10_000, 40_000], s.Select(x => x.EndMs));       // o meio, suspenso, não existe
        Assert.Equal(4000, s[1].CovMs);
        l.Bytes(10, 9000, 50, 0, false);
        Assert.Equal(1, l.TakeLate());
        Assert.Empty(l.Take(90_000, Yes));
    }

    [Fact]
    public void Bytes_da_placa_se_dividem_sem_perder_nenhum()
    {
        var l = new NetLedger();
        l.Listened(0, 20_000);
        l.Physical(9000, 11_001, 1001, 7);
        l.Physical(11_001, 12_000, 10, 0);
        var s = l.Take(40_000, Yes);
        Assert.Equal((1011, 7), (s.Sum(x => x.RxB), s.Sum(x => x.TxB)));
        Assert.Equal(500, s[0].RxB);
    }

    [Fact]
    public void Velocidade_e_a_dos_ultimos_4_s_completos()
    {
        var l = new NetLedger();
        l.Known([P(10, 1, 0)], 0);
        for (var ms = 1000; ms <= 20_000; ms += 1000) l.Bytes(10, ms, 1_000_000, 0, false);
        var r = Assert.Single(l.Rates(20_000, 2500));
        Assert.Equal(8, r.Rx * 8 / 1e6, 6);             // 1.000.000 bytes por segundo são 8 Mbps
        Assert.Empty(l.Rates(40_000, 2500));            // parado há 20 s: nada, e não o último valor
    }

    [Fact]
    public void Vpn_marca_o_trecho()
    {
        var l = new NetLedger();
        l.Known([P(10, 1, 0), P(20, 2, 0, 0, "warp-svc.exe")], 0);
        l.Listened(0, 10_000);
        l.Bytes(10, 1000, 100, 0, true); l.Bytes(20, 1000, 120, 0, false);
        var s = Assert.Single(l.Take(19_000, Yes));
        Assert.True(s.Tunnel);
        Assert.Equal(0, s.Uses.Single(u => u.Process.Pid == 20).TunnelB);
    }

    [Fact]
    public void Ultimo_trecho_leva_a_hora_da_ultima_amostra()
    {
        var l = new NetLedger();
        l.Known([P(10, 1, 0)], 0);
        l.Listened(10_000, 14_000); l.Bytes(10, 13_000, 50, 0, false); l.Bytes(10, 15_500, 5, 0, false);
        var s = Assert.Single(l.Take(14_000, Yes, true));
        Assert.Equal((14_000, 55), (s.EndMs, s.Uses.Sum(u => u.RxB)));
    }

    [Fact]
    public void Hora_da_lista_corrige_a_do_evento()
    {
        var l = new NetLedger();
        l.Started(P(10, 5_000_003, 500), 0);
        l.Known([P(10, 5_000_000, 500)], 1000);
        l.Listened(0, 10_000); l.Bytes(10, 1000, 1, 0, false);
        Assert.Equal(5_000_000, Assert.Single(Assert.Single(l.Take(19_000, Yes)).Uses).Process.CreateTime);
    }
    [Fact]
    public void Lista_estavel_nao_reconstroi_conjunto_de_pids()
    {
        var l = new NetLedger();
        NetProcess[] ps = [P(10, 1, 0), P(20, 2, 0)];
        l.Known(ps, 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) l.Known(ps, i);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before <= 4000);
        l.Known([ps[0]], 61000);
        Assert.Null(l.Process(20));
        Assert.Same(ps[0], l.Process(10));
    }
}
