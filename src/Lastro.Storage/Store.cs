using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage;

/// <summary>Único escritor do banco. Uma conexão escreve, outra só lê. Regras em DATABASE_DESIGN.md.</summary>
public sealed partial class Store : IDisposable
{
    private readonly SqliteConnection _w = null!, _r = null!;
    private readonly Lock _readLock = new();
    private readonly Dictionary<string, SqliteCommand> _cmds = [];
    private SqliteTransaction? _tx;
    private readonly byte[] _hashKey;
    private static readonly string[] HostCols = [.. HostColumns.All.Select(c => c.ToString())];

    public string Path { get; }
    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    public Store(string path)
    {
        Path = path;
        System.IO.Directory.CreateDirectory(Directory);
        _hashKey = LoadKey(System.IO.Path.Combine(Directory, "chave.bin"));
        _w = Connect(SqliteOpenMode.ReadWriteCreate);
        try
        {
            var v = Version.Parse(_w.ServerVersion);
            if (v < new Version(3, 51, 3)) throw new InvalidOperationException($"SQLite {v} é antigo demais.");
            var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
            if (version > 6) throw new InvalidOperationException($"O banco é da versão {version}. Atualize o Lastro.");
            if (version == 0)
            {
                Run("PRAGMA page_size=4096");
                Run("PRAGMA journal_mode=WAL");
                Apply("schema_v1.sql");
            }
            Run("PRAGMA journal_mode=WAL");
            Run("PRAGMA synchronous=FULL");
            if (version < 2)
            {
                if (version == 1) CopyBefore("lastro-antes-da-v2.db");
                Apply("schema_v2.sql");
            }
            if (version < 3)
            {
                if (version == 2) CopyBefore("lastro-antes-da-v3.db");
                Apply("schema_v3.sql");
            }
            if (version < 4)
            {
                if (version == 3) CopyBefore("lastro-antes-da-v4.db");
                Apply("schema_v4.sql");
            }
            if (version < 5)
            {
                if (version == 4) CopyBefore("lastro-antes-da-v5.db");
                Apply("schema_v5.sql");
            }
            if (version < 6)
            {
                if (version == 5) CopyBefore("lastro-antes-da-v6.db");
                Apply("schema_v6.sql");
            }
            // Mesma página regravada muitas vezes vira uma só gravação no arquivo principal
            Run("PRAGMA wal_autocheckpoint=2000");
            Run("PRAGMA secure_delete=ON");
            // Sem isto, o resumo do dia ordena num arquivo temporário: 1,3 MB de disco a cada 10 min no fim do dia
            Run("PRAGMA temp_store=MEMORY");
            _r = Connect(SqliteOpenMode.ReadOnly);
            using (var c = _r.CreateCommand()) { c.CommandText = "PRAGMA cache_size=-16000; PRAGMA temp_store=MEMORY"; c.ExecuteNonQuery(); }
        }
        catch { Dispose(); throw; } // senão o arquivo fica preso e não dá para trocá-lo
    }

    private void Apply(string schema)
    {
        using var s = typeof(Store).Assembly.GetManifestResourceStream(schema)!;
        using var tx = _w.BeginTransaction();
        using (var c = _w.CreateCommand()) { c.Transaction = tx; c.CommandText = new StreamReader(s).ReadToEnd(); c.ExecuteNonQuery(); }
        tx.Commit();
    }

    /// <summary>A migração só começa com o banco antigo guardado ao lado.</summary>
    private void CopyBefore(string name)
    {
        var file = System.IO.Path.Combine(Directory, name);
        var unique = Guid.NewGuid().ToString("N");
        var temporary = file + ".parcial-" + unique;
        try
        {
            using (var command = _w.CreateCommand())
            {
                command.CommandTimeout = 0;
                command.CommandText = "VACUUM INTO $f";
                command.Parameters.AddWithValue("$f", temporary);
                command.ExecuteNonQuery();
            }
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            {
                copy.Open();
                using var check = copy.CreateCommand();
                check.CommandTimeout = 0;
                check.CommandText = "PRAGMA integrity_check";
                if (check.ExecuteScalar() is not "ok") throw new InvalidDataException("A cópia anterior à migração não passou na verificação.");
            }
            using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.Write, FileShare.None)) stream.Flush(flushToDisk: true);
            var destination = File.Exists(file) ? System.IO.Path.ChangeExtension(file, null) + "-" + unique + ".db" : file;
            File.Move(temporary, destination);
        }
        finally { File.Delete(temporary); }
    }

    private SqliteConnection Connect(SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path, Mode = mode, Pooling = false, ForeignKeys = true, DefaultTimeout = 2 }.ToString());
        c.Open();
        return c;
    }

    // A chave fica fora do banco: quem levar só o banco não consegue testar nomes contra os hashes
    private static byte[] LoadKey(string file)
    {
        if (File.Exists(file) && File.ReadAllBytes(file) is { Length: 32 } k) return k;
        k = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(file, k);
        return k;
    }

    public byte[] Hash(string s) => HMACSHA256.HashData(_hashKey, Encoding.UTF8.GetBytes(s))[..16];

    // Comandos ------------------------------------------------------------------
    private SqliteCommand Cmd(string sql, object?[] args)
    {
        if (!_cmds.TryGetValue(sql, out var c))
        {
            _cmds[sql] = c = _w.CreateCommand();
            c.CommandText = sql;
            for (var i = 0; i < args.Length; i++) c.Parameters.Add(new SqliteParameter { ParameterName = $"${i}" });
        }
        c.Transaction = _tx;
        for (var i = 0; i < args.Length; i++) c.Parameters[i].Value = args[i] ?? DBNull.Value;
        return c;
    }
    private int Run(string sql, params object?[] args) => Cmd(sql, args).ExecuteNonQuery();
    private object? Scalar(string sql, params object?[] args) => Cmd(sql, args).ExecuteScalar() is var o && o is DBNull ? null : o;
    private long? Long(string sql, params object?[] args) => Scalar(sql, args) is { } o ? Convert.ToInt64(o, CultureInfo.InvariantCulture) : null;

    /// <summary>Tudo de uma volta do laço em um commit só.</summary>
    /// <returns>Duração do commit, em µs.</returns>
    public long Transaction(Action body)
    {
        using var tx = _w.BeginTransaction();
        _tx = tx;
        var quotaBefore = (_thermalAged, _draining, _admitRaw, _admitSummary, QuotaBlocked, VolumeLow);
        try
        {
            body();
            FlushDetail();
            var t = System.Diagnostics.Stopwatch.GetTimestamp();
            tx.Commit();
            ThermalCommitted();
            var us = (long)System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds;
            _wroteMinutes.Clear();
            _wroteSelf.Clear();
            return us;
        }
        catch
        {
            // Nada desta volta ficou no banco: o que já estava pronto antes dela volta para a fila
            (_thermalAged, _draining, _admitRaw, _admitSummary, QuotaBlocked, VolumeLow) = quotaBefore;
            DropDetail();
            _minutes.InsertRange(0, _wroteMinutes); _self.InsertRange(0, _wroteSelf);
            _wroteMinutes.Clear();
            _wroteSelf.Clear();
            throw;
        }
        finally { _tx = null; }
    }

    private static string Marks(int n) => string.Join(",", Enumerable.Range(0, n).Select(i => "$" + i));

    // Partidas e relógio ----------------------------------------------------------
    public bool IsEmpty => Long("SELECT count(*) FROM boot") == 0;

    /// <param name="bootNumber">Número que o Windows dá à partida. Nulo, ou parado no mesmo valor, em PC que não conta: aí vale a hora em que o PC ligou.</param>
    public long EnsureBoot(long? bootNumber, ClockStamp now)
    {
        // A mesma partida nunca tem leitura de um instante que ainda não chegou
        bool Past(long b) => (Long("SELECT max(t) FROM raw WHERE t BETWEEN $0 AND $1", PcTime.Key(b, 0), PcTime.Key(b, PcTime.MsMask)) ?? 0) <= PcTime.Key(b, now.InterruptMs);
        var guid = SHA256.HashData(Encoding.UTF8.GetBytes($"partida {bootNumber}"))[..16]; long id;
        if (bootNumber is not null && Long("SELECT boot_id FROM boot WHERE guid=$0", guid) is { } same)
        {
            if (Past(same)) return same;
            bootNumber = null;
        }
        if (bootNumber is null)
        {
            var start = now.UtcMs - now.InterruptMs;
            if (Long("SELECT max(boot_id) FROM boot WHERE imported=0") is { } last && Long("SELECT start_utc_ms FROM boot WHERE boot_id=$0", last) is { } began && Math.Abs(began - start) < 120_000 && Past(last)) return last;
            guid = SHA256.HashData(Encoding.UTF8.GetBytes($"partida ligada em {start}"))[..16];
        }
        id = (Long("SELECT max(boot_id) FROM boot") ?? 0) + 1;
        Run("INSERT INTO boot(boot_id,guid,start_utc_ms) VALUES($0,$1,$2)", id, guid, now.UtcMs - now.InterruptMs);
        Run("INSERT INTO clock_map VALUES($0,0,$1,'boot')", id, now.UtcMs - now.InterruptMs);
        return id;
    }

    /// <summary>Anota o ajuste. Salto grande logo depois da partida corrige também o que veio antes: o relógio da placa estava errado.</summary>
    public void ClockShift(long bootId, ClockStamp now, long oldOffset)
    {
        var offset = now.UtcMs - now.InterruptMs;
        var delta = offset - oldOffset;
        FlushMinutes(); // a correção vale para o que já fechou
        if (Math.Abs(delta) > 2000 && now.InterruptMs < 30 * 60_000)
        {
            var (a, b) = (PcTime.Key(bootId, 0), PcTime.Key(bootId, PcTime.MsMask));
            var touched = Minutes(a, b);
            Run("UPDATE clock_map SET offset_ms=$1, reason='backcast' WHERE boot_id=$0", bootId, offset);
            Run("UPDATE boot SET start_utc_ms=start_utc_ms+$1 WHERE boot_id=$0", bootId, delta);
            Run("UPDATE host_min SET utc_ms=utc_ms+$2 WHERE t0 BETWEEN $0 AND $1", a, b, delta);
            Run("UPDATE event SET utc_ms=utc_ms+$2 WHERE t BETWEEN $0 AND $1", a, b, delta);
            RollUp([.. touched, .. touched.Select(x => x + delta)]);
            return;
        }
        Run("INSERT OR REPLACE INTO clock_map VALUES($0,$1,$2,$3)", bootId, now.InterruptMs, offset, Math.Abs(delta) > 2000 ? "manual" : "sync");
    }

    private List<long> Minutes(long a, long b)
    {
        var l = new List<long>();
        using var r = Cmd("SELECT utc_ms FROM host_min WHERE t0 BETWEEN $0 AND $1", [a, b]).ExecuteReader();
        while (r.Read()) l.Add(r.GetInt64(0));
        return l;
    }

    // Épocas ------------------------------------------------------------------------
    public int EnsureEpoch(long t, long utcMs, SortedDictionary<string, string> facts)
    {
        FlushMinutes();
        var old = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var last = Long("SELECT max(epoch_id) FROM epoch");
        if (last is not null)
        {
            using var r = Cmd("SELECT component,key,value FROM epoch_fact WHERE epoch_id=$0", [last]).ExecuteReader();
            while (r.Read()) old[$"{r.GetString(0)}/{r.GetString(1)}"] = r.GetString(2);
        }
        // Fonte calada agora não é peça removida
        var now = new SortedDictionary<string, string>(old, StringComparer.Ordinal);
        foreach (var (k, v) in facts) now[k] = v;
        var diff = now.Where(f => old.GetValueOrDefault(f.Key) != f.Value).Select(f => f.Key).ToArray();
        if (last is not null && diff.Length == 0) return (int)last;

        var id = (last ?? 0) + 1;
        var print = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', now.Select(f => $"{f.Key}={f.Value}"))))[..16];
        Run("INSERT INTO epoch VALUES($0,$1,$2,$3)", id, t, print, last is null ? "primeira coleta" : string.Join(", ", diff));
        foreach (var (k, v) in now) Run("INSERT INTO epoch_fact VALUES($0,$1,$2,$3)", id, k.Split('/')[0], k.Split('/')[1], v);
        var seen = Long("SELECT max(utc_ms) FROM host_min") ?? utcMs;
        if (last is not null)
            foreach (var k in diff.Where(old.ContainsKey))
                Run("INSERT INTO change(utc_lo,utc_hi,component,old,new,imported) VALUES($0,$1,$2,$3,$4,0)", Math.Min(seen, utcMs), utcMs, k, old[k], now[k]);
        return (int)id;
    }

    public long Component(string kind, string identity, string name, long utcMs)
    {
        var h = Hash($"{kind}:{identity}");
        Run("INSERT INTO component(kind,key_hash,name,first_utc_ms,last_utc_ms) VALUES($0,$1,$2,$3,$3) ON CONFLICT(key_hash) DO UPDATE SET last_utc_ms=$3, name=$2", kind, h, name, utcMs);
        return Long("SELECT component_id FROM component WHERE key_hash=$0", h)!.Value;
    }

    // Linha bruta ---------------------------------------------------------------------
    private const string RawCols = "t,epoch_id,flags,state,fg_app_id,unbiased_ms,cpu_pwh,cpu_src_100ns,gpu_mj,gpu_mw,gpu_c,gpu_util,gpu_fan,gpu_pstate,gpu_clk_mhz,gpu_thr,vram_mib," +
        "sys_idle_100ns,sys_total_100ns,ram_mib,commit_mib,nvme0_c,nvme1_c,disk_rd_b,disk_wr_b,disk_busy_pm,disk_busy_id,rx_b,tx_b,link_mbps";
    private static readonly string InsertRaw = $"INSERT INTO raw({RawCols}) VALUES({Marks(30)})";

    public void AddRaw(long bootId, Sample s)
    {
        FlushDetail(); // o que ainda faltava é da linha anterior
        _row.Clear();
        _rowT = PcTime.Key(bootId, s.Clock.InterruptMs);
        Run(InsertRaw, PcTime.Key(bootId, s.Clock.InterruptMs), s.EpochId, (int)s.Flags, (int)s.State, s.FgAppId, s.Clock.UnbiasedMs,
        s.CpuPwh, s.CpuSrc100ns, s.GpuMj, s.GpuMw, s.GpuC, s.GpuUtil, s.GpuFan, s.GpuPstate, s.GpuClkMhz, s.GpuThr, s.VramMib, s.SysIdle100ns, s.SysTotal100ns, s.RamMib, s.CommitMib,
        s.Nvme0C, s.Nvme1C, s.DiskRdB, s.DiskWrB, s.DiskBusyPm, s.DiskBusyId, s.RxB, s.TxB, s.LinkMbps);
    }

    private static Sample ReadRaw(SqliteDataReader r, Func<long, long> offset)
    {
        long? L(int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
        var ms = PcTime.Split(r.GetInt64(0)).InterruptMs;
        return new()
        {
            Clock = new(ms, r.GetInt64(5), ms + offset(ms)), EpochId = r.GetInt32(1), Flags = (SampleFlags)r.GetInt32(2), State = (UseState)r.GetInt32(3), FgAppId = L(4),
            CpuPwh = L(6), CpuSrc100ns = L(7), GpuMj = L(8), GpuMw = L(9), GpuC = L(10), GpuUtil = L(11), GpuFan = L(12), GpuPstate = L(13), GpuClkMhz = L(14), GpuThr = L(15), VramMib = L(16),
            SysIdle100ns = L(17), SysTotal100ns = L(18), RamMib = L(19), CommitMib = L(20), Nvme0C = L(21), Nvme1C = L(22), DiskRdB = L(23), DiskWrB = L(24), DiskBusyPm = L(25), DiskBusyId = L(26),
            RxB = L(27), TxB = L(28), LinkMbps = L(29),
        };
    }

    public void AddAppTick(long t, long appId, long cpuMs, long? gpuMs, long readKib, long writeKib)
    {
        if (_pending.Count > 0 && _pending[^1] is AppTicks { T: var x, Apps: List<AppUse> l } && x == t) l.Add(new(appId, cpuMs, gpuMs, readKib, writeKib));
        else _pending.Add(new AppTicks(t, new List<AppUse> { new(appId, cpuMs, gpuMs, readKib, writeKib) }));
    }
    /// <param name="openMs">Tempo aberto desde a amostra anterior.</param>
    public void AddAppMem(long t, long appId, long openMs, long ramMib)
    {
        if (_pending.Count > 0 && _pending[^1] is MemTicks { T: var x, Apps: List<AppOpen> l } && x == t) l.Add(new(appId, openMs, ramMib));
        else _pending.Add(new MemTicks(t, new List<AppOpen> { new(appId, openMs, ramMib) }));
    }
    private const string NetCols = "cov_ms,lost_ms,rx_b,tx_b,un_rx_b,un_tx_b,vpn_rx_b,vpn_tx_b";
    private static readonly string NetSums = string.Join(",", NetCols.Split(',').Select(c => $"sum({c})"));

    /// <summary>Um trecho de 10 s da rede por aplicativo. Chega com atraso: se o minuto dele já fechou, o minuto é refeito.</summary>
    /// <param name="t">Fim do trecho.</param>
    public void AddNet(long t, NetSlot s, long vpnRx, long vpnTx, IReadOnlyDictionary<long, (long Rx, long Tx)> apps)
    {
        _pending.Add(new NetTick(t, [s.CovMs, s.LostMs, s.RxB, s.TxB, s.UnRxB, s.UnTxB, vpnRx, vpnTx], [.. apps.Where(a => a.Value.Rx + a.Value.Tx > 0).Select(a => new AppBytes(a.Key, a.Value.Rx, a.Value.Tx))]));
        using var r = Cmd("SELECT t0,len_ms,utc_ms FROM host_min WHERE t0<$0 ORDER BY t0 DESC LIMIT 1", [t]).ExecuteReader();
        if (!r.Read() || r.GetInt64(0) + r.GetInt64(1) < t) return;
        var (a, len, utc) = (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2));
        r.Close();
        Details(a, a + len, false); Touch(utc);
    }

    public void AddVolume(long component, long localDate, long free, long total) =>
        Run("INSERT INTO volume_sample VALUES($0,$1,$2,$3) ON CONFLICT(component_id,local_date) DO UPDATE SET free_b=$2,total_b=$3 WHERE free_b<>$2 OR total_b<>$3", component, localDate, free, total);
    public void AddDiskTick(long t, long component, long read, long write, long idle, long? c)
    {
        if (_pending.Count > 0 && _pending[^1] is DiskTicks { T: var x, Disks: List<DiskUse> l } && x == t) l.Add(new(component, read, write, idle, c));
        else _pending.Add(new DiskTicks(t, new List<DiskUse> { new(component, read, write, idle, c) }));
    }
    /// <summary>O minuto vai no detalhe da linha bruta. A tabela recebe os prontos de 10 em 10 min.</summary>
    public void AddSelf(long t0, long cpuUs, long privKib, long writtenKib, long late, long commitUs)
    {
        var s = new SelfTick(t0, cpuUs, privKib, writtenKib, late, commitUs);
        _pending.Add(s); _self.Add(s);
    }
    private readonly List<SelfTick> _self = [];
    private void FlushSelf()
    {
        foreach (var s in _self) Run("INSERT OR IGNORE INTO self_min VALUES($0,$1,$2,$3,$4,$5)", s.T, s.CpuUs, s.PrivKib, s.WrittenKib, s.LateMs, s.CommitUs);
        _wroteSelf.AddRange(_self);
        _self.Clear();
    }
    public void AddGap(string source, long t0, long t1, string reason) => Run("INSERT OR REPLACE INTO gap VALUES($0,$1,$2,$3)", source, t0, t1, reason);
    public void AddHealth(long component, long utcMs, int wear, long written, long read, long hours, long unsafeStops, long mediaErrors) =>
        Run("INSERT OR REPLACE INTO health_sample VALUES($0,$1,NULL,$2,$3,$4,$5,$6,$7)", component, utcMs, wear, written, read, hours, unsafeStops, mediaErrors);

    // Minutos ----------------------------------------------------------------------------
    /// <summary>Continua de onde o último minuto gravado parou, lendo as linhas brutas. Serve para retomar, refazer uma partida morta e mostrar o minuto aberto.</summary>
    /// <param name="live">Falso usa a conexão de leitura.</param>
    private (MinuteEngine Engine, List<EngineOutput> Out, long From) Replay(SqliteConnection c, SqliteTransaction? tx, long bootId, double gpuMaxW)
    {
        var (a, b) = (PcTime.Key(bootId, 0), PcTime.Key(bootId, PcTime.MsMask));
        long? One(string sql, long x, long y)
        {
            using var q = c.CreateCommand();
            q.Transaction = tx; q.CommandText = sql; q.Parameters.AddWithValue("$0", x); q.Parameters.AddWithValue("$1", y);
            return q.ExecuteScalar() is long v ? v : null;
        }
        var end = One("SELECT t0+len_ms FROM host_min WHERE t0 BETWEEN $0 AND $1 ORDER BY t0 DESC LIMIT 1", a, b);
        var start = end is { } e ? One("SELECT max(t) FROM raw WHERE t BETWEEN $0 AND $1", a, e) ?? e : a;
        var from = end is { } e2 ? PcTime.Split(e2).InterruptMs : 0;
        var engine = new MinuteEngine(gpuMaxW, from, IdleAfterMs);
        var outs = new List<EngineOutput>();
        var offset = Offsets(c, tx, bootId);
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT {RawCols} FROM raw WHERE t BETWEEN $0 AND $1 ORDER BY t";
        cmd.Parameters.AddWithValue("$0", start); cmd.Parameters.AddWithValue("$1", b);
        using var r = cmd.ExecuteReader();
        while (r.Read()) outs.Add(engine.Add(ReadRaw(r, offset)));
        return (engine, outs, from);
    }

    private static Func<long, long> Offsets(SqliteConnection c, SqliteTransaction? tx, long bootId)
    {
        var map = new List<(long From, long Offset)>();
        using var q = c.CreateCommand();
        q.Transaction = tx; q.CommandText = "SELECT from_ms,offset_ms FROM clock_map WHERE boot_id=$0 ORDER BY from_ms"; q.Parameters.AddWithValue("$0", bootId);
        using var r = q.ExecuteReader();
        while (r.Read()) map.Add((r.GetInt64(0), r.GetInt64(1)));
        return ms => { for (var i = map.Count - 1; i > 0; i--) if (map[i].From <= ms) return map[i].Offset; return map.Count > 0 ? map[0].Offset : 0; };
    }

    /// <summary>Tempo sem entrada até ninguém estar usando. Vem das configurações.</summary>
    public int IdleAfterMs { get; set; } = MinuteEngine.IdleAfterMs;

    /// <returns>O motor já alimentado, pronto para as amostras ao vivo.</returns>
    public MinuteEngine Resume(long bootId, double gpuMaxW)
    {
        var (engine, outs, _) = Replay(_w, _tx, bootId, gpuMaxW);
        foreach (var o in outs) Add(bootId, o);
        FlushMinutes();
        // Uma queda pode ter deixado a última hora e o último dia sem refazer
        if (Long("SELECT max(utc_ms) FROM host_min") is { } m) Touch(m);
        RecoverSelf(bootId);
        ThermalRecover(bootId);
        FlushRollUp();
        return engine;
    }

    /// <summary>Fecha os minutos das partidas que morreram antes de fechá-los.</summary>
    public void RepairDeadBoots(long currentBootId, double gpuMaxW)
    {
        var dead = new List<long>();
        using (var r = Cmd("SELECT boot_id FROM boot WHERE imported=0 AND last_ms IS NULL AND boot_id<$0", [currentBootId]).ExecuteReader())
            while (r.Read()) dead.Add(r.GetInt64(0));
        foreach (var id in dead)
        {
            var (engine, outs, _) = Replay(_w, _tx, id, gpuMaxW);
            foreach (var o in outs) Add(id, o);
            Add(id, engine.Flush());
            FlushMinutes();
            RecoverSelf(id);
            ThermalRecover(id);
            var last = Long("SELECT max(t) FROM raw WHERE t BETWEEN $0 AND $1", PcTime.Key(id, 0), PcTime.Key(id, PcTime.MsMask));
            Run("UPDATE boot SET last_ms=$1 WHERE boot_id=$0", id, last is { } l ? PcTime.Split(l).InterruptMs : 0L);
        }
    }

    private static readonly string InsertMin = $"INSERT OR REPLACE INTO host_min(t0,len_ms,utc_ms,epoch_id,flags,{string.Join(",", HostCols)}) VALUES({Marks(5 + HostCols.Length)})";

    public void Add(long bootId, EngineOutput o)
    {
        foreach (var b in o.Bulk)
            Run("INSERT OR IGNORE INTO bulk_delta VALUES($0,$1,$2,$3,$4)", b.Source, PcTime.Key(bootId, b.FromMs), PcTime.Key(bootId, b.ToMs), b.Amount, b.LowerBound ? 1 : 0);
        foreach (var s in o.Segments)
            Run("INSERT OR IGNORE INTO counter_segment VALUES($0,$1,$2)", s.Source, PcTime.Key(bootId, s.FromMs), s.Reason);
        foreach (var m in o.Minutes) _minutes.Add((bootId, m));
        if (_minutes.Count > HoldMinutes) FlushMinutes();
    }

    private readonly List<(long Boot, MinuteRow Row)> _minutes = [];
    private readonly List<(long Boot, MinuteRow Row)> _wroteMinutes = [];
    private readonly List<SelfTick> _wroteSelf = [];
    /// <summary>
    /// Quantos minutos fechados esperam para ir juntos ao banco. Eles saem das linhas brutas, que já estão gravadas: uma queda não perde nada, a partida seguinte os refaz.
    /// Um por vez regravava 12 páginas por minuto. Quem tem tela aberta pede <see cref="FlushMinutes"/> antes de ler.
    /// </summary>
    public int HoldMinutes { get; set; }
    public bool MinutesWaiting => _minutes.Count > 0;

    public void FlushMinutes()
    {
        if (_minutes.Count == 0) return;
        foreach (var (boot, m) in _minutes)
        {
            var t0 = PcTime.Key(boot, m.StartMs);
            Run(InsertMin, [t0, m.LenMs, m.UtcMs, m.EpochId, m.Flags, .. HostColumns.All.Select(c => (object?)m[c])]);
            Details(t0, t0 + m.LenMs, true);
            Touch(m.UtcMs);
        }
        _wroteMinutes.AddRange(_minutes);
        _minutes.Clear();
    }

    private static string Sums(string[] cols) => string.Join(",", cols.Select(c => $"{HostColumns.Aggregate(c)}({c})"));
    private static readonly string HourSql = RollSql("host_hour", "utc_hour", "$0");
    private static readonly string DaySql = RollSql("host_day", "local_date,tz", "$0,$3");
    private static string RollSql(string table, string keys, string values) =>
        $"INSERT OR REPLACE INTO {table}({keys},epochs,flags,{string.Join(",", HostCols)},minutes) SELECT {values},count(DISTINCT epoch_id),max(flags&1)|max(flags&2)|max(flags&4),{Sums(HostCols)},count(*) FROM host_min WHERE utc_ms>=$1 AND utc_ms<$2 HAVING count(*)>0";

    private readonly HashSet<long> _touched = [];
    private void Touch(long utcMs) { if (!_touched.Any(x => x / 3_600_000 == utcMs / 3_600_000 && LocalDate(x) == LocalDate(utcMs))) _touched.Add(utcMs); }

    /// <summary>Refazer a hora e o dia a cada minuto gravava as mesmas páginas 60 vezes. Quem lê usa os minutos no trecho recente.</summary>
    public void FlushRollUp() { FlushMinutes(); FlushSelf(); if (_touched.Count > 0) { RollUp([.. _touched]); _touched.Clear(); } }

    /// <summary>Refaz as horas e os dias tocados, sempre a partir dos minutos.</summary>
    private void RollUp(IReadOnlyCollection<long> utcMs)
    {
        const long H = 3_600_000;
        foreach (var h in utcMs.Select(u => u / H).Distinct())
        {
            Run("DELETE FROM host_hour WHERE utc_hour=$0", h);
            Run(HourSql, h, h * H, (h + 1) * H);
            foreach (var t in new[] { "app", "disk" }) Detail(t, "hour", "utc_hour", h, h * H, (h + 1) * H);
            NetRoll("hour", "utc_hour", h, h * H, (h + 1) * H);
        }
        foreach (var d in utcMs.Select(LocalDate).Distinct())
        {
            var (a, b) = DayRange(d);
            Run("DELETE FROM host_day WHERE local_date=$0", d);
            Run(DaySql, d, a, b, TimeZoneInfo.Local.Id);
            foreach (var t in new[] { "app", "disk" }) Detail(t, "day", "local_date", d, a, b);
            NetRoll("day", "local_date", d, a, b);
        }
    }

    private void NetRoll(string size, string key, long value, long from, long to)
    {
        Run($"DELETE FROM net_{size} WHERE {key}=$0", value);
        Run($"INSERT INTO net_{size}({key},{NetCols}) SELECT $0,{string.Join(",", NetCols.Split(',').Select(c => $"sum(n.{c})"))} FROM host_min m JOIN net_min n ON n.t0=m.t0 WHERE m.utc_ms>=$1 AND m.utc_ms<$2 HAVING count(*)>0", value, from, to);
    }

    private void Detail(string what, string size, string key, long value, long from, long to)
    {
        var (id, cols) = what == "app"
            ? ("app_id", new[] { "fg_ms", "run_ms", "cpu_ms", "gpu_ms", "io_rd_kib", "io_wr_kib", "rx_b", "tx_b", "rx_lan_b", "tx_lan_b", "ram_mib_max" })
            : ("component_id", ["cov_ms", "rd_kib", "wr_kib", "busy_ms", "busy_pm_max", "c10_ms", "c10_cov_ms", "c10_max"]);
        Run($"DELETE FROM {what}_{size} WHERE {key}=$0", value);
        Run($"""
            INSERT INTO {what}_{size}({key},{id},{string.Join(",", cols)}) SELECT $0,d.{id},{string.Join(",", cols.Select(c => $"{HostColumns.Aggregate(c)}(d.{c})"))}
            FROM host_min m JOIN {what}_min d ON d.t0=m.t0 WHERE m.utc_ms>=$1 AND m.utc_ms<$2 GROUP BY d.{id}
            """, value, from, to);
    }

    public static long LocalDate(long utcMs)
    {
        var d = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(utcMs), TimeZoneInfo.Local);
        return d.Year * 10000 + d.Month * 100 + d.Day;
    }

    private static (long From, long To) DayRange(long date)
    {
        var d = new DateTime((int)(date / 10000), (int)(date / 100 % 100), (int)(date % 100));
        static long U(DateTime x) => new DateTimeOffset(x, TimeZoneInfo.Local.GetUtcOffset(x)).ToUnixTimeMilliseconds();
        return (U(d), U(d.AddDays(1)));
    }

    // Aplicativos ----------------------------------------------------------------------------
    public const string PrivateName = "Aplicativo privado";

    public long AppId(string key, string image, string name, string kind)
    {
        var h = Hash("app:" + key);
        if (Long("SELECT coalesce(merged_into,app_id) FROM app WHERE key_hash=$0", h) is { } id) return id;
        // Nome de imagem marcado como privado vale antes de o agente rotular. Esconder demais é aceitável
        if (IsPrivateImage(image)) (name, kind) = (PrivateName, "private");
        Run("INSERT INTO app(key_hash,name,kind) VALUES($0,$1,$2)", h, name, kind);
        id = Long("SELECT last_insert_rowid()")!.Value;
        return id;
    }

    public bool IsPrivateImage(string image) => Setting("private-image:" + Convert.ToHexString(Hash("image:" + image.ToLowerInvariant()))) is not null;

    /// <param name="images">Nomes de imagem já vistos deste aplicativo.</param>
    public void MakePrivate(long appId, IEnumerable<string> images, bool erase)
    {
        Run("UPDATE app SET name=$1, kind='private' WHERE app_id=$0", appId, PrivateName);
        foreach (var i in images) SetSetting("private-image:" + Convert.ToHexString(Hash("image:" + i.ToLowerInvariant())), "1");
        if (!erase) return;
        FlushMinutes(); FlushDetail();
        _row.Clear(); _rowT = 0; // a próxima linha começa do zero
        EraseFromDetail(appId);
        foreach (var t in new[] { "app_tick", "app_mem", "app_min", "app_hour", "app_day" }) Run($"DELETE FROM {t} WHERE app_id=$0", appId);
        Run("UPDATE raw SET fg_app_id=NULL WHERE fg_app_id=$0", appId);
    }

    /// <summary>
    /// O aplicativo a que esta imagem sempre pertenceu, aprendido com os nomes que o ícone da bandeja já deu.
    /// Serve quando ele está fechado. Imagem que já apareceu em dois aplicativos não diz qual é, e fica sem ligação.
    /// </summary>
    public long? AppOfImage(string image) => long.TryParse(Setting(ImageKey(image)), out var id) && id > 0 ? Long("SELECT coalesce(merged_into,app_id) FROM app WHERE app_id=$0", id) : null;
    public void LearnImage(string image, long appId)
    {
        var old = Setting(ImageKey(image));
        if (old is null) SetSetting(ImageKey(image), appId.ToString(CultureInfo.InvariantCulture));
        else if (old != "0" && AppOfImage(image) != appId) SetSetting(ImageKey(image), "0");
    }
    private string ImageKey(string image) => "image-app:" + Convert.ToHexString(Hash("image:" + image.ToLowerInvariant()));

    public string AppKind(long appId) => Scalar("SELECT kind FROM app WHERE app_id=$0", appId) as string ?? "app";

    /// <summary>Nome e tipo escolhidos pela pessoa. Um aplicativo privado continua privado.</summary>
    public bool EditApp(long appId, string? name, string? kind) =>
        Run("UPDATE app SET name=coalesce($1,name), kind=coalesce($2,kind) WHERE app_id=$0 AND kind IN('app','game','ai','system')", appId, name, kind) > 0;

    public void AddChange(long utcMs, string component, string? old, string now) =>
        Run("INSERT INTO change(utc_lo,utc_hi,component,old,new,imported) VALUES($0,$0,$1,$2,$3,0)", utcMs, component, old, now);

    public string? Setting(string key) => Scalar("SELECT value FROM setting WHERE key=$0", key) as string;
    public void SetSetting(string key, string value) =>
        Run("INSERT INTO setting VALUES($0,$1) ON CONFLICT(key) DO UPDATE SET value=$1 WHERE value<>$1", key, value);

    // Eventos e quedas ---------------------------------------------------------------------------
    public long Bookmark(string channel) => long.TryParse(Scalar("SELECT xml FROM bookmark WHERE channel=$0", channel) as string, out var v) ? v : 0;

    /// <param name="bootId">Nulo na primeira importação, antes de existir a partida atual.</param>
    public void AddEvents(string channel, long last, IReadOnlyList<WinEvent> events, long? bootId, long offset)
    {
        foreach (var e in events)
        {
            var ms = e.UtcMs - offset;
            object? t = bootId is { } b && ms >= 0 ? PcTime.Key(b, ms) : null;
            Run("INSERT OR IGNORE INTO event(record_key,utc_ms,t,kind,severity,fields,imported) VALUES($0,$1,$2,$3,$4,$5,$6)",
                $"{channel}/{e.RecordId}/{e.UtcMs}", e.UtcMs, t, e.Kind, e.Severity, JsonSerializer.Serialize(e.Fields), bootId is null ? 1 : 0);
            if (e.Kind is "update" or "driver")
                Run("INSERT INTO change(utc_lo,utc_hi,component,old,new,imported) VALUES($0,$0,$1,NULL,$2,$3)", e.UtcMs, e.Kind, EventCatalog.Describe(e.Kind, e.Fields).Detail, bootId is null ? 1 : 0);
        }
        Run("INSERT INTO bookmark VALUES($0,$1) ON CONFLICT(channel) DO UPDATE SET xml=$1 WHERE xml<>$1", channel, last.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Monta as partidas antigas a partir do log do Windows. Só na primeira vez, antes da partida atual.</summary>
    public void ImportBoots(long currentStartUtc)
    {
        var starts = new List<long>();
        using (var r = Cmd("SELECT utc_ms FROM event WHERE kind='boot' ORDER BY utc_ms", []).ExecuteReader())
            while (r.Read()) starts.Add(r.GetInt64(0));
        long id = 0;
        // Dois eventos de partida no mesmo instante são a mesma partida
        foreach (var s in starts.Where(s => s < currentStartUtc - 60_000).Distinct())
            Run("INSERT INTO boot(boot_id,guid,start_utc_ms,imported) VALUES($0,$1,$2,1)", ++id, SHA256.HashData(Encoding.UTF8.GetBytes($"importada {s}"))[..16], s);
    }

    /// <summary>Decide como cada partida antiga acabou e abre um incidente por partida que morreu.</summary>
    public void ResolveEnds(long currentBootId)
    {
        var open = new List<(long Id, long Start, long? Last, long Next)>();
        using (var r = Cmd("""
            SELECT b.boot_id,b.start_utc_ms,CASE WHEN b.imported=0 THEN b.last_ms END,(SELECT start_utc_ms FROM boot n WHERE n.boot_id>b.boot_id ORDER BY n.boot_id LIMIT 1)
            FROM boot b WHERE b.end_kind IS NULL AND b.boot_id<$0 ORDER BY b.boot_id
            """, [currentBootId]).ExecuteReader())
            while (r.Read()) open.Add((r.GetInt64(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.GetInt64(3)));
        foreach (var b in open)
        {
            long? lastUtc = b.Last is { } l ? b.Start + l : null;
            var clean = Long("SELECT max(utc_ms) FROM event WHERE kind='shutdown' AND utc_ms>$0 AND utc_ms<$1", b.Start, b.Next + 5000);
            if (clean is { } c) { Run("UPDATE boot SET end_kind='clean',end_utc_lo=$1,end_utc_hi=$1 WHERE boot_id=$0", b.Id, c); continue; }
            string? Near(string kind) => Scalar("SELECT fields FROM event WHERE kind=$0 AND utc_ms BETWEEN $1 AND $2 ORDER BY utc_ms LIMIT 1", kind, b.Next - 60_000, b.Next + 600_000) as string;
            var (crash, stop) = (Near("boot_after_crash"), Near("dirty_stop"));
            if (crash is null && stop is null)
            {
                // O log ainda pode estar sendo escrito: só desiste 10 min depois da partida seguinte
                if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - b.Next > 600_000)
                    Run("UPDATE boot SET end_kind='unknown',end_utc_lo=$1,end_utc_hi=$2 WHERE boot_id=$0", b.Id, lastUtc ?? b.Start, b.Next);
                continue;
            }
            static string? F(string? json, string k) => json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json)!.GetValueOrDefault(k);
            var kind = F(crash, "BugcheckCode") is { } code and not "0" ? "bugcheck" : "unexpected";
            var lo = new[] { lastUtc ?? 0, long.TryParse(F(stop, "stop_utc_ms"), out var su) ? su : 0 }.Max();
            if (lo < b.Start || lo > b.Next) lo = lastUtc ?? b.Start;
            Run("UPDATE boot SET end_kind=$1,end_utc_lo=$2,end_utc_hi=$3 WHERE boot_id=$0", b.Id, kind, lo, b.Next);
            Run("INSERT OR IGNORE INTO incident(kind,dead_boot_id,utc_lo,utc_hi) VALUES($0,$1,$2,$3)", kind, b.Id, lo, b.Next);
            if (b.Last is { } last)
                Run("INSERT OR IGNORE INTO keep_range VALUES($0,$1,(SELECT incident_id FROM incident WHERE dead_boot_id=$2))", PcTime.Key(b.Id, Math.Max(0, last - 30 * 60_000)), PcTime.Key(b.Id, last + 10_000), b.Id);
        }
    }

    public bool Answer(long incidentId, string answer, long utcMs) =>
        Run("UPDATE incident SET answer=$1,answered_utc_ms=$2 WHERE incident_id=$0", incidentId, answer, utcMs) > 0;

    // Cuidados --------------------------------------------------------------------------------------
    /// <summary>Apaga o que venceu, em lotes. Só depois que as quedas desta partida foram resolvidas.</summary>
    /// <param name="minutes">Quantos minutos de gravação cabem no lote. O gravador limpa de 10 em 10 min: limpar a cada minuto regravava as mesmas páginas dez vezes.</param>
    public void Clean(long utcMs, int rawDays = 7, int appDays = 90, int minutes = 5)
    {
        const long Day = 86_400_000;
        CleanFrames(utcMs, appDays, 60 * minutes);
        CleanDest(utcMs, 30 * minutes);
        if (Long("SELECT t0 FROM host_min WHERE utc_ms>=$0 ORDER BY utc_ms LIMIT 1", utcMs - rawDays * Day) is { } week)
        {
            void Old(string t, int n) => Run($"DELETE FROM {t} WHERE t IN (SELECT DISTINCT t FROM {t} x WHERE x.t<$0 AND NOT EXISTS(SELECT 1 FROM keep_range k WHERE x.t BETWEEN k.t0 AND k.t1) ORDER BY x.t LIMIT $1)", week, n);
            Old("raw", 34 * minutes);
            if (OldTicksTo > long.MinValue) foreach (var t in OldTables) Old(t, 34 * minutes);
        }
        if (Long("SELECT t0 FROM host_min WHERE utc_ms>=$0 ORDER BY utc_ms LIMIT 1", utcMs - appDays * Day) is { } quarter)
            foreach (var t in new[] { "app_min", "self_min", "net_min" }) Run($"DELETE FROM {t} WHERE t0 IN (SELECT DISTINCT t0 FROM {t} WHERE t0<$0 ORDER BY t0 LIMIT $1)", quarter, 4 * minutes);
    }

    /// <summary>Cópia conferida. A antiga só sai depois que a nova passou.</summary>
    public string Backup(string directory, DateTime now, int keep = 4)
    {
        System.IO.Directory.CreateDirectory(directory);
        var file = System.IO.Path.Combine(directory, $"lastro-{now:yyyy-MM-dd-HHmmss}.db");
        var temp = file + ".parcial";
        File.Delete(temp);
        using (var src = Connect(SqliteOpenMode.ReadWrite))
        using (var c = src.CreateCommand()) { c.CommandTimeout = 0; c.CommandText = "VACUUM INTO $f"; c.Parameters.AddWithValue("$f", temp); c.ExecuteNonQuery(); }
        using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            copy.Open();
            using var c = copy.CreateCommand();
            c.CommandTimeout = 0;
            c.CommandText = "PRAGMA integrity_check";
            if (c.ExecuteScalar() as string != "ok") { copy.Close(); File.Delete(temp); throw new InvalidOperationException("A cópia não passou na verificação."); }
            c.CommandText = "SELECT count(*) FROM host_min";
            if (c.ExecuteScalar() is not long n || n == 0 && Query("SELECT count(*) FROM host_min", r => r.GetInt64(0)).First() > 1) throw new InvalidOperationException("A cópia saiu vazia.");
        }
        File.Move(temp, file);
        File.Copy(System.IO.Path.Combine(Directory, "chave.bin"), System.IO.Path.Combine(directory, "chave.bin"), true);

        var all = System.IO.Directory.GetFiles(directory, "lastro-????-??-??-??????.db").OrderDescending(StringComparer.Ordinal).ToArray();
        var monthly = all.GroupBy(f => System.IO.Path.GetFileName(f)[..14]).Select(g => g.Last()).Take(6);
        foreach (var f in all.Except(all.Take(keep)).Except(monthly)) File.Delete(f);
        return file;
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params object?[] args)
    {
        lock (_readLock)
        {
            using var c = _r.CreateCommand();
            c.CommandText = sql;
            for (var i = 0; i < args.Length; i++) c.Parameters.AddWithValue("$" + i, args[i] ?? DBNull.Value);
            using var r = c.ExecuteReader();
            var l = new List<T>();
            while (r.Read()) l.Add(map(r));
            return l;
        }
    }

    public void Dispose()
    {
        foreach (var c in _cmds.Values) c.Dispose();
        _r?.Dispose();
        _w?.Dispose();
    }
}
