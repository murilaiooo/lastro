using Lastro.Contracts;
using Lastro.Core;
using Lastro.Storage;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage.Tests;

/// <summary>Rede por aplicativo no banco: trechos, minutos, horas, atraso, migração, cópia. Valores feitos à mão.</summary>
public sealed class NetworkTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro-rede").FullName;
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }
    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static NetSlot Slot(long end, long cov = 10_000, long lost = 0, long un = 100) => new(end, cov, lost, 1700, 270, un, 0, []);

    /// <summary>A placa recebe 1.000 bytes por ms, 8 Mbps. A = 1000 RX + 200 TX e B = 300 + 50 em cada trecho. Sem dono, 100 RX.</summary>
    private static (long A, long B, long Boot) Fill(Store s, long t0, int minutes, int from = 0, int late = 0)
    {
        var boot = s.EnsureBoot(10, new(0, 0, t0));
        if (from == 0) s.EnsureEpoch(PcTime.Key(boot, 0), t0, []);
        long a = s.AppId("a", "a.exe", "Navegador", "app"), b = s.AppId("b", "b.exe", "Jogo", "game");
        var e = s.Resume(boot, 900);
        for (long ms = from * 60_000L; ms <= (from + minutes) * 60_000L; ms += 2000)
        {
            var x = new Sample { Clock = new(ms, ms, t0 + ms), EpochId = 1, State = UseState.Input, SysIdle100ns = ms * 9000, SysTotal100ns = ms * 10_000, RamMib = 8192, RxB = 1000 * ms, TxB = 100 * ms };
            s.AddRaw(boot, x);
            s.Add(boot, e.Add(x));
            var end = ms - late;
            if (end % 10_000 == 0 && end > from * 60_000L) s.AddNet(PcTime.Key(boot, end), Slot(end), 0, 0, new Dictionary<long, (long, long)> { [a] = (1000, 200), [b] = (300, 50) });
        }
        s.FlushRollUp();
        return (a, b, boot);
    }

    [Fact]
    public void Imagem_aponta_para_o_aplicativo_so_enquanto_nao_houver_duvida()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long a = s.AppId("app:navegador", "nav.exe", "Navegador", "app"), b = s.AppId("app:outro", "nav.exe", "Outro", "app");
        Assert.Null(s.AppOfImage("nav.exe"));
        s.LearnImage("NAV.exe", a); s.LearnImage("nav.exe", a);
        Assert.Equal(a, s.AppOfImage("nav.exe"));
        s.LearnImage("nav.exe", b); Assert.Null(s.AppOfImage("nav.exe"));
        s.LearnImage("nav.exe", a); Assert.Null(s.AppOfImage("nav.exe"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(150_000)] // trecho que chega depois de o minuto fechar refaz o minuto
    public void Ranking_fecha_em_minutos_e_em_trechos(int late)
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var t0 = (Now - 5 * 3_600_000) / 60_000 * 60_000;
        long a = 0, b = 0;
        s.Transaction(() => (a, b, _) = Fill(s, t0, 260, late: late));

        // Uma hora inteira, por minutos: 360 trechos. O período tem mais de 3 h para não usar o detalhe
        var n = s.NetApps(new(t0, t0 + 200 * 60_000), Now);
        Assert.Equal(60, n.ResolutionS);
        Assert.Equal(1200 * 1200, n.Apps.Single(x => x.Id == a).Total);
        Assert.Equal(350 * 1200, n.Apps.Single(x => x.Id == b).Total);
        Assert.Equal(1550 * 1200, n.Attributed);
        Assert.Equal(100 * 1200, n.Unattributed);
        Assert.Equal((200 * 60_000, 0), (n.CovMs, n.LostMs));
        Assert.Equal(t0, n.SinceUtcMs);

        // Cinco minutos, por trechos de 10 s. A placa sai do detalhe de 2 s: 1.000 bytes por ms
        var f = s.NetApps(new(t0 + 600_000, t0 + 900_000), Now);
        Assert.Equal(10, f.ResolutionS);
        Assert.Equal(1550 * 30, f.Attributed);
        Assert.Equal(300_000_000, f.Period!.RxB);
        Assert.Equal(30_000_000, f.Period.TxB);
        Assert.Equal(8, f.Period.RxMaxMbit, 6);
        Assert.Equal(300_000, f.Period.CovMs);

        // Um trecho que corta as leituras no meio leva só a parte dele
        Assert.Equal(3_000_000, s.NetApps(new(t0 + 601_000, t0 + 604_000), Now).Period!.RxB);
    }

    [Fact]
    public void Antes_da_leitura_e_ausencia_e_com_leitura_sem_trafego_e_zero()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var t0 = (Now - 2 * 3_600_000) / 60_000 * 60_000;
        long a = 0, c = 0;
        s.Transaction(() =>
        {
            (a, _, var boot) = Fill(s, t0, 10);
            c = s.AppId("c", "c.exe", "Parado", "app");
        });
        var n = s.NetApps(new(t0 - 7_200_000, t0 - 3_600_000), Now);
        Assert.Empty(n.Apps);
        Assert.Equal(0, n.CovMs + n.LostMs);

        var line = s.NetSeries(new(a, t0 - 60_000, 10, 18), Now);
        Assert.All(line.Rx[..6], x => Assert.Null(x));
        Assert.All(line.Rx[6..], x => Assert.Equal(1000 * 8 / 10_000.0 / 1000, x!.Value, 6));
        Assert.All(s.NetSeries(new(c, t0, 10, 18), Now).Rx, x => Assert.Equal(0f, x));
        Assert.Equal(60, s.NetSeries(new(a, t0, 60, 10), Now).ResolutionS);
        Assert.Equal(1000 * 8 / 10_000.0 / 1000, s.NetSeries(new(a, t0, 60, 8), Now).Rx[3]!.Value, 6);
    }

    [Fact]
    public void Minuto_aberto_entra_uma_vez_so()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var t0 = Now / 60_000 * 60_000 - 20 * 60_000;
        s.Transaction(() => Fill(s, t0, 20));
        var n = s.NetApps(new(t0 - 4 * 3_600_000, Now), Now); // longo: minutos fechados mais o fim em trechos
        Assert.Equal(1550 * 120, n.Attributed);
        Assert.Equal(20 * 60_000, n.CovMs);
    }

    [Fact]
    public void Horas_prontas_servem_ao_periodo_longo_e_perda_aparece()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var t0 = (Now - 30 * 3_600_000) / 3_600_000 * 3_600_000;
        s.Transaction(() =>
        {
            var (_, _, boot) = Fill(s, t0, 130);
            s.AddNet(PcTime.Key(boot, 100 * 60_000L), Slot(100 * 60_000, -10_000, 10_000, 0), 5, 6, new Dictionary<long, (long, long)>());
            s.FlushRollUp();
        });
        var n = s.NetApps(new(Now - 5 * 86_400_000L, Now), Now);
        Assert.Equal(3600, n.ResolutionS);
        Assert.Equal(10_000, n.LostMs);
        Assert.Equal((5, 6), (n.VpnRxB, n.VpnTxB));
        Assert.True(n.Attributed >= 1550 * 6 * 127);
        Assert.Empty(s.NetApps(new(t0 - 86_400_000 * 9, t0 - 86_400_000 * 5), Now).Apps);
    }

    [Fact]
    public void Banco_v2_vira_v3_com_copia_antes_e_sem_inventar_rede_antiga()
    {
        var file = Path.Combine(_dir, "v2.db");
        long t0 = Now - 3 * 3_600_000;
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            c.Open();
            foreach (var n in new[] { "schema_v1.sql", "schema_v2.sql" })
            {
                using var r = typeof(Store).Assembly.GetManifestResourceStream(n)!;
                using var q = c.CreateCommand();
                q.CommandText = new StreamReader(r).ReadToEnd(); q.ExecuteNonQuery();
            }
            using var k = c.CreateCommand();
            k.CommandText = $"INSERT INTO setting VALUES('marca','v2'); INSERT INTO app(app_id,key_hash,name,kind) VALUES(1,x'01','Velho','app'); INSERT INTO boot(boot_id,guid,start_utc_ms) VALUES(1,x'02',{t0}); " +
                $"INSERT INTO epoch VALUES(1,{1L << 36},x'03','x'); INSERT INTO host_min(t0,len_ms,utc_ms,epoch_id,flags,awake_ms,asleep_ms,input_ms,present_ms,noinput_ms,locked_ms,nosession_ms,agentlost_ms,cpu_cov_ms,gpu_cov_ms,both_cov_ms,away_both_cov_ms,load_cov_ms,net_cov_ms) VALUES({1L << 36},60000,{t0},1,0,60000,0,60000,0,0,0,0,0,0,0,0,0,0,0); INSERT INTO app_min(t0,app_id,cpu_ms) VALUES({1L << 36},1,5)";
            k.ExecuteNonQuery();
        }
        using (var s = new Store(file))
        {
            Assert.Equal("v2", s.Setting("marca"));
            Assert.Equal(5, s.Apps(new(t0 - 1, t0 + 60_000)).Single().CpuMs);
            var n = s.NetApps(new(t0 - 1, t0 + 60_000), Now);
            Assert.Empty(n.Apps);
            Assert.Null(n.SinceUtcMs);
        }
        // A volta: a cópia guardada ainda é v2 e abre no programa antigo
        using var old = new SqliteConnection($"Data Source={Path.Combine(_dir, "lastro-antes-da-v3.db")};Mode=ReadOnly;Pooling=False");
        old.Open();
        using var v = old.CreateCommand();
        v.CommandText = "PRAGMA user_version";
        Assert.Equal(2L, v.ExecuteScalar());
        v.CommandText = "SELECT count(*) FROM host_min";
        Assert.Equal(1L, v.ExecuteScalar());
        Assert.False(File.Exists(Path.Combine(_dir, "lastro-antes-da-v2.db")));
    }

    [Fact]
    public void Copia_restaurada_responde_igual_e_apagar_leva_a_rede_junto()
    {
        var q = new RangeRequest((Now - 2 * 3_600_000) / 60_000 * 60_000, Now);
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long a = 0;
        s.Transaction(() => (a, _, _) = Fill(s, q.FromUtcMs, 15));
        var copy = s.Backup(Path.Combine(_dir, "c"), DateTime.Now);
        using (var r = new Store(copy))
            Assert.Equal(s.NetApps(q, Now).Attributed, r.NetApps(q, Now).Attributed);
        s.Transaction(() => s.MakePrivate(a, ["a.exe"], true));
        Assert.DoesNotContain(s.NetApps(q, Now).Apps, x => x.Id == a);
    }

    [Fact]
    public void Reinicio_no_meio_do_trecho_soma_e_nao_substitui()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var t0 = Now - 600_000;
        s.Transaction(() =>
        {
            var boot = s.EnsureBoot(10, new(0, 0, t0));
            var a = s.AppId("a", "a.exe", "A", "app");
            var t = PcTime.Key(boot, 20_000);
            s.AddNet(t, Slot(20_000, 4000), 0, 0, new Dictionary<long, (long, long)> { [a] = (10, 1) });
            s.AddAppTick(t, a, 7, null, 0, 0); // a leitura de CPU no mesmo instante não apaga a rede
            s.AddNet(t, Slot(20_000, 6000), 0, 0, new Dictionary<long, (long, long)> { [a] = (5, 1) });
            s.AddRaw(boot, new() { Clock = new(0, 0, t0), EpochId = s.EnsureEpoch(PcTime.Key(boot, 0), t0, []) });
        });
        var n = s.NetApps(new(t0, t0 + 60_000), Now);
        Assert.Equal((17, 10_000), (n.Attributed, n.CovMs));
    }

    [Fact]
    public void Curva_comeca_no_minuto_em_que_a_leitura_ligou()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var hour = (Now - 8 * 3_600_000) / 3_600_000 * 3_600_000;
        long a = 0;
        s.Transaction(() => (a, _, _) = Fill(s, hour + 40 * 60_000, 100)); // ligou aos 40 min da hora
        var l = s.NetSeries(new(a, hour - 3_600_000, 120, 90), Now);
        Assert.Equal(60, l.ResolutionS);
        Assert.All(l.Rx[..50], x => Assert.Null(x)); // 1 h e 40 min antes
        Assert.NotNull(l.Rx[51]);
    }

    [Fact]
    public void Queda_antiga_guardada_nao_esconde_o_que_so_existe_em_minutos()
    {
        var file = Path.Combine(_dir, "t.db");
        var t0 = (Now - 6 * 3_600_000) / 60_000 * 60_000;
        using (var s = new Store(file)) s.Transaction(() => Fill(s, t0, 120));
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            // Como depois do prazo: só sobra o detalhe em volta da queda, nos 10 primeiros minutos, e o dos 10 últimos
            c.Open();
            using var k = c.CreateCommand();
            k.CommandText = "PRAGMA foreign_keys=OFF; INSERT INTO keep_range SELECT min(t),min(t)+600000,1 FROM raw; DELETE FROM raw WHERE t>(SELECT min(t)+600000 FROM raw) AND t<(SELECT max(t)-600000 FROM raw); DELETE FROM app_tick; DELETE FROM net_tick;";
            k.ExecuteNonQuery();
        }
        using var r = new Store(file);
        Assert.InRange(r.RawSince(), t0 + 109 * 60_000, t0 + 111 * 60_000);
        var n = r.NetApps(new(t0 + 30 * 60_000, t0 + 60 * 60_000), Now);
        Assert.Equal(1550 * 180, n.Attributed);
        Assert.Null(n.Period);
    }
}
