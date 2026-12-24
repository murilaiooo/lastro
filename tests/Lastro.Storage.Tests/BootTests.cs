using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage.Tests;

/// <summary>Reconhecer a partida em PC que não numera, ou que repete o número.</summary>
public sealed class BootTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro-teste-").FullName;
    private const long T0 = 1_780_000_020_000;
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }
    private static ClockStamp Up(long ms, long start) => new(ms, ms, start + ms);

    [Fact]
    public void Sem_numero_a_hora_de_ligar_identifica_a_partida()
    {
        using var s = new Store(Path.Combine(_dir, "a.db"));
        var first = s.EnsureBoot(null, Up(60_000, T0));
        Assert.Equal(first, s.EnsureBoot(null, Up(600_000, T0 + 1500))); // o serviço reabriu, com o relógio acertado
        Assert.NotEqual(first, s.EnsureBoot(null, Up(30_000, T0 + 3_600_000)));
    }
    [Fact]
    public void Numero_repetido_com_leitura_do_futuro_e_outra_partida()
    {
        using var s = new Store(Path.Combine(_dir, "b.db"));
        var first = s.EnsureBoot(7, Up(0, T0));
        s.EnsureEpoch(PcTime.Key(first, 0), T0, []);
        s.AddRaw(first, new Sample { Clock = Up(900_000, T0), EpochId = 1 });
        Assert.Equal(first, s.EnsureBoot(7, Up(901_000, T0)));
        Assert.NotEqual(first, s.EnsureBoot(7, Up(20_000, T0 + 7_200_000)));
    }
}
