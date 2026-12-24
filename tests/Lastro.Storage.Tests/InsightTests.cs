using Lastro.Contracts;
using Lastro.Core;
using Lastro.Storage;

namespace Lastro.Storage.Tests;

public sealed class InsightTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro-ins-").FullName;
    public void Dispose() { SqliteClear(); Directory.Delete(_dir, true); }
    private static void SqliteClear() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

    [Fact]
    public void Driver_reiniciando_vira_um_aviso_que_nao_se_repete_e_aceita_voto()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var now = 1_800_000_000_000L;
        WinEvent E(long rec, long utc) => new("Display", 4101, rec, utc, "gpu_reset", 1, new Dictionary<string, string> { ["driver"] = "nvlddmkm" });
        s.Transaction(() =>
        {
            var boot = s.EnsureBoot(1, new(0, 0, now - 3 * 86_400_000L));
            // Duas rajadas em dias diferentes: 3 + 1 reinícios
            s.AddEvents("System", 4, [E(1, now - 2 * 86_400_000L), E(2, now - 2 * 86_400_000L + 2000), E(3, now - 2 * 86_400_000L + 4000), E(4, now - 3_600_000)], boot, now - 3 * 86_400_000L);
        });
        var added = 0;
        s.Transaction(() => added = s.RunInsights(now));
        Assert.Equal(1, added);
        s.Transaction(() => added = s.RunInsights(now + 3_600_000));
        Assert.Equal(0, added);
        var i = Assert.Single(s.Insights(new(now - 1, now + 1)));
        Assert.Contains("4 vezes", i.Title);
        Assert.Equal("Saúde do sistema", i.Go);
        Assert.True(s.VoteInsight(new(i.Id, -1)));
        Assert.Equal(-1, Assert.Single(s.Insights(new(now - 1, now + 1))).Vote);
    }

    [Fact]
    public void Sem_nada_de_errado_nenhum_aviso()
    {
        using var s = new Store(Path.Combine(_dir, "t.db"));
        var added = -1;
        s.Transaction(() => added = s.RunInsights(1_800_000_000_000L));
        Assert.Equal(0, added);
    }
}
