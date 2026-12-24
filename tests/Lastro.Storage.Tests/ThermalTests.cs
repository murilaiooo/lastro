using Lastro.Contracts;
using Lastro.Core;
using Lastro.Core.Thermal;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage.Tests;

/// <summary>Histórico térmico no banco: pico que não some, queda, volta desfeita, cota, migração. Valores feitos à mão.</summary>
public sealed class ThermalTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro-termica").FullName;
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }
    private string Db => Path.Combine(_dir, "t.db");
    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    /// <summary>Hora civil exata, cinco horas atrás. O tempo do PC começa um minuto antes.</summary>
    private static readonly long T0 = Now / 3_600_000 * 3_600_000 - 5 * 3_600_000;
    private const long Start = 60_000, Offset0 = 60_000;
    private static readonly Inventory Inv = new(1, [new("t", SensorKind.Temperature, "f", "Peça", "Núcleo", 5000), new("r", SensorKind.Rpm, "f", "Peça", "Ventoinha", 5000)], []);

    /// <param name="up">Há quanto tempo o PC está ligado. Reabrir na mesma partida nunca acontece antes do que já foi lido.</param>
    private static long Open(Store s, long bootNumber = 10, long t0 = 0, long up = 0)
    {
        t0 = t0 == 0 ? T0 : t0;
        var boot = s.EnsureBoot(bootNumber, new(up, up, t0 - Offset0 + up));
        s.EnsureEpoch(PcTime.Key(boot, 0), t0 - Offset0, []);
        return boot;
    }

    /// <summary>Uma linha bruta a cada 2 s, e uma leitura térmica a cada <paramref name="every"/> ms. <c>ms</c> 0 é a hora cheia.</summary>
    private static void Feed(Store s, MinuteEngine e, long boot, long from, long to, int every, Func<long, double?> temp, Func<long, double?> rpm)
    {
        for (var at = from; at < to; at += 1000)
        {
            var pc = at + Start;
            if (at % 2000 == 0)
            {
                var x = new Sample { Clock = new(pc, pc, T0 + at), EpochId = 1, State = UseState.Input, SysIdle100ns = pc * 9000, SysTotal100ns = pc * 10_000, RamMib = 8192 };
                s.AddRaw(boot, x); s.Add(boot, e.Add(x));
            }
            if (at % every != 0) continue;
            SensorReading R(int i, double? v) => SensorReading.Of(Inv.Sensors[i], v, pc);
            s.AddThermal(boot, [new(at, 1, pc, new Dictionary<string, SensorReading> { ["t"] = R(0, temp(at)), ["r"] = R(1, rpm(at)) }, new Dictionary<string, ControlReading>())], T0 - Start);
        }
    }
    private static void Sync(Store s, long boot) => s.ThermalSync(Inv, boot, Start, T0);
    private static float[] Of(byte[] b) => SensorLine.Unpack(b);

    [Fact]
    public void Pico_de_um_segundo_aparece_no_grafico_e_no_resumo()
    {
        using var s = new Store(Db); const long spike = 37 * 60_000 + 3000; // entre dois quadros de 5 s
        s.Transaction(() =>
        {
            var boot = Open(s); var e = s.Resume(boot, 900); Sync(s, boot);
            Feed(s, e, boot, 0, 3 * 3_600_000, 1000, at => at == spike ? 90 : 50, _ => 1000);
        });
        long t = s.SensorId("t")!.Value, r = s.SensorId("r")!.Value;
        var g = s.ThermalSeries(new([t, r], T0, 60, 180), Now); var line = g.Lines.Single(l => l.Id == t);
        Assert.Equal(60, g.ResolutionS);
        Assert.Equal(90, Of(line.Max)[37]); Assert.Equal(50, Of(line.Min)[37]); Assert.All(Of(line.Max).Where((_, i) => i != 37), v => Assert.Equal(50, v));
        Assert.Equal((50 * 59 + 90) / 60.0, Of(line.Mean)[37], .05);
        Assert.All(Of(g.Lines.Single(l => l.Id == r).Mean), v => Assert.Equal(1000, v));
        // A hora inteira, pelo resumo de hora
        var h = s.ThermalSeries(new([t], T0, 3600, 2), Now).Lines[0];
        Assert.Equal(90, Of(h.Max)[0]); Assert.Equal(50, Of(h.Max)[1]); Assert.Equal((50 * 3599 + 90) / 3600.0, Of(h.Mean)[0], .01);
        var st = s.ThermalStats([t], T0, T0 + 4 * 3_600_000, Now).Single();
        Assert.Equal((50, 90), (st.Min, st.Max)); Assert.InRange(st.MaxUtcMs, T0 + spike - 1000, T0 + spike + 1000); Assert.Equal(3 * 3_600_000, st.CovMs, 6000.0);
    }

    [Fact]
    public void Pico_historico_de_um_periodo_nao_inclui_leituras_posteriores()
    {
        using var s = new Store(Db);
        s.Transaction(() =>
        {
            var boot = Open(s); var e = s.Resume(boot, 900); Sync(s, boot);
            Feed(s, e, boot, 0, 4 * 60_000, 5000, at => at < 120_000 ? 42 : 61, _ => 1000);
        });
        var id = s.SensorId("t")!.Value;
        var earlier = s.ThermalStats([id], T0, T0 + 60_000, Now).Single();
        var later = s.ThermalStats([id], T0 + 120_000, T0 + 240_000, Now).Single();
        Assert.Equal(42, earlier.Max);
        Assert.Equal(61, later.Max);
    }

    [Fact]
    public void Sensor_mudo_e_pc_suspenso_ficam_em_branco()
    {
        using var s = new Store(Db);
        s.Transaction(() =>
        {
            var boot = Open(s); var e = s.Resume(boot, 900); Sync(s, boot);
            Feed(s, e, boot, 0, 20 * 60_000, 5000, at => at is >= 600_000 and < 900_000 ? null : 40, _ => 900);
            Feed(s, e, boot, 40 * 60_000, 50 * 60_000, 5000, _ => 40, _ => 900);
        });
        var l = s.ThermalSeries(new([s.SensorId("t")!.Value], T0, 60, 50), Now).Lines[0]; var m = Of(l.Mean);
        Assert.All(m[..10], v => Assert.Equal(40, v));
        Assert.All(m[11..15], v => Assert.True(float.IsNaN(v))); Assert.All(m[21..40], v => Assert.True(float.IsNaN(v)));
        Assert.All(m[41..50], v => Assert.Equal(40, v));
        Assert.DoesNotContain(Of(l.Min), v => v == 0);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Queda_refaz_os_blocos_das_linhas_brutas(bool sameBoot)
    {
        const long cut = 2 * 3_600_000 + 25 * 60_000; double? T(long at) => 40 + at / 60_000 % 30;
        using (var s = new Store(Db)) s.Transaction(() => { var boot = Open(s); var e = s.Resume(boot, 900); Sync(s, boot); Feed(s, e, boot, 0, cut, 5000, T, _ => 1200); }); // sem fechar nada, como num corte de energia
        using var d = new Store(Db);
        d.Transaction(() =>
        {
            if (sameBoot) { var b = Open(d, up: Offset0 + cut + 5000); d.Resume(b, 900); return; }
            var boot = d.EnsureBoot(11, new(0, 0, T0 + cut + 120_000)); d.EnsureEpoch(PcTime.Key(boot, 0), T0 + cut + 120_000, []); d.RepairDeadBoots(boot, 900); d.Resume(boot, 900);
        });
        var id = d.Sensors().Single(x => x.Name == "Núcleo").Id; var m = d.ThermalSeries(new([id], T0, 60, 150), Now).Lines[0];
        for (var i = 1; i < 145; i++) Assert.Equal(40 + i % 30, Of(m.Mean)[i], .5);
        Assert.True(float.IsNaN(Of(m.Mean)[147]));
        Assert.Equal((1200, 1200), d.ThermalStats([d.Sensors().Single(x => x.Name == "Ventoinha").Id], T0, T0 + cut, Now).Select(x => (x.Min, x.Max)).Single());
    }

    [Fact]
    public void Volta_desfeita_nao_perde_nem_duplica()
    {
        using var s = new Store(Db); long boot = 0; MinuteEngine e = null!;
        s.Transaction(() => { boot = Open(s); e = s.Resume(boot, 900); Sync(s, boot); Feed(s, e, boot, 0, 30 * 60_000, 5000, _ => 45, _ => 800); });
        Assert.Throws<InvalidOperationException>(() => s.Transaction(() => { Feed(s, e, boot, 30 * 60_000, 31 * 60_000, 5000, _ => 99, _ => 800); throw new InvalidOperationException(); }));
        s.Transaction(() => Feed(s, e, boot, 31 * 60_000, 70 * 60_000, 5000, _ => 45, _ => 800));
        var st = s.ThermalStats([s.SensorId("t")!.Value], T0, T0 + 70 * 60_000, Now).Single();
        Assert.Equal((45, 45), (st.Min, st.Max)); // o 99 nunca chegou ao banco
        Assert.Equal(69 * 60_000, st.CovMs, 15_000.0);
    }

    [Fact]
    public void Sensor_novo_abre_revisao_e_o_antigo_continua_legivel()
    {
        using var s = new Store(Db); var more = Inv with { Epoch = 2, Sensors = [.. Inv.Sensors, new("a", SensorKind.Temperature, "f", "Outra", "Nova", 5000)] };
        s.Transaction(() =>
        {
            var boot = Open(s); var e = s.Resume(boot, 900); Sync(s, boot);
            Feed(s, e, boot, 0, 10 * 60_000, 5000, _ => 41, _ => 800);
            s.ThermalSync(more, boot, Start + 600_000, T0 + 600_000);
            Feed(s, e, boot, 10 * 60_000, 20 * 60_000, 5000, _ => 47, _ => 800);
        });
        var m = Of(s.ThermalSeries(new([s.SensorId("t")!.Value], T0, 60, 20), Now).Lines[0].Mean);
        Assert.Equal(41, m[5]); Assert.Equal(47, m[15]);
        Assert.True(float.IsNaN(Of(s.ThermalSeries(new([s.SensorId("a")!.Value], T0, 60, 20), Now).Lines[0].Mean)[5]));
    }

    [Fact]
    public void Inventario_de_transacao_desfeita_nao_vaza_e_pode_ser_sincronizado_de_novo()
    {
        using var s = new Store(Db);
        long boot = 0;
        s.Transaction(() => { boot = Open(s); Sync(s, boot); });
        var before = s.SensorId("t");
        var inventory = Inv with { Sensors = [.. Inv.Sensors, new("novo", SensorKind.Temperature, "f", "Outra", "Nova", 1000)] };
        Assert.Throws<IOException>(() => s.Transaction(() =>
        {
            s.ThermalSync(inventory, boot, Start, T0);
            throw new IOException();
        }));
        Assert.True(s.ThermalNeedsSync);
        Assert.Null(s.SensorId("novo"));
        Assert.Equal(before, s.SensorId("t"));
        s.Transaction(() => s.ThermalSync(inventory, boot, Start, T0));
        Assert.False(s.ThermalNeedsSync);
        Assert.NotNull(s.SensorId("novo"));
    }

    /// <summary>Banco com blocos inventados: 300 de leitura, de 1 MB cada um, com os minutos que os resumem.</summary>
    private Store Full(bool unrelatedSummary = false)
    {
        using (var s = new Store(Db)) s.Transaction(() =>
        {
            var boot = Open(s); Sync(s, boot);
            if (unrelatedSummary) s.ThermalSync(Inv with { Sensors = [Inv.Sensors[0]] }, boot, Start, T0);
        });
        using var c = new SqliteConnection($"Data Source={Db};Pooling=False"); c.Open(); using var q = c.CreateCommand();
        using var tx = c.BeginTransaction(); q.Transaction = tx;
        q.CommandText = "INSERT INTO thermal_block(tier,revision,t0,t1,n,cost,body) VALUES($tier,$rev,$t,$t+99999,1,$cost,$body)";
        var tier = q.Parameters.Add("$tier", SqliteType.Integer);
        var revision = q.Parameters.Add("$rev", SqliteType.Integer);
        var time = q.Parameters.Add("$t", SqliteType.Integer);
        var cost = q.Parameters.Add("$cost", SqliteType.Integer);
        var body = q.Parameters.Add("$body", SqliteType.Blob);
        for (var i = 0; i < 300; i++)
        {
            var t = (1L << 36) + i * 100_000L;
            tier.Value = 0; revision.Value = 1; time.Value = t; cost.Value = 1_000_000;
            body.Value = BlockCodec.Encode(new(0, 1, [t], [[800], [41_000]], [[0], [0]]));
            q.ExecuteNonQuery();
            var rev = unrelatedSummary ? 2 : 1;
            tier.Value = 1; revision.Value = rev; cost.Value = 1000;
            var row = new Roll(800, 800, 800, 800, 800, 5000, 1, 0, 0, 0).Pack();
            var cols = (unrelatedSummary ? row : row.Concat(row)).Select(value => new long?[] { value }).ToArray();
            body.Value = BlockCodec.Encode(new(1, rev, [t], cols, null));
            q.ExecuteNonQuery();
        }
        q.Parameters.Clear();
        q.CommandText = "UPDATE thermal_tier SET blocks=300,cost=300000000 WHERE tier=0; UPDATE thermal_tier SET blocks=300,cost=300000 WHERE tier=1";
        q.ExecuteNonQuery();
        tx.Commit();
        return new Store(Db);
    }
    private object? Sql(string sql) { using var c = new SqliteConnection($"Data Source={Db};Mode=ReadOnly;Pooling=False"); c.Open(); using var q = c.CreateCommand(); q.CommandText = sql; return q.ExecuteScalar(); }

    [Fact]
    public void Cota_tira_os_mais_antigos_em_lotes_e_poupa_o_protegido()
    {
        using var s = Full();
        s.Transaction(() => s.ThermalPin(1, 0, 50_000, "user", null)); // protege o primeiro
        for (var i = 0; i < 10; i++) s.Transaction(() => s.ThermalClean(Now + i, limit: 20));
        var left = (long)Sql("SELECT sum(cost) FROM thermal_block")!;
        Assert.InRange(left, 200_000_000, 225_000_000); // alvo: 90 % de 250 MB, sem cortar muito além
        Assert.Equal(left, (long)Sql("SELECT sum(cost) FROM thermal_tier")!);
        Assert.Equal(1L, Sql($"SELECT count(*) FROM thermal_block WHERE tier=0 AND t0={1L << 36}"));
        Assert.Equal(0L, Sql($"SELECT count(*) FROM thermal_block WHERE tier=0 AND t0={(1L << 36) + 100_000}"));
        Assert.Equal(300L, Sql("SELECT count(*) FROM thermal_block WHERE tier=1")); // o resumo fica
        Assert.True((long)Sql("SELECT count(*) FROM thermal_event WHERE kind='limpeza'")! > 0); Assert.False(s.QuotaBlocked);
        Assert.Equal("ok", Sql("PRAGMA integrity_check"));
    }

    [Fact]
    public void Cota_nao_usa_resumo_de_outra_revisao_para_apagar_leituras()
    {
        using var s = Full(unrelatedSummary: true);
        s.Transaction(() => s.ThermalClean(Now));
        Assert.True(s.QuotaBlocked);
        Assert.Equal(300L, Sql("SELECT count(*) FROM thermal_block WHERE tier=0"));
    }

    [Fact]
    public void Recuperacao_ignora_bloco_corrompido_e_mantem_o_original()
    {
        using (var s = new Store(Db)) s.Transaction(() =>
        {
            var boot = Open(s); var engine = s.Resume(boot, 900); Sync(s, boot);
            Feed(s, engine, boot, 0, 70 * 60_000, 5000, _ => 45, _ => 850);
        });
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open(); using var q = c.CreateCommand();
            q.CommandText = "UPDATE thermal_block SET body=x'00' WHERE tier=1";
            q.ExecuteNonQuery();
        }
        using var d = new Store(Db);
        d.Transaction(() => d.Resume(Open(d, up: Offset0 + 71 * 60_000), 900));
        Assert.Equal(1L, Sql("SELECT count(*) FROM thermal_block WHERE tier=1 AND body=x'00'"));
        Assert.Equal(2L, Sql("SELECT count(*) FROM thermal_block WHERE tier=0"));
    }

    [Fact]
    public void Recuperacao_nao_recria_bloco_processado_e_apagado()
    {
        using (var s = new Store(Db)) s.Transaction(() =>
        {
            var boot = Open(s); var engine = s.Resume(boot, 900); Sync(s, boot);
            Feed(s, engine, boot, 0, 70 * 60_000, 5000, _ => 45, _ => 850);
            s.ThermalFlush();
        });
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open(); using var q = c.CreateCommand();
            q.CommandText = "DELETE FROM thermal_block; UPDATE thermal_tier SET blocks=0,cost=0";
            q.ExecuteNonQuery();
        }
        using var d = new Store(Db);
        d.Transaction(() => d.Resume(Open(d), 900));
        Assert.Equal(0L, Sql("SELECT count(*) FROM thermal_block"));
    }

    [Fact]
    public void Diminuir_o_limite_espera_um_dia_e_pode_ser_desfeito()
    {
        using var s = Full(); var small = new QuotaPolicy(QuotaBytes: 100_000_000); long N() => (long)Sql("SELECT count(*) FROM thermal_block WHERE tier=0")!;
        s.Transaction(() => Assert.True(s.SetThermalPolicy(new(QuotaBytes: 1_000_000_000), Now))); // aumentar vale já
        s.Transaction(() => Assert.False(s.SetThermalPolicy(small, Now)));
        s.Transaction(() => s.ThermalClean(Now + 86_399_000, limit: 500)); Assert.Equal(300, N());
        s.Transaction(s.CancelThermalPolicy); s.Transaction(() => s.ThermalClean(Now + 90_000_000, limit: 500)); Assert.Equal(300, N());
        s.Transaction(() => s.SetThermalPolicy(small, Now)); s.Transaction(() => s.ThermalClean(Now + 86_401_000, limit: 500)); Assert.InRange(N(), 80, 90);
        Assert.Throws<ArgumentException>(() => s.Transaction(() => s.SetThermalPolicy(new(QuotaBytes: 5), Now)));
    }

    [Fact]
    public void Tudo_protegido_para_de_aceitar_leitura_e_avisa_uma_vez()
    {
        using var s = Full(); s.Transaction(() => s.ThermalPin(1, 0, 100_000_000, "user", null));
        s.Transaction(() => s.ThermalClean(Now)); s.Transaction(() => s.ThermalClean(Now + 1000));
        Assert.True(s.QuotaBlocked); Assert.Equal(300L, Sql("SELECT count(*) FROM thermal_block WHERE tier=0")); Assert.Equal(1L, Sql("SELECT count(*) FROM thermal_event WHERE kind='cota'"));
    }

    [Fact]
    public void Modo_pausa_preserva_blocos_e_para_todas_as_camadas_de_historico()
    {
        using var s = Full();
        s.Transaction(() =>
        {
            var boot = Open(s); Sync(s, boot);
            var engine = new MinuteEngine();
            Assert.True(s.SetThermalPolicy(new(Action: QuotaAction.PauseHistory), Now));
            s.ThermalClean(Now);
            Feed(s, engine, boot, 0, 61 * 60_000, 5000, _ => 99, _ => 800);
            s.ThermalFlush();
        });
        Assert.True(s.QuotaBlocked);
        Assert.Equal(600L, Sql("SELECT count(*) FROM thermal_block"));
    }

    [Fact]
    public void Perfil_mexido_por_fora_nao_abre_e_revisao_igual_nao_repete()
    {
        var p = new ThermalProfile("p", "Quieto", [new FlatCurve("c", "c", 40)], []); int rev = 0;
        using (var s = new Store(Db)) s.Transaction(() => { Open(s); rev = s.SaveProfile(p, "user", Now); Assert.Equal(rev, s.SaveProfile(p, "user", Now + 1)); Assert.False(s.ProfileApproved(rev)); s.ApproveProfile(rev, Now); Assert.True(s.ProfileApproved(rev)); Assert.Equal(p.ToJson(), s.LoadProfile(rev)!.ToJson()); });
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False")) { c.Open(); using var q = c.CreateCommand(); q.CommandText = "UPDATE thermal_profile SET body=replace(body,'40','0')"; q.ExecuteNonQuery(); }
        using var d = new Store(Db); d.Transaction(() => Assert.Throws<InvalidDataException>(() => d.LoadProfile(rev)));
    }

    [Fact]
    public void Alerta_e_uma_linha_que_abre_e_fecha()
    {
        using var s = new Store(Db);
        s.Transaction(() => { Open(s); s.ThermalAlert(Now, null, "r", 2, "90 °C"); s.ThermalAlert(Now, Now + 5000, "r", 2, "91 °C"); s.ThermalAlert(Now + 9000, null, "r", 1, "80 °C"); });
        s.Transaction(s.CloseLostAlerts);
        var l = s.ThermalEvents(new(Now - 1, Now + 60_000)).OrderBy(x => x.UtcMs).ToArray();
        Assert.Equal(2, l.Length); Assert.Equal((Now + 5000, "91 °C"), (l[0].EndUtcMs, l[0].Detail)); Assert.Contains("não foi visto", l[1].Detail);
    }

    [Fact]
    public void Banco_v3_vira_v4_com_copia_antes_e_o_detalhe_antigo_continua()
    {
        var boot = 1L << 36; var t0 = Now - 3 * 3_600_000;
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open(); using var q = c.CreateCommand();
            foreach (var n in new[] { "schema_v1.sql", "schema_v2.sql", "schema_v3.sql" }) { using var r = new StreamReader(typeof(Store).Assembly.GetManifestResourceStream(n)!); q.CommandText = r.ReadToEnd(); q.ExecuteNonQuery(); }
            q.CommandText = $"INSERT INTO setting VALUES('marca','v3'); INSERT INTO app(app_id,key_hash,name,kind) VALUES(1,x'01','Velho','app'); INSERT INTO boot(boot_id,guid,start_utc_ms) VALUES(1,x'02',{t0}); INSERT INTO clock_map VALUES(1,0,{t0},'boot'); INSERT INTO epoch VALUES(1,{boot},x'03','x'); INSERT INTO app_tick(t,app_id,cpu_ms,rx_b,tx_b) VALUES({boot + 10_000},1,7,500,20)";
            q.ExecuteNonQuery();
        }
        using (var s = new Store(Db)) { Assert.Equal("v3", s.Setting("marca")); Assert.Empty(s.Sensors()); }
        Assert.Equal((6L, "ok", 7L), (Sql("PRAGMA user_version"), Sql("PRAGMA integrity_check"), Sql("SELECT cpu_ms FROM app_tick")));
        using var old = new SqliteConnection($"Data Source={Path.Combine(_dir, "lastro-antes-da-v4.db")};Mode=ReadOnly;Pooling=False"); old.Open(); using var v = old.CreateCommand();
        v.CommandText = "PRAGMA user_version"; Assert.Equal(3L, v.ExecuteScalar()); // o programa 1.2 abre esta cópia
        v.CommandText = "SELECT value FROM setting WHERE key='marca'"; Assert.Equal("v3", v.ExecuteScalar());
    }

    [Fact]
    public void Nova_tentativa_de_migracao_preserva_copia_anterior()
    {
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open(); using var q = c.CreateCommand();
            foreach (var n in new[] { "schema_v1.sql", "schema_v2.sql", "schema_v3.sql" })
            {
                using var r = new StreamReader(typeof(Store).Assembly.GetManifestResourceStream(n)!);
                q.CommandText = r.ReadToEnd();
                q.ExecuteNonQuery();
            }
        }
        var original = Path.Combine(_dir, "lastro-antes-da-v4.db");
        File.Copy(Db, original);
        var before = File.ReadAllBytes(original);
        using (var s = new Store(Db)) { }
        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.Single(Directory.GetFiles(_dir, "lastro-antes-da-v4-*.db"));
        Assert.Equal(6L, Sql("PRAGMA user_version"));
    }

    [Fact]
    public void Copia_de_seguranca_leva_a_termica_junto()
    {
        using var s = new Store(Db);
        s.Transaction(() => { var boot = Open(s); var e = s.Resume(boot, 900); Sync(s, boot); Feed(s, e, boot, 0, 70 * 60_000, 5000, at => 40 + at / 600_000, _ => 1000); s.ThermalFlush(); });
        var id = s.SensorId("t")!.Value; using var r = new Store(s.Backup(Path.Combine(_dir, "c"), DateTime.Now));
        Assert.Equal(s.ThermalStats([id], T0, Now, Now), r.ThermalStats([id], T0, Now, Now));
    }

    [Fact]
    public void Tensao_fica_so_ao_vivo_e_nao_atrapalha_a_gravacao()
    {
        using var s = new Store(Db); var with = Inv with { Sensors = [.. Inv.Sensors, new("v", SensorKind.Voltage, "f", "Peça", "Linha de 12 V", 5000)] };
        s.Transaction(() =>
        {
            var boot = Open(s); var e = s.Resume(boot, 900); s.ThermalSync(with, boot, Start, T0);
            Feed(s, e, boot, 0, 600_000, 1000, _ => 50, _ => 1000);
        });
        Assert.Null(s.SensorId("v")); Assert.NotNull(s.SensorId("t")); Assert.DoesNotContain(s.Sensors(), x => x.Kind == SensorKind.Voltage);
        Assert.Equal(50, Of(s.ThermalSeries(new([s.SensorId("t")!.Value], T0, 60, 10), Now).Lines[0].Max)[3]);
    }
}
