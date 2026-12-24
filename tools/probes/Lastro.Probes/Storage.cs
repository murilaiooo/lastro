using System.Diagnostics;
using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Probes;

/// <summary>P3 e P4. Dados inventados, esquema verdadeiro.</summary>
internal static class Storage
{
    private const int Disks = 5, AppsPerTick = 12, AppsPerMinute = 25, AppsPerHour = 60, AppsPerDay = 100;

    private static SqliteConnection Open(string db, bool bulk)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        c.Open();
        Exec(c, bulk
            ? "PRAGMA journal_mode=OFF; PRAGMA synchronous=OFF; PRAGMA cache_size=-262144;"
            : "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA secure_delete=ON; PRAGMA busy_timeout=2000;");
        return c;
    }

    private static void Exec(SqliteConnection c, string sql) { using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery(); }

    /// <summary>Insere em uma tabela com um valor inteiro por coluna, dado pelo nome.</summary>
    private sealed class Inserter : IDisposable
    {
        private readonly SqliteCommand _k;
        public string[] Columns { get; }
        public Inserter(SqliteConnection c, string table, SqliteTransaction? tx = null)
        {
            var cols = new List<string>();
            using (var q = c.CreateCommand())
            {
                q.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
                using var r = q.ExecuteReader();
                while (r.Read()) cols.Add(r.GetString(0));
            }
            Columns = [.. cols];
            _k = c.CreateCommand();
            _k.Transaction = tx;
            _k.CommandText = $"INSERT INTO {table} VALUES({string.Join(',', Columns.Select((_, i) => "$" + i))})";
            for (var i = 0; i < Columns.Length; i++) _k.Parameters.Add("$" + i, SqliteType.Integer);
        }
        public object? this[int i] { set => _k.Parameters[i].Value = value ?? DBNull.Value; }
        public SqliteTransaction? Tx { set => _k.Transaction = value; }
        public void Run() => _k.ExecuteNonQuery();
        public void Dispose() => _k.Dispose();
    }

    private static void Seed(SqliteConnection c)
    {
        Exec(c, "INSERT INTO boot(boot_id,guid,start_utc_ms) VALUES(1,x'01',0); INSERT INTO epoch VALUES(1,0,x'01','sintético');");
        for (var i = 1; i <= 400; i++) Exec(c, $"INSERT INTO app VALUES({i},x'{i:X8}','Aplicativo {i}','app',NULL)");
        for (var i = 1; i <= Disks; i++) Exec(c, $"INSERT INTO component VALUES({i},'{(i < 3 ? "nvme" : "sata")}',x'{i:X8}','Disco {i}',0,0)");
    }

    private static object? HostValue(string col, long len, Random r) => col switch
    {
        "awake_ms" or "input_ms" => len,
        "asleep_ms" or "present_ms" or "noinput_ms" or "locked_ms" or "nosession_ms" or "agentlost_ms" or "away_both_mj" or "away_both_cov_ms" => 0L,
        _ when col.EndsWith("cov_ms") => len,
        _ when col.EndsWith("_mj") => r.NextInt64(len * 20, len * 150),
        _ when col.EndsWith("_b") => r.NextInt64(0, len * 700),
        _ when col.Contains("c10_ms") || col.Contains("mib_ms") => r.NextInt64(len * 200, len * 700),
        _ when col.EndsWith("_ms") => r.NextInt64(0, len),
        _ => r.NextInt64(0, 60_000),
    };

    private static void Host(Inserter t, long key, long utc, long len, Random r)
    {
        for (var i = 0; i < t.Columns.Length; i++)
            t[i] = t.Columns[i] switch
            {
                "t0" or "utc_hour" or "local_date" => key, "len_ms" => len, "utc_ms" => utc, "epoch_id" or "epochs" => 1L,
                "flags" => 0L, "tz" => "America/Sao_Paulo", "minutes" => len / 60_000, var c => HostValue(c, len, r),
            };
        t.Run();
    }

    private static void Disk(Inserter t, long key, int id, long len, Random r)
    {
        long[] v = [key, id, len, r.Next(90_000), r.Next(90_000), r.Next(3000), 50, len * 360, len, 360];
        for (var i = 0; i < v.Length; i++) t[i] = v[i];
        t.Run();
    }

    private static void App(Inserter t, long key, int app, long len, Random r)
    {
        long[] v = [key, app, app == 1 ? len : 0, len, r.NextInt64(0, len), r.Next(2000), r.Next(3000), r.Next(3000), r.Next(900_000), r.Next(90_000), 0, 0];
        for (var i = 0; i < v.Length; i++) t[i] = v[i];
        t.Run();
    }

    private static void Raw(Inserter t, long key, long n, Random r)
    {
        for (var i = 0; i < t.Columns.Length; i++)
            t[i] = t.Columns[i] switch
            {
                "t" => key, "epoch_id" or "state" or "disk_busy_id" => 1L, "flags" => 0L, "fg_app_id" => 3L, "unbiased_ms" => n * 2000,
                "cpu_pwh" => 200_000_000_000_000 + n * 33_000_000_000, "cpu_src_100ns" => n * 20_000_000, "gpu_mj" => 90_000_000 + n * 35_000,
                "sys_idle_100ns" => 600_000_000_000 + n * 500_000_000, "sys_total_100ns" => 640_000_000_000 + n * 640_000_000,
                "disk_rd_b" or "disk_wr_b" => 80_000_000_000 + n * 2_000_000, "rx_b" or "tx_b" => 9_000_000_000 + n * 200_000,
                _ => (object)r.NextInt64(0, 30_000),
            };
        t.Run();
    }

    /// <summary>Banco inteiro, 24 h por dia.</summary>
    public static int Generate(string db, string schema, int years)
    {
        File.Delete(db);
        var sw = Stopwatch.StartNew();
        using var c = Open(db, true);
        Exec(c, File.ReadAllText(schema));
        Seed(c);
        Exec(c, "PRAGMA foreign_keys=OFF");
        var r = new Random(1);
        long days = years * 365L, end = days * 1440;
        const long utc0 = 1_450_000_000_000 / 60_000 * 60_000;
        long Key(long minute) => PcTime.Key(1 + minute / 1440 / 30, minute % (1440 * 30) * 60_000);
        Exec(c, "BEGIN");
        using (var host = new Inserter(c, "host_min")) using (var disk = new Inserter(c, "disk_min")) using (var app = new Inserter(c, "app_min"))
            for (long m = 0; m < end; m++)
            {
                Host(host, Key(m), utc0 + m * 60_000, 60_000, r);
                for (var d = 1; d <= Disks; d++) Disk(disk, Key(m), d, 60_000, r);
                if (m >= end - 90 * 1440) for (var a = 1; a <= AppsPerMinute; a++) App(app, Key(m), a, 60_000, r);
            }
        Console.WriteLine($"minutos {sw.Elapsed}");
        using (var host = new Inserter(c, "host_hour")) using (var disk = new Inserter(c, "disk_hour")) using (var app = new Inserter(c, "app_hour"))
            for (long h = 0; h < days * 24; h++)
            {
                var k = utc0 / 3_600_000 + h;
                Host(host, k, 0, 3_600_000, r);
                for (var d = 1; d <= Disks; d++) Disk(disk, k, d, 3_600_000, r);
                for (var a = 1; a <= AppsPerHour; a++) App(app, k, a, 3_600_000, r);
            }
        using (var host = new Inserter(c, "host_day")) using (var disk = new Inserter(c, "disk_day")) using (var app = new Inserter(c, "app_day"))
            for (long d0 = 0; d0 < days; d0++)
            {
                var k = utc0 / 86_400_000 + d0;
                Host(host, k, 0, 86_400_000, r);
                for (var d = 1; d <= Disks; d++) Disk(disk, k, d, 86_400_000, r);
                for (var a = 0; a < AppsPerDay; a++) App(app, k, (int)(a < 60 ? a + 1 : 61 + (d0 * 7 + a) % 340), 86_400_000, r);
            }
        using (var raw = new Inserter(c, "raw")) using (var tick = new Inserter(c, "app_tick"))
            for (long m = end - 7 * 1440; m < end; m++)
                for (var s = 0; s < 30; s++)
                {
                    Raw(raw, Key(m) + s * 2000, m * 30 + s, r);
                    if (s % 5 == 0) for (var a = 1; a <= AppsPerTick; a++) Tick(tick, Key(m) + s * 2000, a, r);
                }
        Exec(c, "COMMIT");
        Exec(c, "PRAGMA optimize");
        Console.WriteLine($"pronto em {sw.Elapsed}, {new FileInfo(db).Length / 1e6:F0} MB");
        return 0;
    }

    private static void Tick(Inserter t, long key, int app, Random r)
    {
        long[] v = [key, app, 10_000, r.Next(9999), 0, r.Next(999), r.Next(999), r.Next(99_999), r.Next(9999), 0, 0];
        for (var i = 0; i < v.Length; i++) t[i] = v[i];
        t.Run();
    }

    public static int Queries(string db)
    {
        using var c0 = new SqliteConnection($"Data Source={db};Pooling=False");
        c0.Open();
        long Scalar(string s) { using var k = c0.CreateCommand(); k.CommandText = s; return Convert.ToInt64(k.ExecuteScalar()); }
        Console.WriteLine($"SQLite {new SqliteConnection().ServerVersion}");
        long u0 = Scalar("SELECT min(utc_ms) FROM host_min"), u1 = Scalar("SELECT max(utc_ms) FROM host_min");
        c0.Dispose();
        var days = (u1 - u0) / 86_400_000;

        // Colunas da tela Registro: energia, rede, temperatura, uso, cobertura
        const string cols = "awake_ms,input_ms,noinput_ms,locked_ms,both_cpu_mj,both_gpu_mj,both_cov_ms,cpu_mw_max,gpu_mw_max,rx_b,tx_b,net_cov_ms,rx_bps_max,gpu_c10_ms,gpu_cov_ms,gpu_c10_max";
        string Rank(string t, string k) => $"SELECT a.name,s.* FROM (SELECT app_id,sum(fg_ms) f,sum(run_ms),sum(cpu_ms) c,sum(gpu_ms),sum(rx_b),sum(tx_b) FROM {t} WHERE {k} BETWEEN $a AND $b GROUP BY app_id ORDER BY c DESC LIMIT 20) s JOIN app a USING(app_id)";
        (string Name, long Span, string[] Sql)[] views =
        [
            ("1 dia", 1, [$"SELECT utc_ms,{cols} FROM host_min WHERE utc_ms BETWEEN $am AND $bm",
                "SELECT h.utc_ms,d.c10_ms,d.c10_cov_ms FROM host_min h JOIN disk_min d ON d.t0=h.t0 AND d.component_id IN(1,2) WHERE h.utc_ms BETWEEN $am AND $bm",
                Rank("app_hour", "utc_hour"), "SELECT * FROM event WHERE utc_ms BETWEEN $am AND $bm"]),
            ("1 ano", 480, [$"SELECT utc_hour,{cols} FROM host_hour WHERE utc_hour BETWEEN $a AND $b",
                "SELECT utc_hour,component_id,c10_ms,c10_cov_ms FROM disk_hour WHERE utc_hour BETWEEN $a AND $b AND component_id IN(1,2)",
                Rank("app_day", "local_date"), "SELECT * FROM event WHERE utc_ms BETWEEN $am AND $bm"]),
            ("10 anos", days, [$"SELECT local_date,{cols} FROM host_day WHERE local_date BETWEEN $a AND $b",
                "SELECT local_date,component_id,c10_ms,c10_cov_ms FROM disk_day WHERE local_date BETWEEN $a AND $b AND component_id IN(1,2)",
                Rank("app_day", "local_date"), "SELECT * FROM event WHERE utc_ms BETWEEN $am AND $bm"]),
        ];
        var rnd = new Random(2);
        foreach (var v in views)
        {
            var full = new List<double>(); var cold = new List<double>(); var parts = v.Sql.Select(_ => new List<double>()).ToArray();
            foreach (var isCold in new[] { true, false })
            {
                SqliteConnection? warm = isCold ? null : OpenRead(db);
                for (var n = 0; n < (isCold ? 15 : 200); n++)
                {
                    if (isCold) DropFileCache(db);
                    var c = warm ?? OpenRead(db);
                    var a = u0 + rnd.NextInt64(0, Math.Max(1, days - v.Span)) * 86_400_000;
                    var b = a + v.Span * 86_400_000 - 1;
                    var t0 = Stopwatch.GetTimestamp();
                    for (var i = 0; i < v.Sql.Length; i++)
                    {
                        var t1 = Stopwatch.GetTimestamp();
                        using var k = c.CreateCommand();
                        k.CommandText = v.Sql[i];
                        var div = v.Sql[i].Contains("local_date") ? 86_400_000 : 3_600_000;
                        if (v.Sql[i].Contains("$am")) { k.Parameters.AddWithValue("$am", a); k.Parameters.AddWithValue("$bm", b); }
                        else { k.Parameters.AddWithValue("$a", a / div); k.Parameters.AddWithValue("$b", b / div); }
                        using var r = k.ExecuteReader();
                        while (r.Read()) for (var x = 0; x < r.FieldCount; x++) _ = r.GetValue(x);
                        if (!isCold) parts[i].Add(Probes.Us(t1, Stopwatch.GetTimestamp()));
                    }
                    (isCold ? cold : full).Add(Probes.Us(t0, Stopwatch.GetTimestamp()));
                    if (warm is null) c.Dispose();
                }
                warm?.Dispose();
            }
            Console.WriteLine($"{v.Name}, quente, us: {Probes.Dist(full)}");
            for (var i = 0; i < parts.Length; i++) Console.WriteLine($"    parte {i + 1}: {Probes.Dist(parts[i])}");
            Console.WriteLine($"{v.Name}, frio, us: {Probes.Dist(cold)}");
        }
        return 0;
    }

    private static SqliteConnection OpenRead(string db)
    {
        var c = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False");
        c.Open();
        Exec(c, "PRAGMA cache_size=-16384"); // 16 MB: o serviço tem 100 MB no máximo
        return c;
    }

    // Abrir sem cache, sem outro handle aberto, faz o Windows descartar as páginas do arquivo.
    private static void DropFileCache(string db)
    {
        using var h = Native.CreateFileW(db, Native.GenericRead, 3, 0, 3, 0x20000000, 0);
        if (h.IsInvalid) throw new System.ComponentModel.Win32Exception();
    }

    /// <summary>P3. Uma transação FULL a cada 2 s com a carga completa de escrita, limpeza e checkpoint.</summary>
    public static int CommitProbe(string dir, string schema, double hours)
    {
        Directory.CreateDirectory(dir);
        var db = Path.Combine(dir, "p3.db");
        foreach (var f in new[] { db, db + "-wal", db + "-shm" }) File.Delete(f);
        using var c = Open(db, false);
        Exec(c, File.ReadAllText(schema));
        Seed(c);
        var r = new Random(3);
        using var raw = new Inserter(c, "raw"); using var tick = new Inserter(c, "app_tick"); using var dtick = new Inserter(c, "disk_tick");
        using var host = new Inserter(c, "host_min"); using var disk = new Inserter(c, "disk_min"); using var app = new Inserter(c, "app_min");
        using var log = new StreamWriter(Path.Combine(dir, "p3.csv"));
        log.WriteLine("ms,commit_us,tudo_us,atraso_ms,escrito_b");
        var start = Native.InterruptMs();
        var due = start; List<double> us = [];
        var me = Process.GetCurrentProcess();
        using var summary = new StreamWriter(Path.Combine(dir, "p3-resumo.txt")) { AutoFlush = true };
        for (long n = 0; due - start < hours * 3_600_000; n++)
        {
            Probes.SleepTo(due);
            var late = Native.InterruptMs() - due;
            var key = PcTime.Key(1, n * 2000);
            var t0 = Stopwatch.GetTimestamp();
            using (var tx = c.BeginTransaction())
            {
                foreach (var t in new[] { raw, tick, dtick, host, disk, app }) t.Tx = tx;
                Raw(raw, key, n, r);
                if (n % 5 == 0)
                {
                    for (var a = 1; a <= AppsPerTick; a++) Tick(tick, key, a, r);
                    for (var d = 1; d <= Disks; d++)
                    {
                        long[] v = [key, d, 80_000_000_000 + n * 90_000, 60_000_000_000 + n * 2_000_000, 600_000_000_000 + n * 100_000_000, 35];
                        for (var i = 0; i < v.Length; i++) dtick[i] = v[i];
                        dtick.Run();
                    }
                }
                if (n % 30 == 29)
                {
                    var mk = PcTime.Key(1, (n - 29) * 2000);
                    Host(host, mk, n * 2000, 60_000, r);
                    for (var d = 1; d <= Disks; d++) Disk(disk, mk, d, 60_000, r);
                    for (var a = 1; a <= AppsPerMinute; a++) App(app, mk, a, 60_000, r);
                    // Limpeza com o mesmo volume do regime: apaga o que passou de 1 h
                    var old = PcTime.Key(1, Math.Max(0, n * 2000 - 3_600_000));
                    using var k = c.CreateCommand();
                    k.Transaction = tx;
                    k.CommandText = $"DELETE FROM raw WHERE t<{old}; DELETE FROM app_tick WHERE t<{old}; DELETE FROM disk_tick WHERE t<{old}; DELETE FROM app_min WHERE t0<{old}";
                    k.ExecuteNonQuery();
                }
                var t1 = Stopwatch.GetTimestamp();
                tx.Commit();
                var t2 = Stopwatch.GetTimestamp();
                us.Add(Probes.Us(t1, t2));
                log.WriteLine($"{key & PcTime.MsMask},{us[^1]:F0},{Probes.Us(t0, t2):F0},{late},{Written(me)}");
            }
            if (n % 300 == 299)
            {
                log.Flush(); me.Refresh();
                var h = (Native.InterruptMs() - start) / 3_600_000.0;
                summary.BaseStream.SetLength(0);
                summary.WriteLine($"{h:F2} h. Commit em us: {Probes.Dist(us)}. Escrito {Written(me) / 1e6:F1} MB, {Written(me) / 1e6 / h * 24:F0} MB por dia. CPU {me.TotalProcessorTime.TotalSeconds:F1} s. Memória privada {me.PrivateMemorySize64 / 1e6:F0} MB");
            }
            due += 2000;
            if (Native.InterruptMs() > due + 2000) due = Native.InterruptMs(); // PC suspenso: recomeça dali
        }
        return 0;
    }

    private static ulong Written(Process p) { GetProcessIoCounters(p.Handle, out var io); return io.WriteBytes; }
    private struct Io { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
    [System.Runtime.InteropServices.DllImport("kernel32")]
    private static extern int GetProcessIoCounters(nint h, out Io io);
}
