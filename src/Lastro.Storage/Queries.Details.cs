using Lastro.Contracts;
using Lastro.Core;

namespace Lastro.Storage;

public sealed partial class Store
{
    /// <summary>Um dia por linha, no fuso do PC. O dia de hoje sai dos minutos.</summary>
    public DayRow[] Days(RangeRequest q, long nowUtc)
    {
        var (a, b, today) = (LocalDate(q.FromUtcMs), LocalDate(Math.Max(q.FromUtcMs, q.ToUtcMs - 1)), LocalDate(nowUtc));
        var games = Query("SELECT d.local_date,sum(d.fg_ms) FROM app_day d JOIN app a ON a.app_id=d.app_id AND a.kind='game' WHERE d.local_date BETWEEN $0 AND $1 GROUP BY d.local_date", r => (r.GetInt64(0), r.GetInt64(1)), a, b).ToDictionary(x => x.Item1, x => x.Item2);
        // Lacuna inteira dentro de um dia entra nele. A que atravessa a meia-noite não tem dia certo
        var bulk = new Dictionary<(long, string), double>();
        Query("SELECT d.source,d.amount,b.start_utc_ms+(d.t0&68719476735),b.start_utc_ms+(d.t1&68719476735) FROM bulk_delta d JOIN boot b ON b.boot_id=d.t0>>36 WHERE b.start_utc_ms+(d.t1&68719476735)>=$0 AND b.start_utc_ms+(d.t0&68719476735)<$1", r =>
        {
            if (LocalDate(r.GetInt64(2)) is var d && d == LocalDate(r.GetInt64(3))) bulk[(d, r.GetString(0))] = bulk.GetValueOrDefault((d, r.GetString(0))) + r.GetInt64(1);
            return 0;
        }, q.FromUtcMs - 86_400_000, q.ToUtcMs + 86_400_000);
        double B(long d, string s) => bulk.GetValueOrDefault((d, s));
        var days = Query("SELECT local_date,awake_ms,input_ms+present_ms,noinput_ms+locked_ms+nosession_ms,cpu_mj,gpu_mj,rx_b,tx_b,gpu_c10_max FROM host_day WHERE local_date BETWEEN $0 AND $1 AND local_date<$2 ORDER BY local_date DESC", r =>
        {
            var d = r.GetInt64(0);
            return new DayRow((int)d, r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), ((N(r, 4) ?? 0) + B(d, "cpu")) / MjPerKwh, ((N(r, 5) ?? 0) + B(d, "gpu")) / MjPerKwh, (N(r, 6) ?? 0) + (long)B(d, "rx"), (N(r, 7) ?? 0) + (long)B(d, "tx"), N(r, 8) / 10.0, games.GetValueOrDefault(d), false);
        }, a, b, today);
        if (a <= today && today <= b)
        {
            var (from, to) = DayRange(today);
            var s = Summary(new(from, to), nowUtc);
            if (s.OnMs > 0) days.Insert(0, new((int)today, s.OnMs, s.InputMs + s.PresentMs, s.AwayMs, s.CpuKwh, s.GpuKwh, s.RxB, s.TxB, s.GpuCMax, s.GameMs, true));
        }
        return [.. days];
    }

    public DisksReply Disks(RangeRequest q)
    {
        var hourly = q.ToUtcMs - q.FromUtcMs > 3 * 86_400_000L;
        const string Cols = "sum(d.rd_kib),sum(d.wr_kib),sum(d.busy_ms),sum(d.cov_ms),max(d.c10_max)";
        var use = Query(hourly
            ? $"SELECT d.component_id,{Cols} FROM disk_hour d WHERE d.utc_hour>=$0/3600000 AND d.utc_hour<=$1/3600000 GROUP BY 1"
            : $"SELECT d.component_id,{Cols} FROM host_min m JOIN disk_min d ON d.t0=m.t0 WHERE m.utc_ms>=$0 AND m.utc_ms<$1 GROUP BY 1",
            r => (Id: r.GetInt64(0), Read: N(r, 1), Write: N(r, 2), Busy: N(r, 3), Cov: N(r, 4), Max: N(r, 5)), q.FromUtcMs, q.ToUtcMs).ToDictionary(x => x.Id);
        var temps = new Dictionary<long, long>();
        if (Query("SELECT max(t) FROM raw", r => N(r, 0))[0] is { } end)
            ReadTicks(end - 300_000, end, TickKinds.Disks, k => { foreach (var d in ((DiskTicks)k).Disks) if (d.C is { } c) temps[d.ComponentId] = c; });
        var disks = Query("""
            SELECT c.component_id,c.name,c.kind='nvme',NULL,
              h.wear_pct,h.written_b,h.read_b,h.power_h,h.unsafe_stops,h.media_errors,h.utc_ms
            FROM component c LEFT JOIN health_sample h ON h.component_id=c.component_id AND h.utc_ms=(SELECT max(utc_ms) FROM health_sample x WHERE x.component_id=c.component_id)
            WHERE c.kind IN('nvme','sata') ORDER BY c.component_id
            """, r =>
        {
            var u = use.GetValueOrDefault(r.GetInt64(0));
            return new DiskRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2) == 1, temps.TryGetValue(r.GetInt64(0), out var c) ? c : null, u.Max / 10.0, u.Read, u.Write, u is { Cov: > 0, Busy: not null } ? 100.0 * u.Busy / u.Cov : null,
                (int?)N(r, 4), N(r, 5), N(r, 6), N(r, 7), N(r, 8), N(r, 9), N(r, 10));
        });
        var volumes = Query("""
            SELECT c.name,n.free_b,n.total_b,o.free_b,o.local_date FROM component c
            JOIN volume_sample n ON n.component_id=c.component_id AND n.local_date=(SELECT max(local_date) FROM volume_sample x WHERE x.component_id=c.component_id)
            LEFT JOIN volume_sample o ON o.component_id=c.component_id AND o.local_date=(SELECT min(local_date) FROM volume_sample x WHERE x.component_id=c.component_id AND x.local_date>=$0) AND o.local_date<n.local_date
            WHERE c.kind='volume' AND n.local_date>=$1 ORDER BY c.name
            """, r => new VolumeRow(r.GetString(0), r.GetInt64(1), r.GetInt64(2), N(r, 3), (int?)N(r, 4)), LocalDate(q.ToUtcMs - 31 * 86_400_000L), LocalDate(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 2 * 86_400_000L));
        return new([.. disks], [.. volumes]);
    }

    /// <summary>Partidas de jogo a partir dos minutos em primeiro plano. Consumo e temperatura são do PC inteiro naqueles minutos.</summary>
    private List<GameRow> GamesFromMinutes(RangeRequest q)
    {
        const long Break = 10 * 60_000;
        var games = new List<GameRow>();
        (long App, string Name, long From, long To, long Played, double Mj, double Cov, double C, double GBusy, double GCov, double Busy, double Load, double Ram, double Vram, long Thermal)? open = null;
        void Close()
        {
            if (open is { } o && o.Played >= 60_000)
                games.Add(new(o.App, o.Name, o.From, o.To, o.Played, o.Mj / MjPerKwh, Div(o.Mj, o.Cov), o.C > 0 ? o.C / 10 : null, Div(o.GBusy, o.GCov, 100), Div(o.Busy, o.Load, 100), o.Ram > 0 ? o.Ram : null, o.Vram > 0 ? o.Vram : null, o.Thermal));
            open = null;
        }
        Query("""
            SELECT a.app_id,a.name,m.utc_ms,m.len_ms,d.fg_ms,m.both_cpu_mj+m.both_gpu_mj,m.both_cov_ms,m.gpu_c10_max,m.gpu_busy_ms,m.gpu_cov_ms,m.cpu_busy_ms,m.load_cov_ms,m.ram_mib_max,m.vram_mib_max,m.gpu_thr_thermal_ms
            FROM app a JOIN app_min d ON d.app_id=a.app_id AND d.fg_ms>0 JOIN host_min m ON m.t0=d.t0 WHERE a.kind='game' AND m.utc_ms>=$0 AND m.utc_ms<$1 ORDER BY a.app_id,m.utc_ms
            """, r =>
        {
            var (app, t, len) = (r.GetInt64(0), r.GetInt64(2), r.GetInt64(3));
            if (open is not { } o || o.App != app || t - o.To > Break) { Close(); o = new() { App = app, Name = r.GetString(1), From = t }; }
            double V(int i) => N(r, i) ?? 0;
            open = o with
            {
                To = t + len, Played = o.Played + r.GetInt64(4), Mj = o.Mj + V(5), Cov = o.Cov + V(6), C = Math.Max(o.C, V(7)), GBusy = o.GBusy + V(8), GCov = o.GCov + V(9), Busy = o.Busy + V(10), Load = o.Load + V(11),
                Ram = Math.Max(o.Ram, V(12)), Vram = Math.Max(o.Vram, V(13)), Thermal = o.Thermal + (long)V(14),
            };
            return 0;
        }, q.FromUtcMs, q.ToUtcMs);
        Close();
        return games;
    }

    public AppHistoryReply AppHistory(AppHistoryRequest q)
    {
        if (q.ToUtcMs <= q.FromUtcMs) throw new ArgumentException("Intervalo vazio.");
        var hourly = q.ToUtcMs - q.FromUtcMs <= 3 * 86_400_000L;
        var rows = hourly
            ? Query("SELECT m.utc_ms/3600000,sum(d.fg_ms),sum(d.cpu_ms),sum(d.gpu_ms) FROM host_min m JOIN app_min d ON d.t0=m.t0 AND d.app_id=$0 WHERE m.utc_ms>=$1 AND m.utc_ms<$2 GROUP BY 1 ORDER BY 1",
                r => (T: r.GetInt64(0) * 3_600_000, F: r.GetInt64(1), C: N(r, 2) ?? 0, G: N(r, 3) ?? 0), q.Id, q.FromUtcMs, q.ToUtcMs)
            : Query("SELECT local_date,fg_ms,cpu_ms,gpu_ms FROM app_day WHERE app_id=$0 AND local_date BETWEEN $1 AND $2 ORDER BY local_date",
                r => (T: DayRange(r.GetInt64(0)).From, F: r.GetInt64(1), C: N(r, 2) ?? 0, G: N(r, 3) ?? 0), q.Id, LocalDate(q.FromUtcMs), LocalDate(q.ToUtcMs - 1));
        return new(hourly ? 3600 : 86_400, [.. rows.Select(r => r.T)], [.. rows.Select(r => r.F)], [.. rows.Select(r => r.C)], [.. rows.Select(r => r.G)]);
    }

    public Fact[] Inventory() => [.. Query("SELECT component||'/'||key,value FROM epoch_fact WHERE epoch_id=(SELECT max(epoch_id) FROM epoch) ORDER BY 1", r => new Fact(r.GetString(0), r.GetString(1)))];
}
