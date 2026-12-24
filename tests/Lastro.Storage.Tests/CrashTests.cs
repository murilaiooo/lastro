using Lastro.Contracts;
using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage.Tests;

/// <summary>Uma queda de ponta a ponta no banco: 20 min de leituras, corte, nova partida.</summary>
public sealed class CrashTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro-teste-").FullName;
    private static readonly long T0 = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds() / 60 * 60_000; // minuto civil exato: 20 min 30 s dão 21 minutos

    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }

    // 100 W de CPU, 50 W de GPU, 8 Mbit/s recebidos
    private static Sample At(long ms, long app) => new()
    {
        Clock = new(ms, ms, T0 + ms), EpochId = 1, State = UseState.Input, FgAppId = app,
        CpuPwh = (long)(100.0 * ms / 3.6e6 * 1e12), CpuSrc100ns = ms * 10_000, GpuMj = 50 * ms, GpuMw = 50_000, GpuC = 600, GpuUtil = 10,
        SysIdle100ns = ms * 10_000 * 9, SysTotal100ns = ms * 10_000 * 10, RamMib = 8192, RxB = 1000 * ms, TxB = 10 * ms,
    };

    [Fact]
    public void Queda_preserva_minutos_contexto_e_resposta()
    {
        var file = Path.Combine(_dir, "t.db");
        const long cut = 20 * 60_000 + 30_000;
        using (var s = new Store(file))
        {
            s.Transaction(() =>
            {
                var boot = s.EnsureBoot(10, new(0, 0, T0));
                Assert.Equal(1, s.EnsureEpoch(PcTime.Key(boot, 0), T0, []));
                var app = s.AppId("jogo:x", "x.exe", "Jogo X", "game");
                var engine = s.Resume(boot, 900);
                for (long ms = 0; ms <= cut; ms += 2000)
                {
                    var x = At(ms, app);
                    s.AddRaw(boot, x);
                    if (ms % 10_000 == 0) s.AddAppTick(PcTime.Key(boot, ms), app, 5000, 1000, 0, 0);
                    s.Add(boot, engine.Add(x));
                }
            });
        } // sem Flush: o último minuto só existe no bruto, como num corte de energia

        using var d = new Store(file);
        var next = T0 + cut + 180_000;
        WinEvent E(string kind, long rec, Dictionary<string, string> f) => new("p", 1, rec, next + 10_000, kind, 2, f);
        d.Transaction(() =>
        {
            var boot = d.EnsureBoot(11, new(0, 0, next));
            Assert.Equal(2, boot);
            d.AddEvents("System", 2, [E("boot_after_crash", 1, new() { ["BugcheckCode"] = "0" }), E("dirty_stop", 2, new() { ["stop_utc_ms"] = (T0 + cut - 40_000).ToString() })], boot, next);
            d.RepairDeadBoots(boot, 900);
            d.ResolveEnds(boot);
            d.ResolveEnds(boot); // repetir não duplica
        });

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var crash = Assert.Single(d.Events(new(T0, now)), e => e.Kind == "crash");
        Assert.Equal(T0 + cut, crash.UtcMs); // vale o último sinal do gravador, mais novo que o do Windows
        var i = d.Incident(crash.IncidentId!.Value)!;
        Assert.True(i.HasContext);
        Assert.Equal(100, i.Rows[0].M2!.Value, .5);
        Assert.Equal(50, i.Rows[1].M2!.Value, .5);
        Assert.Equal("Jogo X", Assert.Single(i.Apps).Name);

        var sum = d.Summary(new(T0 - 1000, next), now);
        Assert.Equal(cut, sum.InputMs, 2000.0);
        Assert.Equal(150.0 * cut / 3.6e9, sum.CpuKwh + sum.GpuKwh, 1e-4); // conta feita à mão: W x tempo
        Assert.Equal(1000.0 * cut, sum.RxB, 5000.0);
        Assert.Equal(0, sum.AgentLostMs);

        var g = d.Series(new(T0, 60, 24), now);
        Assert.Equal(150, g.SumW[5], .5f);
        Assert.Equal(8, g.Rx[5], .1f);
        Assert.Equal((byte)GroundKind.Lost, g.Ground[22]);
        Assert.True(float.IsNaN(g.SumW[22]));
        Assert.Equal(d.Series(new(T0 + 300_000, 1, 60), now).SumW[30], g.SumW[5], .5f); // bruto e minuto contam a mesma história

        Assert.Equal(crash.IncidentId, d.PendingIncident(now));
        var answered = false;
        d.Transaction(() => answered = d.Answer(crash.IncidentId.Value, "went_black", now));
        Assert.True(answered);
        Assert.Null(d.PendingIncident(now));

        var copy = d.Backup(Path.Combine(_dir, "b"), DateTime.Now);
        using var c = new SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT count(*) FROM host_min";
        Assert.Equal(21L, q.ExecuteScalar());
    }

    [Fact]
    public void Aplicativo_privado_perde_o_nome_e_nao_volta()
    {
        using var s = new Store(Path.Combine(_dir, "p.db"));
        s.Transaction(() =>
        {
            var id = s.AppId("app:segredo", "segredo.exe", "Segredo", "app");
            s.MakePrivate(id, ["segredo.exe"], true);
            Assert.NotEqual("Segredo", s.Apps(new(0, 1)).FirstOrDefault()?.Name);
            Assert.True(s.IsPrivateImage("SEGREDO.EXE"));
            s.AppId("app:segredo", "segredo.exe", "Segredo", "app");
        });
        using var c = new SqliteConnection($"Data Source={Path.Combine(_dir, "p.db")};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT count(*) FROM app WHERE name LIKE '%egredo%'";
        Assert.Equal(0L, q.ExecuteScalar());
    }
}
