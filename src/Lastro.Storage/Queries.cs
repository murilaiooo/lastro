using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage;

public sealed partial class Store
{
    public const int MaxPoints = 8000;
    private const double MjPerKwh = 3.6e9;

    private sealed record BootSpan(long Id, long Start, long? EndLo, long? EndHi, string? Kind, bool Imported);

    private List<BootSpan> Boots() => Query("SELECT boot_id,start_utc_ms,end_utc_lo,end_utc_hi,end_kind,imported FROM boot ORDER BY boot_id",
        r => new BootSpan(r.GetInt64(0), r.GetInt64(1), N(r, 2), N(r, 3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5) == 1));

    private static double? Div(double a, double b, double k = 1) => b > 0 ? a / b * k : null;
    private static long? N(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    public long FirstUtc() => Query("SELECT min(start_utc_ms) FROM boot", r => N(r, 0))[0] ?? 0;
    public long CollectingSince() => Query("SELECT min(utc_ms) FROM host_min", r => N(r, 0))[0]
        ?? Query("SELECT max(start_utc_ms) FROM boot", r => N(r, 0))[0] ?? 0;

    /// <summary>Até onde pode haver minuto que ainda não foi ao banco.</summary>
    private const long TailMs = 20 * 60_000;
    private (long At, List<MinuteRow> Rows)? _tail;

    /// <summary>Minutos que ainda não foram fechados, refeitos do bruto.</summary>
    private List<MinuteRow> Tail()
    {
        var boot = Query("SELECT max(boot_id) FROM boot", r => N(r, 0))[0];
        if (boot is null) return [];
        var at = Query("SELECT max(t) FROM raw WHERE t>=$0", r => N(r, 0), PcTime.Key(boot.Value, 0))[0] ?? 0;
        lock (_readLock)
        {
            // Uma tela faz vários pedidos seguidos: só refaz quando chega leitura nova
            if (_tail is { } kept && kept.At == at) return kept.Rows;
            var (engine, outs, _) = Replay(_r, null, boot.Value, 900);
            outs.Add(engine.Flush());
            List<MinuteRow> rows = [.. outs.SelectMany(o => o.Minutes)];
            _tail = (at, rows);
            return rows;
        }
    }

    private sealed class Grid(long from, int step, int n)
    {
        public readonly double[] Both = new double[n], BothCov = new double[n], Cpu = new double[n], CpuCov = new double[n], Gpu = new double[n], GpuCov = new double[n],
            Rx = new double[n], Tx = new double[n], NetCov = new double[n], C = new double[n], CCov = new double[n], N = new double[n], NCov = new double[n], Busy = new double[n], LoadCov = new double[n],
            Awake = new double[n], Asleep = new double[n], GBusy = new double[n], Ram = new double[n], RamCov = new double[n], Vram = new double[n], VramCov = new double[n], Fan = new double[n], FanCov = new double[n],
            Read = new double[n], Write = new double[n], DiskCov = new double[n], GBusyCov = new double[n], RxPeak = new double[n], TxPeak = new double[n];
        public readonly double[][] Use = [new double[n], new double[n], new double[n]];
        public readonly double[] Lo = [.. Enumerable.Repeat(double.NaN, n)], Hi = [.. Enumerable.Repeat(double.NaN, n)];
        public int At(long utc) { var i = (utc - from) / ((long)step * 1000); return utc < from || i >= n ? -1 : (int)i; }
        public void Band(int i, double lo, double hi)
        {
            if (!(Lo[i] <= lo)) Lo[i] = lo;
            if (!(Hi[i] >= hi)) Hi[i] = hi;
        }

        /// <summary>Espalha um valor médio pelo trecho que ele cobre.</summary>
        public void Fill(long a, long b, Action<int, double> add)
        {
            var w = (long)step * 1000;
            for (var i = Math.Max(0, (a - from) / w); i < n && from + i * w < b; i++)
            {
                var part = Math.Min(b, from + (i + 1) * w) - Math.Max(a, from + i * w);
                if (part > 0) add((int)i, part);
            }
        }

        public void Add(long utc, long len, Func<Host, long?> v)
        {
            var i = At(utc + len / 2);
            if (i < 0) return;
            double V(Host h) => v(h) ?? 0;
            Awake[i] += V(Host.awake_ms); Asleep[i] += V(Host.asleep_ms);
            Both[i] += V(Host.both_cpu_mj) + V(Host.both_gpu_mj); BothCov[i] += V(Host.both_cov_ms);
            Cpu[i] += V(Host.cpu_mj); CpuCov[i] += V(Host.cpu_cov_ms);
            Gpu[i] += V(Host.gpu_mj); GpuCov[i] += V(Host.gpu_cov_ms);
            Rx[i] += V(Host.rx_b); Tx[i] += V(Host.tx_b); NetCov[i] += V(Host.net_cov_ms);
            RxPeak[i] = Math.Max(RxPeak[i], V(Host.rx_bps_max) / 1e6); TxPeak[i] = Math.Max(TxPeak[i], V(Host.tx_bps_max) / 1e6);
            if (v(Host.gpu_c10_ms) is { } c) { C[i] += c / 10.0; CCov[i] += V(Host.gpu_cov_ms); }
            if (v(Host.gpu_busy_ms) is { } gb) { GBusy[i] += gb; GBusyCov[i] += V(Host.gpu_cov_ms); }
            if (v(Host.ram_mib_ms) is { } rm) { Ram[i] += rm; RamCov[i] += V(Host.load_cov_ms); }
            if (v(Host.vram_mib_max) is { } vm) { Vram[i] = Math.Max(Vram[i], vm); VramCov[i] = 1; }
            if (v(Host.gpu_fan_pm_ms) is { } fp) { Fan[i] += fp / 10.0; FanCov[i] += V(Host.gpu_cov_ms); }
            Busy[i] += V(Host.cpu_busy_ms); LoadCov[i] += V(Host.load_cov_ms);
            Use[0][i] += V(Host.input_ms) + V(Host.present_ms); Use[1][i] += V(Host.noinput_ms); Use[2][i] += V(Host.locked_ms) + V(Host.nosession_ms);
            if (V(Host.both_cov_ms) > 0 && v(Host.cpu_mw_min) is { } cl && v(Host.gpu_mw_min) is { } gl) Band(i, (cl + gl) / 1000.0, (V(Host.cpu_mw_max) + V(Host.gpu_mw_max)) / 1000);
        }
    }

    public SeriesReply Series(SeriesRequest q, long nowUtc)
    {
        if (q.Count is < 1 or > MaxPoints || q.StepS is < 1 or > 30 * 86400) throw new ArgumentException("Intervalo fora do limite.");
        long w = q.StepS * 1000L, to = q.FromUtcMs + w * q.Count;
        var s = new SeriesReply(q.FromUtcMs, q.StepS, q.Count);
        var g = new Grid(q.FromUtcMs, q.StepS, q.Count);
        var boots = Boots();

        // Fundo: o que se sabe de cada trecho, antes das medidas
        var first = boots.Count > 0 ? boots[0].Start : nowUtc;
        for (var i = 0; i < q.Count; i++)
        {
            var t = q.FromUtcMs + i * w;
            s.Ground[i] = (byte)(t > nowUtc ? GroundKind.Future : t + w <= first ? GroundKind.Before : GroundKind.Off);
        }
        var since = CollectingSince();
        foreach (var b in boots)
        {
            var end = b.EndLo ?? nowUtc;
            if (b.Start > to || Math.Max(end, b.EndHi ?? 0) < q.FromUtcMs) continue;
            void Paint(long a, long z, GroundKind k) => g.Fill(a, z, (i, _) => s.Ground[i] = (byte)k);
            Paint(b.Start, end, b.Imported ? GroundKind.Before : GroundKind.Void);
            // Antes da primeira leitura não houve falha: o Lastro ainda não existia
            if (!b.Imported && b.Start < since) Paint(b.Start, Math.Min(end, since), GroundKind.Before);
            if (b.EndHi is { } hi && b.Kind is "unexpected" or "bugcheck") Paint(b.EndLo!.Value, b.EndHi.Value, GroundKind.Lost);
            else if (b.EndHi is { } hi2 && b.Kind == "unknown") Paint(b.EndLo!.Value, hi2, GroundKind.Before);
        }

        var nvme = Query("SELECT component_id FROM component WHERE kind='nvme' ORDER BY component_id LIMIT 1", r => r.GetInt64(0)).FirstOrDefault(-1);
        if (q.StepS < 60) FromRaw(g, boots, q.FromUtcMs, to, nowUtc);
        else
        {
            var hourly = q.StepS >= 7200 || q.StepS == 3600 && q.FromUtcMs % 3_600_000 == 0;
            var cols = string.Join(",", HostCols);
            var edge = hourly ? FreshFrom(to, nowUtc) : q.FromUtcMs;
            if (hourly) Query($"SELECT utc_hour*3600000,3600000,{cols} FROM host_hour WHERE utc_hour>=$0/3600000 AND utc_hour<$1/3600000", r => { g.Add(r.GetInt64(0), r.GetInt64(1), h => N(r, 2 + (int)h)); return 0; }, q.FromUtcMs, edge);
            Query($"SELECT utc_ms,len_ms,{cols} FROM host_min WHERE utc_ms>=$0 AND utc_ms<$1", r => { g.Add(r.GetInt64(0), r.GetInt64(1), h => N(r, 2 + (int)h)); return 0; }, hourly ? Math.Max(edge, q.FromUtcMs) : q.FromUtcMs - 60_000, to);
            if (to > nowUtc - TailMs) foreach (var m in Tail()) g.Add(m.UtcMs, m.LenMs, h => m[h]);
            var temp = hourly
                ? "SELECT utc_hour*3600000+1800000,c10_ms,c10_cov_ms FROM disk_hour WHERE utc_hour>=$0/3600000 AND utc_hour<=$1/3600000 AND component_id=$2 AND c10_cov_ms>0"
                : "SELECT m.utc_ms+m.len_ms/2,d.c10_ms,d.c10_cov_ms FROM host_min m JOIN disk_min d ON d.t0=m.t0 AND d.component_id=$2 WHERE m.utc_ms>=$0 AND m.utc_ms<$1 AND d.c10_cov_ms>0";
            var io = hourly
                ? "SELECT utc_hour*3600000+1800000,sum(rd_kib),sum(wr_kib),max(cov_ms) FROM disk_hour WHERE utc_hour>=$0/3600000 AND utc_hour<=$1/3600000 GROUP BY utc_hour"
                : "SELECT m.utc_ms+m.len_ms/2,sum(d.rd_kib),sum(d.wr_kib),max(d.cov_ms) FROM host_min m JOIN disk_min d ON d.t0=m.t0 WHERE m.utc_ms>=$0 AND m.utc_ms<$1 GROUP BY m.t0";
            Query(io, r => { if (g.At(r.GetInt64(0)) is >= 0 and var i) { g.Read[i] += (N(r, 1) ?? 0) * 1024.0; g.Write[i] += (N(r, 2) ?? 0) * 1024.0; g.DiskCov[i] += r.GetInt64(3); } return 0; }, q.FromUtcMs, to);
            Query(temp, r => { if (g.At(r.GetInt64(0)) is >= 0 and var i) { g.N[i] += r.GetInt64(1) / 10.0; g.NCov[i] += r.GetInt64(2); } return 0; }, q.FromUtcMs, to, nvme);
        }

        for (var i = 0; i < q.Count; i++)
        {
            float D(double[] a, double[] cov, double k) => cov[i] > 0 ? (float)(a[i] / cov[i] * k) : float.NaN;
            (s.SumW[i], s.CpuW[i], s.GpuW[i]) = (D(g.Both, g.BothCov, 1), D(g.Cpu, g.CpuCov, 1), D(g.Gpu, g.GpuCov, 1)); // mJ/ms = W
            (s.SumLo[i], s.SumHi[i]) = float.IsNaN(s.SumW[i]) ? (float.NaN, float.NaN) : ((float)g.Lo[i], (float)g.Hi[i]);
            (s.Rx[i], s.Tx[i]) = (D(g.Rx, g.NetCov, .008), D(g.Tx, g.NetCov, .008)); // B/ms para Mbit/s
            s.NetPart[i] = (float)Math.Min(1, g.NetCov[i] / (q.StepS * 1000.0));
            if (g.NetCov[i] > 0) (s.RxPeak[i], s.TxPeak[i]) = (Math.Max(s.Rx[i], (float)g.RxPeak[i]), Math.Max(s.Tx[i], (float)g.TxPeak[i]));
            (s.GpuC[i], s.NvmeC[i], s.CpuPct[i]) = (D(g.C, g.CCov, 1), D(g.N, g.NCov, 1), D(g.Busy, g.LoadCov, 100));
            (s.GpuPct[i], s.RamGb[i], s.VramGb[i], s.FanPct[i]) = (D(g.GBusy, g.GBusyCov, 100), D(g.Ram, g.RamCov, 1 / 1024.0), D(g.Vram, g.VramCov, 1 / 1024.0), D(g.Fan, g.FanCov, 1));
            (s.DiskReadMb[i], s.DiskWriteMb[i]) = (D(g.Read, g.DiskCov, .001), D(g.Write, g.DiskCov, .001)); // B/ms para MB/s
            if (g.Awake[i] + g.Asleep[i] > 0)
                s.Ground[i] = (byte)(g.CpuCov[i] + g.LoadCov[i] + g.NetCov[i] > 0 ? GroundKind.On : g.Asleep[i] > g.Awake[i] ? GroundKind.Off : GroundKind.Void);
            var (best, use) = (0.0, 0);
            for (var u = 0; u < 3; u++) if (g.Use[u][i] > best) (best, use) = (g.Use[u][i], u + 1);
            s.Use[i] = (byte)use;
        }
        return s;
    }

    private void FromRaw(Grid g, List<BootSpan> boots, long from, long to, long now)
    {
        foreach (var b in boots.Where(b => !b.Imported && b.Start < to && (b.EndLo ?? now) > from))
            lock (_readLock)
            {
                var offset = Offsets(_r, null, b.Id);
                // O ajuste do relógio pode mudar no meio: margem de 1 min, e cada linha usa o seu
                long lo = Math.Max(0, from - offset(0) - 90_000), hi = Math.Clamp(to - offset(0) + 90_000, 0, PcTime.MsMask);
                using var c = _r.CreateCommand();
                c.CommandText = $"SELECT {RawCols} FROM raw WHERE t BETWEEN $0 AND $1 ORDER BY t";
                c.Parameters.AddWithValue("$0", PcTime.Key(b.Id, Math.Min(lo, PcTime.MsMask))); c.Parameters.AddWithValue("$1", PcTime.Key(b.Id, hi));
                using var r = c.ExecuteReader();
                Sample? p = null, pg = null;
                long nvmeAt = 0;
                while (r.Read())
                {
                    var s = ReadRaw(r, offset);
                    var t = s.Clock.UtcMs;
                    if (p is not null && t - p.Clock.UtcMs > MinuteEngine.CadenceMs * 5 / 2) (pg, nvmeAt) = (null, 0); // nenhuma linha cruza um vazio
                    double? gw = null;
                    if (s.GpuMj is { } mj)
                    {
                        if (pg is not null && t - pg.Clock.UtcMs is > 0 and <= 25_000 and var dg && mj >= pg.GpuMj)
                        {
                            gw = (mj - pg.GpuMj!.Value) / (double)dg;
                            g.Fill(pg.Clock.UtcMs, t, (i, x) => { g.Gpu[i] += gw.Value * x; g.GpuCov[i] += x; if (s.GpuC is { } c10) { g.C[i] += c10 * x; g.CCov[i] += x; }
                                if (s.GpuUtil is { } gu) { g.GBusy[i] += gu / 100.0 * x; g.GBusyCov[i] += x; }
                                if (s.VramMib is { } vm) { g.Vram[i] = Math.Max(g.Vram[i], vm); g.VramCov[i] = 1; }
                                if (s.GpuFan is { } fn) { g.Fan[i] += fn * x; g.FanCov[i] += x; } });
                        }
                        pg = s;
                    }
                    if (s.Nvme0C is { } nc)
                    {
                        if (t - nvmeAt <= 75_000) g.Fill(nvmeAt, t, (i, x) => { g.N[i] += nc * x; g.NCov[i] += x; });
                        nvmeAt = t;
                    }
                    if (p is not null && t - p.Clock.UtcMs is > 0 and <= MinuteEngine.CadenceMs * 5 / 2 and var dt)
                    {
                        var a = p.Clock.UtcMs;
                        double? cw = s.CpuPwh is { } e && p.CpuPwh is { } e0 && e >= e0 ? (e - e0) * 3.6e-6 / dt : null;
                        double? rx = s.RxB - p.RxB, tx = s.TxB - p.TxB;
                        double? dr = s.DiskRdB - p.DiskRdB, dw = s.DiskWrB - p.DiskWrB;
                        double? busy = s.SysTotal100ns > p.SysTotal100ns ? 1 - (s.SysIdle100ns - p.SysIdle100ns) / (double)(s.SysTotal100ns - p.SysTotal100ns)! : null;
                        g.Fill(a, t, (i, x) =>
                        {
                            g.Awake[i] += x;
                            if (cw is { } cv) { g.Cpu[i] += cv * x; g.CpuCov[i] += x; if (gw is { } gv) g.Band(i, cv + gv, cv + gv); }
                            if (rx >= 0 && tx >= 0) { g.Rx[i] += rx.Value / dt * x; g.Tx[i] += tx.Value / dt * x; g.NetCov[i] += x; g.RxPeak[i] = Math.Max(g.RxPeak[i], rx.Value * .008 / dt); g.TxPeak[i] = Math.Max(g.TxPeak[i], tx.Value * .008 / dt); }
                            if (dr >= 0 && dw >= 0) { g.Read[i] += dr.Value / dt * x; g.Write[i] += dw.Value / dt * x; g.DiskCov[i] += x; }
                            if (s.RamMib is { } rm) { g.Ram[i] += rm * x; g.RamCov[i] += x; }
                            if (busy is { } bv) { g.Busy[i] += bv * x; g.LoadCov[i] += x; }
                            var u = s.State switch { UseState.Input or UseState.Present => 0, UseState.NoInput => 1, UseState.Locked or UseState.NoSession => 2, _ => -1 };
                            if (u >= 0) g.Use[u][i] += x;
                        });
                    }
                    p = s;
                }
            }
        for (var i = 0; i < g.Cpu.Length; i++)
            if (g.CpuCov[i] > 0 && g.GpuCov[i] > 0) { g.Both[i] = g.Cpu[i] / g.CpuCov[i] + g.Gpu[i] / g.GpuCov[i]; g.BothCov[i] = 1; }
    }

    public LiveReply Live(long nowUtc)
    {
        var boot = Query("SELECT max(boot_id) FROM boot", r => N(r, 0))[0] ?? 0;
        if (boot == 0) return new(nowUtc, null, null, null, null, null, null, null, null, (int)UseState.AgentLost, null);
        List<Sample> rows;
        lock (_readLock)
        {
            var offset = Offsets(_r, null, boot);
            using var c = _r.CreateCommand();
            c.CommandText = $"SELECT {RawCols} FROM raw WHERE t>=$0 ORDER BY t DESC LIMIT 8";
            c.Parameters.AddWithValue("$0", PcTime.Key(boot, 0));
            using var r = c.ExecuteReader();
            rows = [];
            while (r.Read()) rows.Add(ReadRaw(r, offset));
        }
        if (rows.Count < 2) return new(rows.Count > 0 ? rows[0].Clock.UtcMs : 0, null, null, null, null, null, null, null, null, (int)UseState.AgentLost, null);
        var (s, p) = (rows[0], rows[1]);
        double dt = s.Clock.InterruptMs - p.Clock.InterruptMs;
        var ok = dt <= 5000;
        double? Rate(long? a, long? b, double k) => ok && a >= b ? (a - b) * k / dt : null;
        var gpu = rows.FirstOrDefault(x => x.GpuMw is not null || x.GpuC is not null || x.GpuUtil is not null);
        double? cpu = ok && s.SysTotal100ns > p.SysTotal100ns ? 100 * (1 - (s.SysIdle100ns - p.SysIdle100ns) / (double)(s.SysTotal100ns - p.SysTotal100ns)!) : null;
        var app = s.FgAppId is { } id ? Query("SELECT name FROM app WHERE app_id=$0", r => r.GetString(0), id).FirstOrDefault() : null;
        return new(s.Clock.UtcMs, Rate(s.CpuPwh, p.CpuPwh, 3.6e-6), gpu?.GpuMw / 1000.0, gpu?.GpuC, Rate(s.RxB, p.RxB, .008), Rate(s.TxB, p.TxB, .008), cpu, gpu?.GpuUtil, s.RamMib, (int)s.State, app,
            gpu?.GpuFan, gpu?.GpuClkMhz, gpu?.VramMib, s.CommitMib, Rate(s.DiskRdB, p.DiskRdB, .001), Rate(s.DiskWrB, p.DiskWrB, .001), s.DiskBusyPm / 10.0, s.LinkMbps);
    }

    public SummaryReply Summary(RangeRequest q, long nowUtc)
    {
        var sum = new double[HostCols.Length];
        void Add(Func<Host, long?> v)
        {
            foreach (var h in HostColumns.All)
                if (v(h) is { } x) sum[(int)h] = HostColumns.Aggregate(h.ToString()) == "max" ? Math.Max(sum[(int)h], x) : sum[(int)h] + x;
        }
        // Período longo: as horas inteiras vêm prontas, e só as pontas saem dos minutos
        var (h0, h1) = Hours(q, nowUtc);
        void Minutes(long a, long b) { if (b > a) Query($"SELECT count(*),{Sums(HostCols)} FROM host_min WHERE utc_ms>=$0 AND utc_ms<$1", r => { if (r.GetInt64(0) > 0) Add(h => N(r, 1 + (int)h)); return 0; }, a, b); }
        if (h1 > h0)
        {
            Query($"SELECT count(*),{Sums(HostCols)} FROM host_hour WHERE utc_hour>=$0 AND utc_hour<$1", r => { if (r.GetInt64(0) > 0) Add(h => N(r, 1 + (int)h)); return 0; }, h0, h1);
            Minutes(q.FromUtcMs, h0 * 3_600_000);
            Minutes(h1 * 3_600_000, q.ToUtcMs);
        }
        else Minutes(q.FromUtcMs, q.ToUtcMs);
        if (q.ToUtcMs > nowUtc - TailMs) foreach (var m in Tail().Where(m => m.UtcMs >= q.FromUtcMs && m.UtcMs < q.ToUtcMs)) Add(h => m[h]);
        double S(Host h) => sum[(int)h];

        // Só a lacuna inteira dentro do período entra no total
        var bulk = Query("""
            SELECT d.source,d.amount,d.lower_bound FROM bulk_delta d JOIN boot b ON b.boot_id=d.t0>>36
            WHERE b.start_utc_ms+(d.t0&68719476735)>=$0 AND b.start_utc_ms+(d.t1&68719476735)<=$1
            """, r => (Source: r.GetString(0), Amount: r.GetInt64(1), Lower: r.GetInt64(2) == 1), q.FromUtcMs, q.ToUtcMs);
        double B(string source) => bulk.Where(b => b.Source == source).Sum(b => (double)b.Amount);
        var nvme = h1 > h0 ? Query("SELECT max(d.c10_max) FROM disk_hour d JOIN component c ON c.component_id=d.component_id AND c.kind='nvme' WHERE d.utc_hour>=$0/3600000 AND d.utc_hour<=$1/3600000", r => N(r, 0), q.FromUtcMs, q.ToUtcMs)[0]
            : Query("SELECT max(d.c10_max) FROM host_min m JOIN disk_min d ON d.t0=m.t0 JOIN component c ON c.component_id=d.component_id AND c.kind='nvme' WHERE m.utc_ms>=$0 AND m.utc_ms<$1", r => N(r, 0), q.FromUtcMs, q.ToUtcMs)[0];
        var awake = S(Host.awake_ms);
        return new((long)awake, (long)S(Host.input_ms), (long)S(Host.present_ms), (long)(S(Host.noinput_ms) + S(Host.locked_ms) + S(Host.nosession_ms)), (long)S(Host.agentlost_ms), (long)S(Host.asleep_ms),
            (S(Host.cpu_mj) + B("cpu")) / MjPerKwh, (S(Host.gpu_mj) + B("gpu")) / MjPerKwh, (B("cpu") + B("gpu")) / MjPerKwh, bulk.Any(b => b.Lower),
            S(Host.away_both_mj) / MjPerKwh, awake > 0 ? Math.Min(1, S(Host.load_cov_ms) / awake) : 0, (long)Math.Max(0, awake - S(Host.load_cov_ms)),
            (long)(S(Host.rx_b) + B("rx")), (long)(S(Host.tx_b) + B("tx")), S(Host.gpu_c10_max) > 0 ? S(Host.gpu_c10_max) / 10 : null, nvme / 10.0,
            S(Host.both_cov_ms) > 0 ? (S(Host.both_cpu_mj) + S(Host.both_gpu_mj)) / S(Host.both_cov_ms) : null,
            Div(S(Host.cpu_busy_ms), S(Host.load_cov_ms), 100), Top(Host.cpu_busy_pm_max, 10), Div(S(Host.gpu_busy_ms), S(Host.gpu_cov_ms), 100), Top(Host.gpu_busy_pm_max, 10), Top(Host.cpu_mw_max, 1000), Top(Host.gpu_mw_max, 1000),
            Div(S(Host.ram_mib_ms), S(Host.load_cov_ms)), Top(Host.ram_mib_max, 1), Top(Host.commit_mib_max, 1), Top(Host.vram_mib_max, 1), Div(S(Host.gpu_fan_pm_ms), S(Host.gpu_cov_ms), .1),
            S(Host.gpu_thr_power_ms) == 0 && Query("SELECT 1 FROM host_min WHERE utc_ms>=$0 AND utc_ms<$1 AND gpu_cov_ms>0 AND gpu_thr_power_ms IS NULL LIMIT 1", _ => 1, q.FromUtcMs, q.ToUtcMs).Count > 0 ? null : (long)S(Host.gpu_thr_power_ms), (long)S(Host.gpu_thr_thermal_ms), Top(Host.rx_bps_max, 1e6), Top(Host.tx_bps_max, 1e6), GameMs(q), (long)(B("rx") + B("tx")));
        double? Top(Host h, double k) => S(h) > 0 ? S(h) / k : null;
    }

    /// <summary>As horas mais novas podem ainda não estar refeitas: de onde em diante valem os minutos.</summary>
    private static long FreshFrom(long to, long now) => Math.Min(to, now - 2 * 3_600_000) / 3_600_000 * 3_600_000;

    /// <returns>Horas inteiras prontas dentro do período, ou um intervalo vazio se ele é curto.</returns>
    private static (long From, long To) Hours(RangeRequest q, long now) =>
        q.ToUtcMs - q.FromUtcMs <= 3 * 86_400_000L ? (0, 0) : ((q.FromUtcMs + 3_599_999) / 3_600_000, FreshFrom(q.ToUtcMs, now) / 3_600_000);

    private long GameMs(RangeRequest q) => Apps(q).Where(a => a.Kind == "game").Sum(a => a.FgMs);

    public AppRow[] Apps(RangeRequest q)
    {
        var minute = q.ToUtcMs - q.FromUtcMs <= 2 * 86_400_000L;
        const string Cols = "sum(d.fg_ms),sum(d.cpu_ms),sum(d.gpu_ms),sum(d.io_rd_kib),sum(d.io_wr_kib),sum(d.run_ms),max(d.ram_mib_max)";
        var sql = minute
            ? $"SELECT a.app_id,a.name,a.kind,{Cols} FROM host_min m JOIN app_min d ON d.t0=m.t0 JOIN app a ON a.app_id=d.app_id WHERE m.utc_ms>=$0 AND m.utc_ms<$1 GROUP BY a.app_id"
            : $"SELECT a.app_id,a.name,a.kind,{Cols} FROM app_hour d JOIN app a ON a.app_id=d.app_id WHERE d.utc_hour>=$0/3600000 AND d.utc_hour<$1/3600000 GROUP BY a.app_id";
        return [.. Query(sql, r => new AppRow(r.GetInt64(0), r.GetString(1), r.GetString(2), N(r, 3) ?? 0, N(r, 4), N(r, 5), N(r, 6), N(r, 7), N(r, 8), N(r, 9)), q.FromUtcMs, q.ToUtcMs).OrderByDescending(a => a.CpuMs ?? 0)];
    }

    public EventRow[] Events(RangeRequest q)
    {
        // A queda aparece uma vez, no instante do último sinal. Os dois avisos que o Windows escreve na partida seguinte são a fonte dela
        var l = Query("SELECT event_id,utc_ms,kind,severity,fields,imported FROM event WHERE utc_ms>=$0 AND utc_ms<$1 AND kind NOT IN('boot_after_crash','dirty_stop') ORDER BY utc_ms DESC LIMIT 2000", r =>
        {
            var (title, detail) = EventCatalog.Describe(r.GetString(2), JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(4))!);
            return new EventRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt32(3), title, detail, r.GetInt64(5) == 1, null);
        }, q.FromUtcMs, q.ToUtcMs);
        l.AddRange(Query("SELECT i.incident_id,i.utc_lo,i.kind,i.answer,b.imported FROM incident i LEFT JOIN boot b ON b.boot_id=i.dead_boot_id WHERE i.utc_lo>=$0 AND i.utc_lo<$1", r =>
            new EventRow(-r.GetInt64(0), r.GetInt64(1), "crash", 2, r.GetString(2) == "bugcheck" ? "Tela azul" : "Desligamento inesperado",
                r.IsDBNull(3) ? "O Windows não registrou a causa" : "Você viu: " + AnswerText(r.GetString(3)), N(r, 4) == 1, r.GetInt64(0)), q.FromUtcMs, q.ToUtcMs));
        // Rajadas do mesmo evento (o driver de vídeo reinicia três vezes em 5 s, a mesma atualização se instala cinco vezes) viram uma linha
        return [.. EventCatalog.Collapse(l.OrderByDescending(e => e.UtcMs).ToList(), e => (e.Kind, e.Title, e.Detail, e.UtcMs),
            (e, n, first) => e with { Count = n, FirstUtcMs = first, Title = $"{e.Title} ({n} vezes)" })];
    }

    public static string AnswerText(string a) => a switch { "went_black" => "apagou de vez", "froze" => "travou e foi desligado", "outage" => "faltou luz", _ => "não sei" };

    public ChangeRow[] Changes(RangeRequest q) => [.. Query("SELECT utc_lo,utc_hi,component,old,new,imported FROM change WHERE utc_hi>=$0 AND utc_lo<$1 ORDER BY utc_hi DESC LIMIT 1000",
        r => new ChangeRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5) == 1), q.FromUtcMs, q.ToUtcMs)];

    public long? PendingIncident(long nowUtc) =>
        Query("SELECT incident_id FROM incident WHERE answer IS NULL AND utc_hi>$0 ORDER BY utc_hi DESC LIMIT 1", r => N(r, 0), nowUtc - 7 * 86_400_000L).FirstOrDefault();

    public IncidentReply? Incident(long id)
    {
        var i = Query("SELECT incident_id,utc_lo,utc_hi,kind,answer,dead_boot_id FROM incident WHERE incident_id=$0",
            r => (Id: r.GetInt64(0), Lo: r.GetInt64(1), Hi: r.GetInt64(2), Kind: r.GetString(3), Answer: r.IsDBNull(4) ? null : r.GetString(4), Boot: N(r, 5)), id).Cast<(long Id, long Lo, long Hi, string Kind, string? Answer, long? Boot)?>().FirstOrDefault();
        if (i is not { } x) return null;
        var rows = new List<Sample>();
        if (x.Boot is { } boot)
            lock (_readLock)
            {
                using var c = _r.CreateCommand();
                c.CommandText = $"SELECT {RawCols} FROM raw WHERE t BETWEEN (SELECT max(t) FROM raw WHERE t BETWEEN $0 AND $1)-600000 AND $1 ORDER BY t";
                c.Parameters.AddWithValue("$0", PcTime.Key(boot, 0)); c.Parameters.AddWithValue("$1", PcTime.Key(boot, PcTime.MsMask));
                using var r = c.ExecuteReader();
                while (r.Read()) rows.Add(ReadRaw(r, _ => 0));
            }
        if (rows.Count < 2) return new(x.Id, x.Lo, x.Hi, x.Kind, x.Answer, false, [], []);

        var last = rows[^1].Clock.InterruptMs;
        var ranges = new[] { 30_000, 120_000, 600_000 };
        double?[] Each(Func<IReadOnlyList<Sample>, double?> f) => [.. ranges.Select(ms => f([.. rows.Where(r => r.Clock.InterruptMs >= last - ms)]))];
        static double? Counter(IReadOnlyList<Sample> l, Func<Sample, long?> v, double k)
        {
            var a = l.FirstOrDefault(s => v(s) is not null); var b = l.LastOrDefault(s => v(s) is not null);
            return a is null || b is null || b.Clock.InterruptMs <= a.Clock.InterruptMs || v(b) < v(a) ? null : (v(b) - v(a)) * k / (b.Clock.InterruptMs - a.Clock.InterruptMs);
        }
        static double? Mean(IReadOnlyList<Sample> l, Func<Sample, long?> v) => l.Select(s => (double?)v(s)).Average();
        IncidentRow Row(string name, string unit, double?[] v) => new(name, unit, v[0], v[1], v[2]);
        IncidentRow[] table =
        [
            Row("CPU", "W", Each(l => Counter(l, s => s.CpuPwh, 3.6e-6))), Row("GPU", "W", Each(l => Counter(l, s => s.GpuMj, 1))),
            Row("Temperatura da GPU", "°C", Each(l => Mean(l, s => s.GpuC))), Row("Temperatura do NVMe", "°C", Each(l => Mean(l, s => s.Nvme0C))),
            Row("Memória em uso", "GB", [.. Each(l => Mean(l, s => s.RamMib)).Select(v => v / 1024)]), Row("Recebido", "Mbit/s", Each(l => Counter(l, s => s.RxB, .008))),
        ];
        var use = new Dictionary<long, (long Cpu, long? Gpu, long Rd, long Wr)>();
        ReadTicks(PcTime.Key(x.Boot!.Value, Math.Max(0, last - 120_000)) - 1, PcTime.Key(x.Boot.Value, last), TickKinds.Apps, k =>
        {
            foreach (var u in ((AppTicks)k).Apps) { var v = use.GetValueOrDefault(u.AppId); use[u.AppId] = (v.Cpu + u.CpuMs, u.GpuMs is { } g ? (v.Gpu ?? 0) + g : v.Gpu, v.Rd + u.ReadKib, v.Wr + u.WriteKib); }
        });
        var names = AppNames();
        var apps = use.Where(u => names.ContainsKey(u.Key)).OrderByDescending(u => u.Value.Cpu).Take(12).Select(u => new AppRow(u.Key, names[u.Key].Name, names[u.Key].Kind, 0, u.Value.Cpu, u.Value.Gpu, u.Value.Rd, u.Value.Wr));
        return new(x.Id, x.Lo, x.Hi, x.Kind, x.Answer, true, table, [.. apps]);
    }
}
