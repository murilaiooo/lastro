using Lastro.Core;
using Lastro.Contracts;
using Lastro.Storage;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage.Tests;

/// <summary>Dias, jogos, aplicativos e a passagem de v1 para v2. Valores esperados feitos à mão.</summary>
public sealed class DetailTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro").FullName;
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }
    private static readonly long Noon = new DateTimeOffset(DateTime.Today.AddDays(-2).AddHours(12)).ToUnixTimeMilliseconds();

    // Jogo em 0-20, 25-45 (intervalo de 5 min, mesma partida) e 60-75 min (15 min depois, outra). 100 W de CPU e 50 W de GPU
    private static void Fill(Store s, out long game, int minutes = 80, bool otherUsesGpu = false)
    {
        var boot = s.EnsureBoot(10, new(0, 0, Noon));
        s.EnsureEpoch(PcTime.Key(boot, 0), Noon, []);
        long g = game = s.AppId("jogo", "x.exe", "Jogo X", "game"), other = s.AppId("outro", "o.exe", "Outro", "app");
        var e = s.Resume(boot, 900);
        for (long ms = 0; ms <= minutes * 60_000L; ms += 2000)
        {
            var play = ms / 60_000.0 is (> 0 and <= 20) or (> 25 and <= 45) or (> 60 and <= 75);
            var x = new Sample
            {
                Clock = new(ms, ms, Noon + ms), EpochId = 1, State = UseState.Input, FgAppId = play ? g : other, CpuPwh = (long)(100.0 * ms / 3.6e6 * 1e12), CpuSrc100ns = ms * 10_000,
                GpuMj = 50 * ms, GpuMw = 50_000, GpuC = 60, GpuUtil = play ? 90 : 0, GpuThr = 4, SysIdle100ns = ms * 9000, SysTotal100ns = ms * 10_000, RamMib = 8192, RxB = 1000 * ms, TxB = 10 * ms,
            };
            s.AddRaw(boot, x);
            if (otherUsesGpu && !play && ms % 10_000 == 0 && ms > 0) s.AddAppTick(PcTime.Key(boot, ms), other, 100, 9000, 0, 0);
            if (ms % 120_000 == 0 && ms > 0) s.AddAppMem(PcTime.Key(boot, ms), g, 120_000, 1000 + ms / 120_000);
            s.Add(boot, e.Add(x));
        }
    }

    [Fact]
    public void Partidas_dias_e_aplicativos_fecham_com_a_conta_a_mao()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long game = 0;
        s.Transaction(() => { Fill(s, out game); s.FlushRollUp(); });
        var q = new RangeRequest(Noon - 3_600_000, Noon + 3 * 3_600_000);

        var g = s.Games(q).OrderBy(x => x.FromUtcMs).ToArray();
        Assert.Equal(2, g.Length);
        Assert.Equal(40 * 60_000, g[0].PlayedMs, 120_000.0);
        Assert.Equal(15 * 60_000, g[1].PlayedMs, 120_000.0);
        Assert.Equal(150, g[0].AvgW!.Value, 1);

        var d = Assert.Single(s.Days(q, Noon + 86_400_000 * 2));
        Assert.Equal(80 * 60_000, d.UseMs, 125_000.0); // o motor segura até 90 s antes de fechar o minuto
        Assert.Equal(150.0 * 80 / 60 / 1000, d.CpuKwh + d.GpuKwh, .006);
        Assert.Equal(55 * 60_000, d.GameMs, 180_000.0);

        var app = s.Apps(q).Single(a => a.Id == game);
        Assert.Equal(1039L, app.RamMaxMib!.Value); // última amostra de um minuto já fechado: aos 78 min
        Assert.Equal(80 * 60_000, app.OpenMs!.Value, 240_000.0);
        var h = s.AppHistory(new(game, q.FromUtcMs, q.ToUtcMs));
        Assert.Equal(app.FgMs, h.FgMs.Sum());

        // Parada, a placa acusa limite de potência. Só conta enquanto trabalha
        Assert.Equal(55 * 60_000, s.Summary(q, q.ToUtcMs).PowerLimitMs!.Value, 180_000.0);

        Assert.True(s.EditApp(game, "Outro nome", "app"));
        Assert.Empty(s.Games(q));
    }

    [Fact]
    public void Partida_gravada_continua_depois_que_os_minutos_vencem()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long game = 0;
        s.Transaction(() => { Fill(s, out game); s.FlushRollUp(); });
        var q = new RangeRequest(Noon - 3_600_000, Noon + 3 * 3_600_000);
        var before = s.Games(q).OrderBy(x => x.FromUtcMs).ToArray();

        // Logo depois do fim, a segunda partida ainda pode continuar: só a primeira entra
        int Save(long now) { var n = 0; s.Transaction(() => n = s.SaveGames(now, 90)); return n; }
        Assert.Equal(1, Save(Noon + 80 * 60_000));
        Assert.Equal(1, Save(Noon + 3 * 3_600_000));
        Assert.Equal(0, Save(Noon + 4 * 3_600_000)); // não repete

        s.Transaction(() => s.Clean(Noon + 100 * 86_400_000L, 7, 90, 100));
        var after = s.Games(q).OrderBy(x => x.FromUtcMs).ToArray();
        Assert.Equal(before, after);

        Assert.True(s.EditApp(game, "Novo nome", "game"));
        Assert.All(s.Games(q), g => Assert.Equal("Novo nome", g.Name));
        Assert.True(s.EditApp(game, "Novo nome", "app"));
        Assert.Empty(s.Games(q));
    }

    [Fact]
    public void Partida_traz_FPS_dos_minutos_medidos_e_guarda_depois_da_limpeza()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long game = 0;
        s.Transaction(() => { Fill(s, out game); s.FlushRollUp(); });
        // Primeira partida: 19 minutos a 100 FPS e um a 50 FPS. Quadros = 19 × 6000 + 3000 = 117000 em 20 × 60 s = 1200 s: 97,5 FPS
        s.Transaction(() =>
        {
            for (var m = 1; m <= 20; m++)
            {
                var b = new Lastro.Core.Frames.FrameMinuteBuilder();
                var (n, ms) = m == 10 ? (3000, 20.0) : (6000, 10.0);
                for (var i = 0; i < n; i++) b.Add(new(0, ms, ms, "Hardware: Independent Flip"));
                s.AddFrameMinute(b.Take(game, Noon + m * 60_000L)!);
            }
        });
        var q = new RangeRequest(Noon - 3_600_000, Noon + 3 * 3_600_000);
        var first = s.Games(q).MinBy(x => x.FromUtcMs)!;
        Assert.Equal(97.5, first.AvgFps!.Value, 6);
        Assert.InRange(first.Low1Fps!.Value, 49.5, 50.5); // 3000 de 117000 quadros a 20 ms passam de 1 %
        Assert.Equal("Hardware: Independent Flip", first.PresentMode);
        Assert.All(s.Games(q).Where(x => x.FromUtcMs != first.FromUtcMs), g => Assert.Null(g.AvgFps));

        var saved = 0; s.Transaction(() => saved = s.SaveGames(Noon + 3 * 3_600_000, 90));
        Assert.Equal(2, saved);
        Assert.Equal(97.5, s.Games(q).MinBy(x => x.FromUtcMs)!.AvgFps!.Value, 6);
        s.Transaction(() => s.Clean(Noon + 100 * 86_400_000L, 7, 90, 100));
        Assert.Null(s.Frames(game, 0, long.MaxValue)); // os minutos venceram
        Assert.Equal(97.5, s.Games(q).MinBy(x => x.FromUtcMs)!.AvgFps!.Value, 6); // a partida guardou
    }

    [Fact]
    public void Destinos_somam_por_hora_respeitam_exclusao_prazo_e_apagar()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long game = 0;
        s.Transaction(() => { Fill(s, out game); s.FlushRollUp(); });
        var hour = Noon / 3_600_000 * 3_600_000;
        s.Transaction(() =>
        {
            s.AddDest(hour, game, "jogo.com", 0, 100, 10);
            s.AddDest(hour, game, "jogo.com", 0, 50, 5);
            s.AddDest(hour, game, "", 2, 7, 0);
        });
        var q = new RangeRequest(hour, hour + 3_600_000);
        var r = s.Destinations(q, true, null);
        Assert.Equal([("jogo.com", 0, 150L, 15L), ("", 2, 7L, 0L)], r.Rows.Select(x => (x.Domain, x.Kind, x.RxB, x.TxB)));
        Assert.Equal(hour, r.SinceUtcMs);
        s.Transaction(() => s.SkipDest(new(game, true)));
        s.Transaction(() => s.AddDest(hour, game, "outro.com", 1, 1, 1));
        r = s.Destinations(q, true, null);
        Assert.Empty(r.Rows);
        Assert.Equal("Jogo X", Assert.Single(r.Skipped).Name);
        s.Transaction(() => { s.SkipDest(new(game, false)); s.AddDest(hour - 40 * 86_400_000L, game, "velho.com", 0, 1, 1); s.AddDest(hour, game, "novo.com", 0, 1, 1); });
        s.Transaction(() => s.Clean(hour + 60_000));
        Assert.Equal(["novo.com"], s.Destinations(new(0, hour + 3_600_000), true, null).Rows.Select(x => x.Domain));
        s.Transaction(() => s.EraseDest());
        Assert.Empty(s.Destinations(q, true, null).Rows);
    }

    [Fact]
    public void Medicao_de_benchmark_grava_anota_e_apaga()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        long game = 0;
        s.Transaction(() => { Fill(s, out game); s.FlushRollUp(); });
        var run = new Lastro.Core.Frames.BenchRun(game, "x", 1, 0, Noon + 60_000, 0);
        for (var i = 0; i < 1000; i++) run.Add(new(0, 10, 10, null));
        var row = new BenchRow(0, game, "x", Noon + 60_000, Noon + 70_000, run.Summary(), 300, 100, 200, 70, 95, 40, run.Timeline(), null);
        long id = 0;
        s.Transaction(() => id = s.SaveBench(row, 1, 2, 1));
        var q = new RangeRequest(Noon, Noon + 3_600_000);
        var got = Assert.Single(s.Benches(q));
        Assert.Equal((id, "Jogo X", 100.0, 600), (got.Id, got.Name, Math.Round(got.Frames.AvgFps!.Value, 6), got.Timeline.Length));
        Assert.True(s.EditBench(new(id, "  driver novo  ")));
        Assert.Equal("driver novo", Assert.Single(s.Benches(q)).Note);
        Assert.True(s.EditBench(new(id, null, Delete: true)));
        Assert.Empty(s.Benches(q));
        Assert.False(s.EditBench(new(id, "x")));
    }

    [Fact]
    public void Contexto_do_evento_traz_o_jogo_a_carga_e_a_dica()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        s.Transaction(() => { Fill(s, out _); s.FlushRollUp(); });
        var c = s.EventContext(new(Noon + 10 * 60_000, "gpu_reset"));
        Assert.Equal("Jogo X", c.FgApp);
        Assert.Equal("Jogo X", c.Game?.Name);
        Assert.Equal(60, c.GpuC!.Value, 1);
        Assert.Equal(50, c.GpuW!.Value, 1);
        Assert.NotNull(c.Hint);
        Assert.Equal(0, c.SameKind30d);
        var quiet = s.EventContext(new(Noon + 52 * 60_000, "boot"));
        Assert.Equal("Outro", quiet.FgApp);
        Assert.Null(quiet.Game);
        Assert.Null(quiet.Hint);
    }

    [Fact]
    public void App_que_usa_a_GPU_na_frente_vira_sugestao_de_jogo_ate_ser_recusado()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        s.Transaction(() => { Fill(s, out _, otherUsesGpu: true); s.FlushRollUp(); });
        var h = Assert.Single(s.GameHints(Noon + 2 * 3_600_000));
        Assert.Equal("Outro", h.Name);
        Assert.InRange(h.FgMs, 20 * 60_000, 30 * 60_000);
        var ok = false;
        s.Transaction(() => ok = s.DismissGameHint(h.AppId));
        Assert.True(ok);
        Assert.Empty(s.GameHints(Noon + 2 * 3_600_000));
        Assert.Empty(s.GameHints(Noon + 30 * 86_400_000L)); // fora dos 14 dias
    }

    [Fact]
    public void Banco_v1_vira_v2_com_copia_antes_e_sem_perder_minuto()
    {
        var file = Path.Combine(_dir, "v1.db");
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            c.Open();
            using var r = typeof(Store).Assembly.GetManifestResourceStream("schema_v1.sql")!;
            using var q = c.CreateCommand();
            q.CommandText = new StreamReader(r).ReadToEnd(); q.ExecuteNonQuery();
            q.CommandText = "INSERT INTO setting VALUES('marca','v1')"; q.ExecuteNonQuery();
        }
        using (var s = new Store(file))
        {
            Assert.Equal("v1", s.Setting("marca"));
            s.Transaction(() => Fill(s, out _, 5));
            Assert.NotEmpty(s.Apps(new(Noon, Noon + 600_000)));
        }
        Assert.True(File.Exists(Path.Combine(_dir, "lastro-antes-da-v2.db")));
        using var again = new Store(file); // abrir de novo não migra outra vez
        Assert.Equal("v1", again.Setting("marca"));
    }

    [Theory]
    [InlineData(0, 7, false)]
    [InlineData(1, 7, true)]
    [InlineData(31, 7, false)]
    [InlineData(5, 2, false)]
    public void Ajuste_fora_do_limite_e_recusado(int idle, int raw, bool ok) => Assert.Equal(ok, (new ServiceSettings { IdleMinutes = idle, RawDays = raw }).Valid);
}
