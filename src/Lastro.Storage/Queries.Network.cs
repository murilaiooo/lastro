using Lastro.Contracts;
using Lastro.Core;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage;

/// <summary>Consultas da tela Rede. O mesmo intervalo serve aos números, à lista e ao gráfico.</summary>
public sealed partial class Store
{
    /// <summary>Até aqui os totais saem do detalhe de 2 s e dos trechos de 10 s. Acima, dos minutos.</summary>
    private const long FineMs = 3 * 3_600_000L;

    public long RawSince()
    {
        // O entorno de uma queda antiga fica guardado para sempre: ele não quer dizer que o resto também ficou
        var t = Query("SELECT t FROM raw x WHERE NOT EXISTS(SELECT 1 FROM keep_range k WHERE x.t BETWEEN k.t0 AND k.t1) ORDER BY t LIMIT 1", r => N(r, 0)).FirstOrDefault();
        return t is { } k ? UtcOf(k) : long.MaxValue / 2;
    }

    private long UtcOf(long key)
    {
        var (boot, ms) = PcTime.Split(key);
        lock (_readLock) return ms + Offsets(_r, null, boot)(ms);
    }

    /// <summary>Chaves do tempo do PC que cobrem um trecho da hora civil, uma faixa por partida.</summary>
    private List<(long From, long To, Func<long, long> Offset)> Keys(long from, long to, long now)
    {
        var l = new List<(long, long, Func<long, long>)>();
        foreach (var b in Boots().Where(b => !b.Imported && b.Start < to && (b.EndLo ?? now) > from - 60_000))
        {
            Func<long, long> offset;
            lock (_readLock) offset = Offsets(_r, null, b.Id);
            // O ajuste depende do instante: aproxima com o primeiro e acerta com o dele
            long Ms(long utc) { var x = Math.Max(0, utc - offset(0)); return Math.Clamp(utc - offset(x), 0, PcTime.MsMask); }
            long a = Ms(from), z = Ms(to);
            if (z > a) l.Add((PcTime.Key(b.Id, a), PcTime.Key(b.Id, z), offset));
        }
        return l;
    }

    /// <summary>De onde sai cada parte do período: horas prontas, minutos fechados e, no fim, os trechos de 10 s que ainda não viraram minuto.</summary>
    private sealed record NetPlan(long HourFrom, long HourTo, long MinuteFrom, long MinuteTo, List<(long From, long To, Func<long, long> Offset)> Ticks)
    {
        public int ResolutionS => HourTo > HourFrom ? 3600 : MinuteTo > MinuteFrom ? 60 : 10;
    }

    private NetPlan Plan(long from, long to, long now, bool fine, bool coarse)
    {
        if (fine) return new(0, 0, 0, 0, Keys(from, to, now));
        var firstMin = Query("SELECT utc_ms FROM host_min WHERE t0=(SELECT min(t0) FROM net_min)", r => N(r, 0)).FirstOrDefault();
        var hours = (0L, 0L);
        if (coarse || firstMin is not { } f || from < f)
        {
            // Os minutos por aplicativo têm prazo: o que é mais velho que eles só existe em horas
            var edge = FreshFrom(to, now);
            // Sem hora anterior ao primeiro minuto, nada venceu: ali é só o começo da leitura, e os minutos dizem quando foi
            if (!coarse && firstMin is { } g) edge = Query("SELECT 1 FROM net_hour WHERE utc_hour<$0 LIMIT 1", _ => 1, g / 3_600_000).Count == 0 ? 0 : Math.Min(edge, (g + 3_599_999) / 3_600_000 * 3_600_000);
            if (edge > from) hours = ((from + 1_800_000) / 3_600_000, edge / 3_600_000);
        }
        var a = hours.Item2 > hours.Item1 ? hours.Item2 * 3_600_000 : from;
        var last = Query("SELECT t0+len_ms FROM host_min ORDER BY t0 DESC LIMIT 1", r => N(r, 0)).FirstOrDefault() ?? 0;
        // Depois do último minuto fechado
        var ticks = to > now - TailMs ? Keys(Math.Max(a, now - TailMs), to, now).Select(k => (Math.Max(k.From, last), k.To, k.Offset)).Where(k => k.Item2 > k.Item1).ToList() : [];
        return new(hours.Item1, hours.Item2, a, to, ticks);
    }

    private bool HasFine(long from, long to) => to - from <= FineMs && from >= RawSince() - 2000;

    /// <summary>Várias consultas sobre o mesmo instante do banco: um minuto que fecha no meio não entra duas vezes.</summary>
    private T Steady<T>(Func<T> read)
    {
        lock (_readLock)
        {
            void Do(string sql) { using var c = _r.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
            Do("BEGIN");
            try { return read(); } finally { Do("COMMIT"); }
        }
    }

    public NetAppsReply NetApps(RangeRequest q, long now) => Steady(() => NetAppsNow(q, now));
    private NetAppsReply NetAppsNow(RangeRequest q, long now)
    {
        var fine = HasFine(q.FromUtcMs, q.ToUtcMs);
        var p = Plan(q.FromUtcMs, q.ToUtcMs, now, fine, q.ToUtcMs - q.FromUtcMs > 2 * 86_400_000L);
        var s = new long[8];
        var apps = new Dictionary<long, (long Rx, long Tx)>();
        int Sum(SqliteDataReader r) { if (!r.IsDBNull(0)) for (var i = 0; i < 8; i++) s[i] += r.GetInt64(i); return 0; }
        int App(SqliteDataReader r) { var v = apps.GetValueOrDefault(r.GetInt64(0)); apps[r.GetInt64(0)] = (v.Rx + (N(r, 1) ?? 0), v.Tx + (N(r, 2) ?? 0)); return 0; }
        const string Bytes = "sum(d.rx_b),sum(d.tx_b)";
        if (p.HourTo > p.HourFrom)
        {
            Query($"SELECT {NetSums} FROM net_hour WHERE utc_hour>=$0 AND utc_hour<$1", Sum, p.HourFrom, p.HourTo);
            Query($"SELECT d.app_id,{Bytes} FROM app_hour d WHERE d.utc_hour>=$0 AND d.utc_hour<$1 AND d.rx_b IS NOT NULL GROUP BY d.app_id", App, p.HourFrom, p.HourTo);
        }
        if (p.MinuteTo > p.MinuteFrom)
        {
            Query($"SELECT {string.Join(",", NetCols.Split(',').Select(c => $"sum(n.{c})"))} FROM host_min m JOIN net_min n ON n.t0=m.t0 WHERE m.utc_ms>=$0 AND m.utc_ms<$1", Sum, p.MinuteFrom, p.MinuteTo);
            Query($"SELECT d.app_id,{Bytes} FROM host_min m JOIN app_min d ON d.t0=m.t0 WHERE m.utc_ms>=$0 AND m.utc_ms<$1 AND d.rx_b IS NOT NULL GROUP BY d.app_id", App, p.MinuteFrom, p.MinuteTo);
        }
        foreach (var (a, b, _) in p.Ticks)
        {
            // O trecho leva o nome do fim: entra quando o meio dele está no intervalo. Depois de um minuto fechado, o limite é o fim do minuto
            var lo = p.MinuteTo > p.MinuteFrom ? a : a + 5000;
            ReadTicks(lo, b + 5000, TickKinds.Net, k =>
            {
                var n = (NetTick)k;
                for (var i = 0; i < 8; i++) s[i] += n.V[i];
                foreach (var x in n.Apps) { var v = apps.GetValueOrDefault(x.AppId); apps[x.AppId] = (v.Rx + x.RxB, v.Tx + x.TxB); }
            });
        }
        var names = AppNames();
        NetAppRow[] rows = [.. apps.Where(a => a.Value.Rx + a.Value.Tx > 0 && names.ContainsKey(a.Key)).Select(a => new NetAppRow(a.Key, names[a.Key].Name, names[a.Key].Kind, a.Value.Rx, a.Value.Tx)).OrderByDescending(a => a.Total)];
        return new(rows, s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7], NetSince(), p.ResolutionS, fine ? Totals(q.FromUtcMs, q.ToUtcMs, now) : null);
    }

    private Dictionary<long, (long Id, string Name, string Kind)> AppNames() => Query("SELECT app_id,name,kind FROM app", r => (Id: r.GetInt64(0), Name: r.GetString(1), Kind: r.GetString(2))).ToDictionary(a => a.Id);

    private long? NetSince()
    {
        long?[] l =
        [
            Query("SELECT min(utc_hour)*3600000 FROM net_hour", r => N(r, 0))[0],
            Query("SELECT utc_ms FROM host_min WHERE t0=(SELECT min(t0) FROM net_min)", r => N(r, 0)).FirstOrDefault(),
            null,
        ];
        // Só nos primeiros minutos, antes de existir minuto fechado
        if (l[0] is null && l[1] is null && Query("SELECT max(t) FROM raw", r => N(r, 0))[0] is { } end)
        {
            long? t = null;
            ReadTicks(end - 1_200_000, end, TickKinds.Net, k => { if (k.T < (t ?? long.MaxValue)) t = k.T; });
            l[2] = t is { } x ? UtcOf(x) - 10_000 : null;
        }
        // A hora só diz em que hora começou: o minuto, quando ainda existe, é mais exato
        return l[1] is { } m && (l[0] is not { } h || m - h < 3_600_000) ? m : l[0] ?? l[2];
    }

    /// <summary>Bytes das placas físicas num trecho curto, do detalhe de 2 s, cortados nas bordas.</summary>
    private NetTotals Totals(long from, long to, long now)
    {
        double rx = 0, tx = 0, topRx = 0, topTx = 0; long cov = 0, atRx = 0, atTx = 0;
        foreach (var (a, b, offset) in Keys(from, to, now))
        {
            (long T, long Rx, long Tx)? p = null;
            foreach (var x in Query("SELECT t,rx_b,tx_b FROM raw WHERE t>=$0 AND t<=$1 ORDER BY t", r => (T: r.GetInt64(0), Rx: N(r, 1), Tx: N(r, 2)), a - Math.Min(6000, a & PcTime.MsMask), b + 6000))
            {
                if (x.Rx is not { } r1 || x.Tx is not { } t1) { p = null; continue; }
                if (p is { } o && x.T - o.T is > 0 and <= MinuteEngine.CadenceMs * 5 / 2 and var dt && r1 >= o.Rx && t1 >= o.Tx)
                {
                    var z = (x.T & PcTime.MsMask) + offset(x.T & PcTime.MsMask);
                    var part = Math.Min(to, z) - Math.Max(from, z - dt);
                    if (part > 0)
                    {
                        double dr = r1 - o.Rx, ds = t1 - o.Tx;
                        (rx, tx, cov) = (rx + dr * part / dt, tx + ds * part / dt, cov + part);
                        if (dr * .008 / dt > topRx) (topRx, atRx) = (dr * .008 / dt, z);
                        if (ds * .008 / dt > topTx) (topTx, atTx) = (ds * .008 / dt, z);
                    }
                }
                p = (x.T, r1, t1);
            }
        }
        return new((long)Math.Round(rx), (long)Math.Round(tx), topRx, topTx, atRx, atTx, cov);
    }

    /// <summary>Um aplicativo ao longo do período, na mesma grade do gráfico da placa.</summary>
    public NetSeriesReply NetSeries(NetSeriesRequest q, long now) => Steady(() => NetSeriesNow(q, now));
    private NetSeriesReply NetSeriesNow(NetSeriesRequest q, long now)
    {
        if (q.Count is < 1 or > MaxPoints || q.StepS is < 1 or > 30 * 86400) throw new ArgumentException("Intervalo fora do limite.");
        long w = q.StepS * 1000L, to = q.FromUtcMs + w * q.Count;
        var g = new Grid(q.FromUtcMs, q.StepS, q.Count);
        var fine = q.StepS < 60;
        var p = Plan(q.FromUtcMs, to, now, fine, q.StepS >= 7200 || q.StepS == 3600 && q.FromUtcMs % 3_600_000 == 0);
        // Com a leitura de pé e sem linha do programa, ele não usou a rede: zero medido
        void Put(long a, long len, long cov, long? rx, long? tx)
        {
            if (cov <= 0 || len <= 0) return;
            g.Fill(a, a + len, (i, x) => { g.Rx[i] += (rx ?? 0) * x / len; g.Tx[i] += (tx ?? 0) * x / len; g.NetCov[i] += cov * x / len; });
        }
        if (p.HourTo > p.HourFrom)
            Query("SELECT n.utc_hour*3600000,n.cov_ms+n.lost_ms,d.rx_b,d.tx_b FROM net_hour n LEFT JOIN app_hour d ON d.utc_hour=n.utc_hour AND d.app_id=$2 WHERE n.utc_hour>=$0 AND n.utc_hour<$1",
                r => { Put(r.GetInt64(0), 3_600_000, r.GetInt64(1), N(r, 2), N(r, 3)); return 0; }, p.HourFrom, p.HourTo, q.AppId);
        if (p.MinuteTo > p.MinuteFrom)
            Query("SELECT m.utc_ms,m.len_ms,n.cov_ms+n.lost_ms,d.rx_b,d.tx_b FROM host_min m JOIN net_min n ON n.t0=m.t0 LEFT JOIN app_min d ON d.t0=m.t0 AND d.app_id=$2 WHERE m.utc_ms>=$0 AND m.utc_ms<$1",
                r => { Put(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), N(r, 3), N(r, 4)); return 0; }, p.MinuteFrom, p.MinuteTo, q.AppId);
        foreach (var (a, b, offset) in p.Ticks)
        {
            var slots = new SortedDictionary<long, (long Cov, long Rx, long Tx)>();
            ReadTicks(a, b + 10_000, TickKinds.Net, k =>
            {
                var n = (NetTick)k; var v = slots.GetValueOrDefault(k.T);
                foreach (var x in n.Apps) if (x.AppId == q.AppId) (v.Rx, v.Tx) = (v.Rx + x.RxB, v.Tx + x.TxB);
                slots[k.T] = (v.Cov + n.V[0] + n.V[1], v.Rx, v.Tx);
            });
            foreach (var (t, v) in slots) { var ms = t & PcTime.MsMask; Put(ms + offset(ms) - 10_000, 10_000, v.Cov, v.Rx, v.Tx); }
        }
        float? V(double[] x, int i) => g.NetCov[i] > 0 ? (float)(x[i] / g.NetCov[i] * .008) : null;
        return new(p.ResolutionS, [.. Enumerable.Range(0, q.Count).Select(i => V(g.Rx, i))], [.. Enumerable.Range(0, q.Count).Select(i => V(g.Tx, i))]);
    }
}
