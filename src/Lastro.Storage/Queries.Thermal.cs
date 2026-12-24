using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core;
using Lastro.Core.Thermal;

namespace Lastro.Storage;

/// <summary>Consultas térmicas. Cada ponto do gráfico leva mínimo, máximo, média e quanto foi lido: juntar pontos não esconde um pico.</summary>
public sealed partial class Store
{
    private static readonly int[] Span = [0, 60_000, 3_600_000, 86_400_000];
    private readonly Dictionary<int, (long[] Ids, int Cadence)> _groupIds = [];

    /// <summary>Trecho com dados: um bloco do banco, ou o que ainda está na memória.</summary>
    private sealed record Piece(int Tier, int Revision, long T0, long T1, long BlockId, (long T, Roll?[] R)[]? Open = null, (long T, long?[] Values)[]? Frames = null);

    private (long[] Ids, int Cadence) GroupIds(int revision)
    {
        lock (_readLock)
        {
            if (_groupIds.TryGetValue(revision, out var g)) return g;
            try
            {
                var r = Query("SELECT sensors,cadence_ms FROM thermal_group WHERE revision=$0", x => (SensorsOf(x.GetFieldValue<byte[]>(0)), x.GetInt32(1)), revision);
                return r.Count == 0 ? ([], 5000) : _groupIds[revision] = r[0];
            }
            catch (InvalidDataException) { return ([], 5000); }
        }
    }

    private (List<Piece> Pieces, long Boot) OpenPieces()
    {
        var l = new List<Piece>();
        lock (_openLock)
        {
            foreach (var g in _groups)
            {
                void Add(int tier, List<(long T, Roll?[] R)> rows)
                {
                    if (rows.Count > 0) l.Add(new(tier, g.Revision, rows[0].T, rows[^1].T + (tier == 1 ? 59_999 : 0), 0, [.. rows]));
                }
                Add(2, g.Hours);
                Add(1, g.Minutes);
                if (g.T.Count > 0)
                    l.Add(new(0, g.Revision, g.T[0] & PcTime.MsMask, g.T[^1] & PcTime.MsMask, 0,
                        Frames: [.. g.T.Select((t, k) => (t & PcTime.MsMask, g.Rows[k].V))]));
            }
            return (l, _thermalBoot);
        }
    }

    private static int FirstOverlap(List<(long A, long B)> ranges, long start)
    {
        var low = 0;
        var high = ranges.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (ranges[mid].B < start) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    private static List<(long A, long B)> Union(IEnumerable<(long A, long B)> old, IEnumerable<(long A, long B)> added)
    {
        var result = new List<(long A, long B)>();
        foreach (var (a, b) in old.Concat(added).OrderBy(x => x.A))
        {
            if (result.Count > 0 && a <= result[^1].B) result[^1] = (result[^1].A, Math.Max(result[^1].B, b));
            else result.Add((a, b));
        }
        return result;
    }

    /// <summary>
    /// Passa por cada linha do período uma vez só. Começa pela camada certa para o passo. O que ela já não tem vem de um resumo maior; o que ela ainda não tem, do detalhe.
    /// </summary>
    /// <param name="row">Sensor, começo em hora civil, duração e valores.</param>
    /// <returns>Duração da linha mais grossa que entrou, em segundos.</returns>
    private int Visit(IReadOnlyCollection<long> ids, long from, long to, int want, long now, Action<long, long, int, Roll> row)
    {
        var coarse = 0;
        int[] order = [.. Enumerable.Range(want, 4 - want), .. Enumerable.Range(0, want).Reverse()];
        var (open, openBoot) = OpenPieces();
        foreach (var (a, b, offset) in Keys(from, to, now))
        {
            var boot = PcTime.Split(a).BootId;
            var seen = new Dictionary<int, List<(long A, long B)>>();
            var columns = new Dictionary<int, ((long Id, int At)[] Columns, int Sensors, int Cadence)>();
            foreach (var tier in order)
            {
                var pieces = Query("SELECT revision,t0,t1,block_id FROM thermal_block WHERE tier=$0 AND t0>=$1 AND t0<=$2 AND t1>=$3 ORDER BY t0", r => new Piece(tier, r.GetInt32(0), r.GetInt64(1) & PcTime.MsMask, r.GetInt64(2) & PcTime.MsMask, r.GetInt64(3), null),
                    tier, Math.Max(PcTime.Key(boot, 0), a - 90_000_000), b, a);
                if (boot == openBoot) pieces.AddRange(open.Where(p => p.Tier == tier && p.T1 >= (a & PcTime.MsMask) && p.T0 <= (b & PcTime.MsMask)));
                var added = new List<(int Rev, long A, long B)>();
                foreach (var p in pieces)
                {
                    if (!columns.TryGetValue(p.Revision, out var group))
                    {
                        var (gids, sampleCadence) = GroupIds(p.Revision);
                        var mapped = ids.Select(id => (Id: id, At: Array.IndexOf(gids, id))).Where(x => x.At >= 0).ToArray();
                        columns[p.Revision] = group = (mapped, gids.Length, sampleCadence);
                    }
                    var (cols, sensors, cadence) = group;
                    if (cols.Length == 0) continue;
                    if (!seen.TryGetValue(p.Revision, out var done)) seen[p.Revision] = done = [];
                    var first = FirstOverlap(done, p.T0);
                    if (first < done.Count && done[first].A <= p.T0 && done[first].B >= p.T1) continue;
                    var span = tier == 0 ? cadence : Span[tier];
                    var selected = cols.Select(c => c.At).ToArray();
                    var rows = p.Open is { } summaries ? summaries.Select(r => (r.T, selected.Select(i => r.R[i]).ToArray()))
                        : p.Frames is { } frames ? frames.Select(r => (r.T, selected.Select(i => Point(r.Values[i], cadence)).ToArray()))
                        : Load(p, sensors, selected, cadence, boot);
                    if (rows is null) continue; // saiu na limpeza agora mesmo, ou está danificado: fica ausente
                    foreach (var (t, r) in rows)
                    {
                        var start = tier == 0 ? t - span : t;
                        // Mais grosso que o já visto: qualquer encontro é repetição. Mais fino: vale o começo da linha
                        var at = FirstOverlap(done, t);
                        if (at < done.Count && done[at].A <= (tier > want ? t + span - 1 : t)) continue;
                        var utc = start + offset(t);
                        if (utc + span <= from || utc >= to) continue;
                        coarse = Math.Max(coarse, span / 1000);
                        for (var i = 0; i < cols.Length; i++) if (r[i] is { } x) row(cols[i].Id, utc, span, x);
                    }
                    added.Add((p.Revision, p.T0, p.T1));
                }
                foreach (var group in added.GroupBy(x => x.Rev)) seen[group.Key] = Union(seen[group.Key], group.Select(x => (x.A, x.B)));
            }
        }
        return coarse;
    }

    private static Roll? Point(long? read, int cadence) => read is { } v ? new(v, v, v, v, v, cadence, 1, 0, 0, 0) : null;

    private List<(long T, Roll?[] R)>? Load(Piece piece, int sensors, int[] selected, int cadence, long boot)
    {
        if (Query("SELECT body FROM thermal_block WHERE block_id=$0", r => r.GetFieldValue<byte[]>(0), piece.BlockId) is not [var body]) return null;
        try
        {
            var want = selected.ToHashSet();
            var b = DecodeThermal(body, piece.Tier, piece.Revision, sensors, boot, c => want.Contains(piece.Tier == 0 ? c : c / Roll.Fields));
            if ((b.T[0] & PcTime.MsMask) != piece.T0 || (b.T[^1] & PcTime.MsMask) > piece.T1) return null;
            var l = new List<(long, Roll?[])>(b.T.Length);
            for (var k = 0; k < b.T.Length; k++)
            {
                var r = new Roll?[selected.Length];
                for (var i = 0; i < r.Length; i++)
                    r[i] = piece.Tier == 0 ? Point(b.Cols[selected[i]][k], cadence) : UnpackRoll(b, selected[i], k);
                l.Add((b.T[k] & PcTime.MsMask, r));
            }
            return l;
        }
        catch (InvalidDataException) { return null; }
    }

    private Dictionary<long, SensorKind> Kinds() => Query("SELECT sensor_id,kind FROM thermal_sensor", r => (r.GetInt64(0), (SensorKind)r.GetInt32(1))).ToDictionary(x => x.Item1, x => x.Item2);

    public ThermalSeriesReply ThermalSeries(ThermalSeriesRequest q, long now)
    {
        if (q.Ids is not { Length: >= 1 and <= 32 } || q.Count is < 1 or > 20_000 || q.StepS is < 1 or > 31 * 86_400) throw new ArgumentException("Pedido de gráfico fora do limite.");
        var step = q.StepS * 1000L; var to = Math.Min(now, q.FromUtcMs + step * q.Count);
        var want = q.StepS < 60 ? 0 : q.StepS < 3600 ? 1 : q.StepS < 86_400 ? 2 : 3;
        var ids = q.Ids.Distinct().ToArray(); var kinds = Kinds();
        var sum = ids.ToDictionary(i => i, _ => (Sum: new double[q.Count], W: new double[q.Count], Min: Full(q.Count), Max: Full(q.Count)));
        static float[] Full(int n) { var a = new float[n]; Array.Fill(a, float.NaN); return a; }
        var res = Steady(() => Visit(ids, q.FromUtcMs, to, want, now, (id, utc, span, r) =>
        {
            var k = kinds.GetValueOrDefault(id, SensorKind.Temperature); var s = sum[id];
            float lo = (float)Scale.Show(k, r.Min), hi = (float)Scale.Show(k, r.Max); var mean = Scale.Show(k, r.Mean); var part = span > 0 ? Math.Clamp((double)r.CovMs / span, 0, 1) : 1;
            void Put(long i, double ms)
            {
                if (i < 0 || i >= q.Count) return;
                // Uma leitura sem tempo coberto ainda é uma leitura: entra com peso mínimo
                s.Sum[i] += mean * Math.Max(ms, 1); s.W[i] += Math.Max(ms, 1);
                if (!(s.Min[i] <= lo)) s.Min[i] = lo;
                if (!(s.Max[i] >= hi)) s.Max[i] = hi;
            }
            if (span <= step) { Put(Math.DivRem(utc + span / 2 - q.FromUtcMs, step).Quotient - (utc + span / 2 < q.FromUtcMs ? 1 : 0), part * span); return; }
            for (var i = Math.Max(0, (utc - q.FromUtcMs) / step); i < q.Count && q.FromUtcMs + i * step < utc + span; i++)
                Put(i, part * (Math.Min(utc + span, q.FromUtcMs + (i + 1) * step) - Math.Max(utc, q.FromUtcMs + i * step)));
        }));
        return new(q.FromUtcMs, q.StepS, res, [.. ids.Select(id =>
        {
            var s = sum[id]; var mean = new float[q.Count]; var cover = new float[q.Count];
            for (var i = 0; i < q.Count; i++) { mean[i] = s.W[i] > 0 ? (float)(s.Sum[i] / s.W[i]) : float.NaN; cover[i] = (float)Math.Min(1, s.W[i] / step); }
            return new SensorLine(id, SensorLine.Pack(mean), SensorLine.Pack(s.Min), SensorLine.Pack(s.Max), SensorLine.Pack(cover));
        })]);
    }

    /// <summary>Mínimo, máximo e média de cada sensor num período: o dia, uma partida de jogo, o entorno de uma queda.</summary>
    public SensorStat[] ThermalStats(long[] ids, long from, long to, long now)
    {
        if (ids.Length > 256) throw new ArgumentException("Sensores demais.");
        var kinds = Kinds();
        if (ids.Length == 0) ids = [.. kinds.Keys.Take(256)];
        var o = new Dictionary<long, (Roll R, long MinAt, long MaxAt, long First, long Last)>();
        var len = to - from;
        Steady(() => Visit(ids, from, Math.Min(to, now), len <= 3 * 3_600_000 ? 0 : len <= 2 * 86_400_000L ? 1 : len <= 60 * 86_400_000L ? 2 : 3, now, (id, utc, span, r) =>
        {
            long min = utc + r.MinAt * 1000, max = utc + r.MaxAt * 1000;
            if (!o.TryGetValue(id, out var a)) { o[id] = (r, min, max, utc, utc); return; }
            // As linhas podem vir fora de ordem: a primeira e a última são pelo horário
            var j = utc < a.First ? Roll.Join(r, a.R, 0) : Roll.Join(a.R, r, 0);
            if (utc >= a.First && utc < a.Last) j = j with { Last = a.R.Last };
            o[id] = (j, r.Min < a.R.Min ? min : a.MinAt, r.Max > a.R.Max ? max : a.MaxAt, Math.Min(a.First, utc), Math.Max(a.Last, utc));
        }));
        return [.. o.Select(x => { var k = kinds.GetValueOrDefault(x.Key, SensorKind.Temperature); var r = x.Value.R; return new SensorStat(x.Key, Scale.Show(k, r.Min), Scale.Show(k, r.Max), Scale.Show(k, r.Mean), Scale.Show(k, r.First), Scale.Show(k, r.Last), x.Value.MinAt, x.Value.MaxAt, r.CovMs); })];
    }

    public sealed record SensorInfo(long Id, byte[] KeyHash, SensorKind Kind, string Source, string Hardware, string Name, string? Alias, bool Favorite, bool Hidden, int CadenceMs, long LastUtcMs);
    public List<SensorInfo> Sensors() => Query("SELECT sensor_id,key_hash,kind,source,hardware,name,alias,favorite,hidden,cadence_ms,last_utc_ms FROM thermal_sensor ORDER BY sensor_id", r =>
        new SensorInfo(r.GetInt64(0), r.GetFieldValue<byte[]>(1), (SensorKind)r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt64(7) == 1, r.GetInt64(8) == 1, r.GetInt32(9), r.GetInt64(10)));

    private static ThermalEventRow EventOf(Microsoft.Data.Sqlite.SqliteDataReader r) => new(r.GetInt64(0), r.GetInt64(1), N(r, 2), r.GetString(3), r.GetInt32(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6));
    public ThermalEventRow[] ThermalEvents(RangeRequest q) => [.. Query("SELECT event_id,utc_ms,t1,kind,severity,subject,detail FROM thermal_event WHERE utc_ms>=$0 AND utc_ms<$1 ORDER BY utc_ms DESC LIMIT 1000", EventOf, q.FromUtcMs, q.ToUtcMs)];
    public ProfileRow[] Profiles(int? active) => [.. Query("SELECT revision,profile,name,origin,created_utc,approved_utc FROM thermal_profile ORDER BY revision DESC LIMIT 500", r => new ProfileRow(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), N(r, 5), r.GetInt32(0) == active))];

    private T? ReadSetting<T>(string key) where T : class => Parse<T>(Query("SELECT value FROM setting WHERE key=$0", r => r.GetString(0), key).FirstOrDefault());

    // Espaço ---------------------------------------------------------------------------------
    /// <summary>Bytes por sensor e por dia ligado em cada camada, medidos na bancada. Só vale até haver medida deste PC.</summary>
    private static readonly double[] SeedPerSensor = [11_800, 11_800, 410, 40];

    public List<FlowDay> ThermalFlow() => [.. Query("SELECT local_date,tier,added,on_ms,sensors FROM thermal_flow ORDER BY local_date DESC LIMIT 400", r => (Date: r.GetInt64(0), Tier: r.GetInt32(1), Added: r.GetInt64(2), On: r.GetInt64(3), Sensors: r.GetInt32(4)))
        .GroupBy(x => x.Date).Select(g => { var a = new long[4]; foreach (var x in g) a[x.Tier] = x.Added; return new FlowDay(g.Key, a, g.Sum(x => x.On), g.Max(x => x.Sensors)); })];

    public ThermalStorage ThermalStorage(string backupDir)
    {
        int sensors;
        long journalBytes;
        lock (_openLock)
        {
            sensors = _groups.Sum(g => g.Ids.Length);
            journalBytes = (long)_groups.Where(g => g.JournalFrames > 0)
                .Sum(g => (double)g.JournalBytes / g.JournalFrames * (7 * 86_400_000L) / g.Cadence);
        }
        var tiers = Query("SELECT tier,blocks,cost FROM thermal_tier ORDER BY tier", r => (Blocks: r.GetInt64(1), Cost: r.GetInt64(2)));
        var oldest = Enumerable.Range(0, 4).Select(t => Query("SELECT min(t0) FROM thermal_block WHERE tier=$0", r => N(r, 0), t).FirstOrDefault() is { } k ? UtcOf(k) : (long?)null).ToArray();
        var pinned = Query("SELECT coalesce(sum(cost),0) FROM thermal_block b WHERE EXISTS(SELECT 1 FROM thermal_pin p WHERE p.t0<=b.t1 AND p.t1>=b.t0) OR EXISTS(SELECT 1 FROM keep_range k WHERE k.t0<=b.t1 AND k.t1>=b.t0)", r => r.GetInt64(0))[0];
        long Pragma(string n) => Query($"PRAGMA {n}", r => r.GetInt64(0))[0];
        var policy = ReadSetting<QuotaPolicy>(PolicyKey) is { Valid: true } p ? p : new(); var wait = ReadSetting<WaitingPolicy>(WaitKey);
        long backup = 0, free = 0, total = 0;
        try { if (System.IO.Directory.Exists(backupDir)) backup = new DirectoryInfo(backupDir).EnumerateFiles("lastro-*").Sum(f => f.Length); var d = new DriveInfo(System.IO.Path.GetPathRoot(Path)!); (free, total) = (d.AvailableFreeSpace, d.TotalSize); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sem acesso: zero, e a tela diz que não leu */ }
        var page = Pragma("page_size");
        // O dia em que mudou a lista ou a cadência pode conter contribuições de dois inventários.
        var from = Query("SELECT cast(value AS INTEGER) FROM setting WHERE key=$0", r => r.GetInt64(0), FlowAfterKey).FirstOrDefault();
        var flow = ThermalFlow().Where(d => d.Date > from).ToArray();
        long wal;
        try { wal = new FileInfo(Path + "-wal").Length; }
        catch (FileNotFoundException) { wal = 0; }
        return new([.. tiers.Select(t => t.Cost)], [.. tiers.Select(t => t.Blocks)], oldest, pinned, Query(FixedSql, r => r.GetInt64(0))[0], journalBytes, policy, wait?.Policy, wait?.UtcMs, QuotaBlocked, VolumeLow,
            Pragma("page_count") * page, Pragma("freelist_count") * page, wal, backup, free, total,
            QuotaMath.Learn(flow, sensors, [.. SeedPerSensor.Select(s => s * Math.Max(1, sensors))]),
            Query("SELECT event_id,utc_ms,t1,kind,severity,subject,detail FROM thermal_event WHERE kind='limpeza' ORDER BY event_id DESC LIMIT 1", EventOf).FirstOrDefault());
    }
}
