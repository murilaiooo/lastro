using Lastro.Core;

namespace Lastro.Core.Tests;

public class ProcessSnapshotTests
{
    private readonly record struct Entry(int Pid, long CreateTime, int Session, string Image) : INetProcessIdentity;

    [Fact]
    public void Reutiliza_identidade_preserva_pai_e_separa_novo_dono_do_pid()
    {
        var ledger = new NetLedger();
        var parent = new NetProcess(1, 1_000_000, 1, "parent", 0);
        ledger.Started(parent, 0);
        ledger.Started(new(2, 11_000_001, 1, "child", 1000), 1);
        List<Entry> list = [new(2, 11_000_000, 1, "child")];
        ledger.KnownSnapshot(list, 2000, 21_000_000);
        var old = ledger.Process(2)!;
        Assert.Same(parent, old.Parent);
        Assert.Equal(11_000_000, old.CreateTime);
        ledger.KnownSnapshot(list, 3000, 31_000_000);
        Assert.Same(old, ledger.Process(2));
        list[0] = new(2, 41_000_000, 1, "new");
        ledger.KnownSnapshot(list, 5000, 51_000_000);
        Assert.Equal(4000, ledger.Process(2)!.StartMs);
        ledger.Listened(0, 10000);
        ledger.Bytes(2, 2000, 50, 0, false);
        ledger.Bytes(2, 4500, 70, 0, false);
        var slot = Assert.Single(ledger.Take(20000, _ => true));
        Assert.Equal(50, slot.Uses.Single(x => x.Process == old).RxB);
        Assert.Equal(70, slot.Uses.Single(x => x.Process.Image == "new").RxB);
        list.Clear();
        ledger.KnownSnapshot(list, 70000, 701_000_000);
        Assert.Null(ledger.Process(2));
    }
}
