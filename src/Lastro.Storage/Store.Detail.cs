using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage;

/// <summary>
/// O detalhe de cada volta mora na linha bruta (`raw.detail`, desde a v4). As tabelas de 10 s antigas só guardam o que a 1.2 gravou, até vencer.
/// </summary>
public sealed partial class Store
{
    private readonly List<Tick> _pending = [], _row = [];
    private long _rowT, _oldTicksTo = long.MinValue;
    private bool _oldTicksKnown;

    /// <summary>Junta o detalhe à linha bruta em que ele chegou, antes do commit. É a mesma página: o disco não recebe outra.</summary>
    private void FlushDetail()
    {
        if (_pending.Count == 0) return;
        if (_rowT == 0) foreach (var k in _pending) OldInsert(k); // ainda não há linha bruta: só em teste e na partida
        else
        {
            _row.AddRange(_pending);
            Run("UPDATE raw SET detail=$1 WHERE t=$0", _rowT, TickLog.Encode(_rowT, _row));
        }
        _pending.Clear();
    }

    private void DropDetail() { _pending.Clear(); _row.Clear(); _rowT = 0; ThermalRolledBack(); }

    private void OldInsert(Tick k)
    {
        _oldTicksTo = Math.Max(OldTicksTo, k.T);
        switch (k)
        {
            case AppTicks a:
                foreach (var x in a.Apps) Run("INSERT INTO app_tick(t,app_id,cpu_ms,gpu_ms,io_rd_kib,io_wr_kib) VALUES($0,$1,$2,$3,$4,$5) ON CONFLICT(t,app_id) DO UPDATE SET cpu_ms=$2,gpu_ms=$3,io_rd_kib=$4,io_wr_kib=$5", k.T, x.AppId, x.CpuMs, x.GpuMs, x.ReadKib, x.WriteKib);
                break;
            case MemTicks m: foreach (var x in m.Apps) Run("INSERT OR REPLACE INTO app_mem VALUES($0,$1,$2,$3)", k.T, x.AppId, x.OpenMs, x.RamMib); break;
            case DiskTicks d: foreach (var x in d.Disks) Run("INSERT OR REPLACE INTO disk_tick VALUES($0,$1,$2,$3,$4,$5)", k.T, x.ComponentId, x.ReadB, x.WriteB, x.Idle100ns, x.C); break;
            case NetTick n:
                Run($"INSERT INTO net_tick(t,{NetCols}) VALUES({Marks(9)}) ON CONFLICT(t) DO UPDATE SET {string.Join(",", NetCols.Split(',').Select((c, i) => $"{c}={c}+${i + 1}"))}", [k.T, .. n.V.Cast<object?>()]);
                foreach (var x in n.Apps) Run("INSERT INTO app_tick(t,app_id,rx_b,tx_b) VALUES($0,$1,$2,$3) ON CONFLICT(t,app_id) DO UPDATE SET rx_b=coalesce(rx_b,0)+$2, tx_b=coalesce(tx_b,0)+$3", k.T, x.AppId, x.RxB, x.TxB);
                break;
        }
    }

    private static readonly string[] OldTables = ["app_tick", "disk_tick", "app_mem", "net_tick"];
    private long OldTicksTo
    {
        get
        {
            if (_oldTicksKnown) return _oldTicksTo;
            _oldTicksTo = OldTables.Max(t => Long($"SELECT max(t) FROM {t}") ?? long.MinValue);
            _oldTicksKnown = true;
            return _oldTicksTo;
        }
    }

    /// <summary>Todo detalhe com a &lt; T ≤ b, venha da linha bruta ou das tabelas da 1.2.</summary>
    private void Ticks(SqliteConnection c, SqliteTransaction? tx, long a, long b, TickKinds want, Action<Tick> each, long upTo = 0)
    {
        // O trecho de rede chega depois: fica numa linha mais nova que ele
        var late = want.HasFlag(TickKinds.Net) ? 600_000 : 0;
        using (var q = c.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT t,detail FROM raw WHERE t>$0 AND t<=$1 AND detail IS NOT NULL ORDER BY t";
            q.Parameters.AddWithValue("$0", a); q.Parameters.AddWithValue("$1", Math.Max(b + late, upTo));
            using var r = q.ExecuteReader();
            while (r.Read()) TickLog.Decode(r.GetInt64(0), r.GetFieldValue<byte[]>(1), k => { if (k.T > a && k.T <= b) each(k); }, want);
        }
        if (a >= Interlocked.Read(ref _oldTicksTo)) return;
        void Old(string sql, Action<SqliteDataReader> row)
        {
            using var q = c.CreateCommand();
            q.Transaction = tx; q.CommandText = sql + " WHERE t>$0 AND t<=$1 ORDER BY t";
            q.Parameters.AddWithValue("$0", a); q.Parameters.AddWithValue("$1", b);
            using var r = q.ExecuteReader();
            while (r.Read()) row(r);
        }
        if ((want & (TickKinds.Apps | TickKinds.Net)) != 0)
            Old("SELECT t,app_id,cpu_ms,gpu_ms,io_rd_kib,io_wr_kib,rx_b,tx_b FROM app_tick", r =>
            {
                if (want.HasFlag(TickKinds.Apps) && N(r, 2) is { } cpu) each(new AppTicks(r.GetInt64(0), [new(r.GetInt64(1), cpu, N(r, 3), N(r, 4) ?? 0, N(r, 5) ?? 0)]));
                if (want.HasFlag(TickKinds.Net) && N(r, 6) is { } rx) each(new NetTick(r.GetInt64(0), new long[8], [new(r.GetInt64(1), rx, N(r, 7) ?? 0)]));
            });
        if (want.HasFlag(TickKinds.Net)) Old($"SELECT t,{NetCols} FROM net_tick", r => each(new NetTick(r.GetInt64(0), [.. Enumerable.Range(1, 8).Select(r.GetInt64)], [])));
        if (want.HasFlag(TickKinds.Memory)) Old("SELECT t,app_id,open_ms,ram_mib FROM app_mem", r => each(new MemTicks(r.GetInt64(0), [new(r.GetInt64(1), r.GetInt64(2), r.GetInt64(3))])));
        if (want.HasFlag(TickKinds.Disks)) Old("SELECT t,component_id,rd_b,wr_b,idle_100ns,c FROM disk_tick", r => each(new DiskTicks(r.GetInt64(0), [new(r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), N(r, 5))])));
    }

    private void ReadTicks(long a, long b, TickKinds want, Action<Tick> each) { lock (_readLock) Ticks(_r, null, a, b, want, each); }

    private sealed class AppSum { public long Fg; public long? Run, Cpu, Gpu, Rd, Wr, Rx, Tx, Ram; }
    private sealed class DiskSum { public long T, Rd, Wr, Idle, Cov, SumRd, SumWr, Busy, BusyPm, C10, C10Cov; public long? C10Max; public bool Any; }

    /// <summary>Um minuto por aplicativo, por disco e da rede, refeito das linhas brutas. Uma leitura só para os três.</summary>
    private void Details(long a, long b, bool fresh)
    {
        FlushDetail();
        _ = OldTicksTo;
        var apps = new SortedDictionary<long, AppSum>();
        var disks = new SortedDictionary<long, DiskSum>();
        var net = new long[8]; var hasNet = false;
        AppSum App(long id) { if (!apps.TryGetValue(id, out var x)) apps[id] = x = new(); return x; }
        static void Plus(ref long? x, long? v) { if (v is { } y) x = (x ?? 0) + y; }
        Ticks(_w, _tx, a - 25_000, b, TickKinds.Apps | TickKinds.Memory | TickKinds.Disks | TickKinds.Net, k =>
        {
            if (k is DiskTicks d)
            {
                foreach (var x in d.Disks)
                {
                    if (!disks.TryGetValue(x.ComponentId, out var s)) disks[x.ComponentId] = s = new();
                    else if (k.T > a && k.T - s.T is > 0 and <= 25_000 and var dt && x.ReadB >= s.Rd && x.WriteB >= s.Wr && x.Idle100ns - s.Idle is >= 0 and var di)
                    {
                        s.Any = true; s.Cov += dt; s.SumRd += x.ReadB - s.Rd; s.SumWr += x.WriteB - s.Wr;
                        s.Busy += Math.Max(0, dt - di / 10_000); s.BusyPm = Math.Max(s.BusyPm, Math.Max(0, 1000 - di / 10 / dt));
                        if (x.C is { } c) { s.C10 += c * 10 * dt; s.C10Cov += dt; s.C10Max = Math.Max(s.C10Max ?? long.MinValue, c * 10); }
                    }
                    (s.T, s.Rd, s.Wr, s.Idle) = (k.T, x.ReadB, x.WriteB, x.Idle100ns);
                }
                return;
            }
            if (k.T <= a) return;
            switch (k)
            {
                case AppTicks l: foreach (var x in l.Apps) { var s = App(x.AppId); Plus(ref s.Cpu, x.CpuMs); Plus(ref s.Gpu, x.GpuMs); Plus(ref s.Rd, x.ReadKib); Plus(ref s.Wr, x.WriteKib); } break;
                case MemTicks m: foreach (var x in m.Apps) { var s = App(x.AppId); Plus(ref s.Run, x.OpenMs); s.Ram = Math.Max(s.Ram ?? 0, x.RamMib); } break;
                case NetTick n:
                    for (var i = 0; i < 8; i++) net[i] += n.V[i];
                    hasNet |= n.V[0] + n.V[1] > 0;
                    foreach (var x in n.Apps) { var s = App(x.AppId); Plus(ref s.Rx, x.RxB); Plus(ref s.Tx, x.TxB); }
                    break;
            }
        }, fresh ? 0 : _rowT); // refazendo por causa de um trecho atrasado: ele está na linha de agora
        using (var r = Cmd("""
            SELECT fg_app_id,sum(dt) FROM (SELECT fg_app_id,state,t,t-lag(t) OVER (ORDER BY t) dt FROM raw WHERE t>$0-5000 AND t<=$1)
            WHERE t>$0 AND dt<=5000 AND fg_app_id IS NOT NULL AND state IN (1,2) GROUP BY fg_app_id
            """, [a, b]).ExecuteReader())
            while (r.Read()) App(r.GetInt64(0)).Fg = r.GetInt64(1);

        if (!fresh || Long("SELECT 1 FROM app_min WHERE t0=$0 LIMIT 1", a) is not null) Run("DELETE FROM app_min WHERE t0=$0", a);
        foreach (var (id, s) in apps)
            Run("INSERT INTO app_min(t0,app_id,fg_ms,cpu_ms,gpu_ms,io_rd_kib,io_wr_kib,run_ms,ram_mib_max,rx_b,tx_b) VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10)", a, id, s.Fg, s.Cpu, s.Gpu, s.Rd, s.Wr, s.Run, s.Ram, s.Rx, s.Tx);
        Run("DELETE FROM disk_min WHERE t0=$0", a);
        foreach (var (id, s) in disks.Where(d => d.Value.Any))
            Run("INSERT INTO disk_min(t0,component_id,cov_ms,rd_kib,wr_kib,busy_ms,busy_pm_max,c10_ms,c10_cov_ms,c10_max) VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9)",
                a, id, s.Cov, s.SumRd / 1024, s.SumWr / 1024, s.Busy, s.BusyPm, s.C10Cov > 0 ? s.C10 : null, s.C10Cov, s.C10Max);
        if (hasNet) Run($"INSERT OR REPLACE INTO net_min(t0,{NetCols}) VALUES({Marks(9)})", [a, .. net.Cast<object?>()]);
        else if (!fresh) Run("DELETE FROM net_min WHERE t0=$0", a);
    }

    /// <summary>O consumo próprio dos últimos minutos antes de uma queda estava só no detalhe.</summary>
    private void RecoverSelf(long bootId)
    {
        var end = Long("SELECT max(t) FROM raw WHERE t BETWEEN $0 AND $1", PcTime.Key(bootId, 0), PcTime.Key(bootId, PcTime.MsMask));
        if (end is { } e) Ticks(_w, _tx, Math.Max(PcTime.Key(bootId, 0), e - 1_200_000), e, TickKinds.Self, k => _self.Add((SelfTick)k));
        FlushSelf();
    }

    /// <summary>Tira um aplicativo do detalhe já gravado.</summary>
    private void EraseFromDetail(long appId)
    {
        var rows = new List<(long T, byte[] New)>();
        using (var r = Cmd("SELECT t,detail FROM raw WHERE detail IS NOT NULL", []).ExecuteReader())
            while (r.Read())
            {
                var l = new List<Tick>(); var hit = false;
                TickLog.Decode(r.GetInt64(0), r.GetFieldValue<byte[]>(1), k => l.Add(k switch
                {
                    AppTicks a when a.Apps.Any(x => x.AppId == appId) && (hit = true) => a with { Apps = [.. a.Apps.Where(x => x.AppId != appId)] },
                    MemTicks m when m.Apps.Any(x => x.AppId == appId) && (hit = true) => m with { Apps = [.. m.Apps.Where(x => x.AppId != appId)] },
                    NetTick n when n.Apps.Any(x => x.AppId == appId) && (hit = true) => n with { Apps = [.. n.Apps.Where(x => x.AppId != appId)] },
                    _ => k,
                }));
                if (hit) rows.Add((r.GetInt64(0), TickLog.Encode(r.GetInt64(0), l)));
            }
        foreach (var (t, d) in rows) Run("UPDATE raw SET detail=$1 WHERE t=$0", t, d);
    }
}
