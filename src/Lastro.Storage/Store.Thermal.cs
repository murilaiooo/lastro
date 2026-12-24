using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core;
using Lastro.Core.Thermal;

namespace Lastro.Storage;

/// <summary>
/// Histórico térmico. Cada quadro vai na linha bruta, com a mesma durabilidade dela. De hora em hora, vira um bloco compacto e os resumos.
/// Quem escreve é só a thread do gravador. Quem lê usa a conexão de leitura e uma cópia do trecho aberto.
/// </summary>
public sealed partial class Store
{
    private sealed class Group
    {
        public int Revision, Cadence;
        public long[] Ids = [], LastAt = [];
        public SensorKind[] Kinds = [];
        public string[] Keys = [];
        public readonly FrameDelta Frame = new();
        public readonly List<long> T = [];
        public readonly List<(long?[] V, byte[] Why)> Rows = [];
        public readonly List<(long T, Roll?[] R)> Minutes = [], Hours = [];
        public RollSum[] Now = [];
        public long Slot = -1, SlotT, NextFrame;
        public long JournalFrames, JournalBytes, NewFrames, NewFrameBytes;
        public void ClearHour() { T.Clear(); Rows.Clear(); Minutes.Clear(); }
        public void Open() { Now = [.. Ids.Select(_ => new RollSum())]; LastAt = new long[Ids.Length]; Slot = -1; NextFrame = 0; Frame.Reset(); }
    }

    private List<Group> _groups = [];
    private readonly Lock _openLock = new();
    private readonly Dictionary<string, long> _sensorIds = [];
    private (List<Group> Groups, Dictionary<string, long> Ids, long Boot, long Last, Func<long, long> Offset)? _thermalBeforeSync;
    private long _thermalBoot, _thermalHour = -1, _thermalDay = -1, _thermalLast, _thermalAged;
    private Func<long, long> _thermalOffset = _ => 0;
    private bool _admitRaw = true, _admitSummary = true, _thermalLost, _draining;
    /// <summary>Cota tomada por dados protegidos: as leituras param de entrar, os resumos continuam.</summary>
    public bool QuotaBlocked { get; private set; }
    public bool VolumeLow { get; private set; }
    public bool ThermalNeedsSync { get; private set; }

    // Sensores -------------------------------------------------------------------------
    /// <summary>Registra o que apareceu e monta os grupos. Sensor novo abre outra revisão; os blocos antigos continuam com a deles.</summary>
    public void ThermalSync(Inventory inv, long bootId, long ms, long utc)
    {
        var t = PcTime.Key(bootId, ms);
        if (_tx is not null && _thermalBeforeSync is null)
            lock (_openLock) _thermalBeforeSync = (_groups, new(_sensorIds), _thermalBoot, _thermalLast, _thermalOffset);
        ThermalFlush();
        if (_thermalBoot != bootId) _thermalLast = 0;
        (_thermalBoot, _thermalOffset) = (bootId, _ => utc - ms);
        var groups = new List<Group>();
        // Tensão é só ao vivo: o esquema não tem esse tipo, e mudar o banco por ela impediria a volta para a versão anterior
        foreach (var g in inv.Sensors.Where(s => s.Kind != SensorKind.Voltage).GroupBy(s => s.CadenceMs).OrderBy(g => g.Key))
        {
            var list = g.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray();
            foreach (var s in list)
            {
                var h = Hash("sensor:" + s.Key);
                Run("INSERT INTO thermal_sensor(key_hash,source,hardware,name,kind,cadence_ms,first_utc_ms,last_utc_ms) VALUES($0,$1,$2,$3,$4,$5,$6,$6) ON CONFLICT(key_hash) DO UPDATE SET last_utc_ms=$6,source=$1,hardware=$2,name=$3,cadence_ms=$5",
                    h, s.Source, s.Hardware, s.Name, (int)s.Kind, s.CadenceMs, utc);
                var id = Long("SELECT sensor_id FROM thermal_sensor WHERE key_hash=$0", h)!.Value;
                lock (_openLock) _sensorIds[s.Key] = id;
            }
            var x = new Group { Cadence = g.Key, Ids = [.. list.Select(s => _sensorIds[s.Key])], Kinds = [.. list.Select(s => s.Kind)], Keys = [.. list.Select(s => s.Key)] };
            var p = new Packer().U((ulong)x.Ids.Length);
            foreach (var id in x.Ids) p.S(id);
            var print = SHA256.HashData([.. p.ToArray(), .. BitConverter.GetBytes(g.Key)])[..16];
            if (Long("SELECT revision FROM thermal_group WHERE print=$0", print) is not { } rev)
            {
                rev = (Long("SELECT max(revision) FROM thermal_group") ?? 0) + 1;
                Run("INSERT INTO thermal_group VALUES($0,$1,$2,$3,$4)", rev, t, g.Key, p.ToArray(), print);
            }
            x.Revision = (int)rev;
            x.Open();
            groups.Add(x);
        }
        var layout = string.Join(',', groups.Select(g => g.Revision));
        if (Setting(FlowLayoutKey) != layout)
        {
            SetSetting(FlowLayoutKey, layout);
            SetSetting(FlowAfterKey, LocalDate(utc).ToString(CultureInfo.InvariantCulture));
        }
        lock (_openLock) _groups = groups;
        if (_tx is null) ThermalNeedsSync = false;
    }

    public long? SensorId(string key) { lock (_openLock) return _sensorIds.TryGetValue(key, out var id) ? id : null; }

    private Group? LoadGroup(int revision)
    {
        using var r = Cmd("SELECT cadence_ms,sensors FROM thermal_group WHERE revision=$0", [revision]).ExecuteReader();
        if (!r.Read()) return null;
        var ids = SensorsOf(r.GetFieldValue<byte[]>(1));
        var g = new Group { Revision = revision, Cadence = r.GetInt32(0), Ids = ids, Kinds = new SensorKind[ids.Length], Keys = new string[ids.Length] };
        g.Open();
        return g;
    }
    private static long[] SensorsOf(byte[] b) { var u = new Unpacker(b); var ids = new long[u.Count(4096)]; for (var i = 0; i < ids.Length; i++) ids[i] = u.S(); return ids; }

    // Entrada --------------------------------------------------------------------------
    /// <summary>Recebe tudo que foi observado desde a última volta. Todas as leituras entram no mínimo e no máximo; uma por cadência vira quadro.</summary>
    /// <param name="offset">Hora civil menos tempo do PC.</param>
    public void AddThermal(long bootId, IReadOnlyList<ThermalSnapshot> seen, long offset)
    {
        if (_thermalLost) { _thermalLost = false; ThermalRecover(bootId); }
        if (seen.Count == 0 || _groups.Count == 0 || bootId != _thermalBoot) return;
        _thermalOffset = _ => offset;
        foreach (var s in seen)
        {
            if (s.AtMs <= _thermalLast && _thermalLast > 0) continue;
            if (Boundary(bootId, s.AtMs, offset)) foreach (var g in _groups) g.Frame.Reset();
            foreach (var g in _groups)
            {
                if (_admitSummary)
                    lock (_openLock) Observe(g, s.AtMs, offset, i => s.Sensors.GetValueOrDefault(g.Keys[i]));
                if (s.AtMs < g.NextFrame) continue;
                // A cadência não escorrega: o próximo quadro conta do previsto, não do atraso
                g.NextFrame = g.NextFrame > 0 && s.AtMs - g.NextFrame < g.Cadence ? g.NextFrame + g.Cadence : s.AtMs + g.Cadence;
                if (!_admitRaw) continue;
                var v = new long?[g.Ids.Length]; var why = new byte[v.Length];
                for (var i = 0; i < v.Length; i++)
                {
                    var r = s.Sensors.GetValueOrDefault(g.Keys[i]);
                    v[i] = r?.Value; why[i] = (byte)(r is null ? Quality.Disconnected : r.Value is null ? r.Why : 0);
                }
                lock (_openLock) { g.T.Add(PcTime.Key(bootId, s.AtMs)); g.Rows.Add((v, why)); }
                var frame = g.Frame.Encode(v, why);
                _pending.Add(new ThermalTick(PcTime.Key(bootId, s.AtMs), g.Revision, frame));
                g.NewFrames++;
                g.NewFrameBytes += frame.Length + 8;
            }
            _thermalLast = s.AtMs;
        }
    }

    /// <summary>A volta não foi gravada: o que está na memória pode não bater com o banco. A próxima refaz das linhas brutas.</summary>
    private void ThermalRolledBack()
    {
        if (_thermalBeforeSync is { } prior)
        {
            lock (_openLock)
            {
                (_groups, _thermalBoot, _thermalLast, _thermalOffset) = (prior.Groups, prior.Boot, prior.Last, prior.Offset);
                _sensorIds.Clear();
                foreach (var (key, id) in prior.Ids) _sensorIds.Add(key, id);
            }
            _thermalBeforeSync = null;
            ThermalNeedsSync = true;
        }
        if (_thermalBoot == 0) return;
        _thermalLost = true;
        lock (_openLock)
            foreach (var g in _groups)
            {
                g.ClearHour(); g.Hours.Clear(); g.Open();
                (g.NewFrames, g.NewFrameBytes) = (0, 0);
            }
    }

    private void ThermalCommitted()
    {
        lock (_openLock)
            foreach (var g in _groups)
            {
                g.JournalFrames += g.NewFrames;
                g.JournalBytes += g.NewFrameBytes;
                (g.NewFrames, g.NewFrameBytes) = (0, 0);
            }
        if (_thermalBeforeSync is null) return;
        _thermalBeforeSync = null;
        ThermalNeedsSync = false;
    }

    /// <summary>Leitura nova vale pelo tempo desde a anterior do mesmo sensor. Mais de duas cadências e meia sem leitura é lacuna.</summary>
    private static void Observe(Group g, long ms, long offset, Func<int, SensorReading?> read)
    {
        var slot = (ms + offset) / 60_000;
        if (slot != g.Slot) { CloseMinute(g); g.Slot = slot; g.SlotT = Math.Max(0, slot * 60_000 - offset); }
        for (var i = 0; i < g.Ids.Length; i++)
        {
            var r = read(i);
            if (r is null) continue;
            if (r.Value is null) { if (r.AtMs > g.LastAt[i] || g.LastAt[i] == 0) g.Now[i].Add(ms, null, 0); g.LastAt[i] = 0; continue; }
            if (r.AtMs <= g.LastAt[i]) continue; // a mesma leitura de antes: não conta de novo
            var dt = g.LastAt[i] > 0 ? r.AtMs - g.LastAt[i] : 0;
            g.Now[i].Add(r.AtMs, r.Value, dt <= g.Cadence * 5L / 2 ? dt : 0);
            g.LastAt[i] = r.AtMs;
        }
    }

    private static void CloseMinute(Group g)
    {
        if (g.Slot < 0) return;
        var r = new Roll?[g.Ids.Length];
        for (var i = 0; i < r.Length; i++) { r[i] = g.Now[i].Close(g.SlotT); g.Now[i] = new(); }
        if (r.Any(x => x is not null)) g.Minutes.Add((g.SlotT, r));
        g.Slot = -1;
    }

    /// <summary>Um bloco não atravessa hora, suspensão nem partida.</summary>
    /// <returns>Verdadeiro se fechou algum bloco: o próximo quadro tem de ser inteiro.</returns>
    private bool Boundary(long boot, long ms, long offset)
    {
        var utc = ms + offset;
        var (hour, day) = (utc / 3_600_000, LocalDate(utc));
        var gap = _thermalLast > 0 && ms - _thermalLast > 60_000;
        var closes = _thermalHour >= 0 && (hour != _thermalHour || gap);
        if (closes) FlushBlocks(boot);
        if (_thermalDay >= 0 && day != _thermalDay) FlushDay(boot);
        (_thermalHour, _thermalDay) = (hour, day);
        if (gap) lock (_openLock) foreach (var g in _groups) Array.Clear(g.LastAt);
        return closes || gap;
    }

    private static Roll?[] Merge(IReadOnlyList<(long T, Roll?[] R)> l, long startMs)
    {
        var o = new Roll?[l[0].R.Length];
        foreach (var (t, r) in l)
            for (var i = 0; i < o.Length; i++)
                if (r[i] is { } x) { var s = (t - startMs) / 1000; o[i] = o[i] is { } a ? Roll.Join(a, x, s) : x with { MinAt = x.MinAt + s, MaxAt = x.MaxAt + s }; }
        return o;
    }

    private static Block Rolls(int tier, Group g, long boot, IReadOnlyList<(long T, Roll?[] R)> l)
    {
        var cols = new long?[g.Ids.Length * Roll.Fields][];
        for (var c = 0; c < cols.Length; c++) cols[c] = new long?[l.Count];
        for (var i = 0; i < g.Ids.Length; i++)
            for (var k = 0; k < l.Count; k++)
                if (l[k].R[i] is { } x) { var p = x.Pack(); for (var f = 0; f < Roll.Fields; f++) cols[i * Roll.Fields + f][k] = p[f]; }
        return new(tier, g.Revision, [.. l.Select(x => PcTime.Key(boot, x.T))], cols, null);
    }

    private static Block Frames(Group g)
    {
        var cols = new long?[g.Ids.Length][]; var why = new byte[g.Ids.Length][];
        for (var i = 0; i < cols.Length; i++)
        {
            cols[i] = new long?[g.Rows.Count]; why[i] = new byte[g.Rows.Count];
            for (var k = 0; k < g.Rows.Count; k++) (cols[i][k], why[i][k]) = (g.Rows[k].V[i], g.Rows[k].Why[i]);
        }
        return new(0, g.Revision, [.. g.T], cols, why);
    }

    private void FlushBlocks(long boot)
    {
        var flushed = false;
        foreach (var g in _groups)
        {
            lock (_openLock) CloseMinute(g);
            if (g.T.Count > 0)
            {
                Put(Frames(g), g.T[^1], g.T[^1] - g.T[0] + g.Cadence);
                flushed = true;
            }
            if (g.Minutes.Count == 0) { lock (_openLock) g.ClearHour(); continue; }
            Put(Rolls(1, g, boot, g.Minutes), PcTime.Key(boot, Math.Max(g.Minutes[^1].T, Math.Min(_thermalLast, g.Minutes[^1].T + 59_999))), 0);
            var start = g.Minutes[0].T;
            lock (_openLock) { g.Hours.Add((start, Merge(g.Minutes, start))); g.ClearHour(); }
        }
        if (flushed) ThermalMark("leituras", boot, _thermalLast);
    }

    private void FlushDay(long boot)
    {
        var endMs = 0L;
        foreach (var g in _groups.Where(g => g.Hours.Count > 0))
        {
            endMs = Math.Max(_thermalLast, g.Hours[^1].T);
            var end = PcTime.Key(boot, endMs);
            var start = g.Hours[0].T;
            Put(Rolls(2, g, boot, g.Hours), end, 0);
            Put(Rolls(3, g, boot, [(start, Merge(g.Hours, start))]), end, 0);
            lock (_openLock) g.Hours.Clear();
        }
        if (endMs > 0) ThermalMark("resumos", boot, endMs);
    }

    /// <summary>Fecha o que está aberto: parada, sensor novo.</summary>
    public void ThermalFlush()
    {
        if (_thermalBoot == 0) return;
        FlushBlocks(_thermalBoot);
        FlushDay(_thermalBoot);
        (_thermalHour, _thermalDay) = (-1, -1);
        foreach (var g in _groups) g.Frame.Reset();
    }

    /// <summary>Página, índice e cabeçalhos, arredondado para cima. Corpo grande ocupa páginas inteiras.</summary>
    public static long BlockCost(int body) => body <= 4000 ? body + 120 : (body / 4092 + 2) * 4096L;

    private void Put(Block b, long t1, long onMs)
    {
        var body = BlockCodec.Encode(b);
        var cost = BlockCost(body.Length);
        Run("INSERT INTO thermal_block(tier,revision,t0,t1,n,cost,body) VALUES($0,$1,$2,$3,$4,$5,$6)", b.Tier, b.Revision, b.T[0], Math.Max(t1, b.T[^1]), b.T.Length, cost, body);
        Run("UPDATE thermal_tier SET blocks=blocks+1,cost=cost+$1 WHERE tier=$0", b.Tier, cost);
        var ms = PcTime.Split(b.T[0]).InterruptMs;
        Flow(LocalDate(ms + _thermalOffset(ms)), b.Tier, cost, 0, _groups.Count > 0 && b.Revision == _groups[0].Revision ? onMs : 0);
    }
    private void Flow(long date, int tier, long added, long evicted, long onMs) =>
        Run("INSERT INTO thermal_flow VALUES($0,$1,$2,$3,$4,$5) ON CONFLICT(local_date,tier) DO UPDATE SET added=added+$2,evicted=evicted+$3,on_ms=on_ms+$4,sensors=max(sensors,$5)", date, tier, added, evicted, onMs, _groups.Sum(g => g.Ids.Length));

    // Depois de uma queda -----------------------------------------------------------------
    private static string ThermalMarkKey(string tier, long boot) => $"termica-marca-{tier}-{boot}";

    /// <summary>Segue a transação dos blocos. A retenção pode removê-los, mas não autoriza refazer o que já fechou.</summary>
    private void ThermalMark(string tier, long boot, long ms) => Run("""
        INSERT INTO setting VALUES($0,$1) ON CONFLICT(key) DO UPDATE SET value=$1
        WHERE CAST(value AS INTEGER)<CAST($1 AS INTEGER)
        """, ThermalMarkKey(tier, boot), ms.ToString(CultureInfo.InvariantCulture));

    private long ThermalMarked(string tier, long boot) => long.TryParse(Setting(ThermalMarkKey(tier, boot)), CultureInfo.InvariantCulture, out var ms)
        && ms is >= 0 and <= PcTime.MsMask ? PcTime.Key(boot, ms) : PcTime.Key(boot, 0) - 1;

    /// <summary>Refaz os blocos que esperavam na memória quando o PC caiu, a partir dos quadros das linhas brutas.</summary>
    private void ThermalRecover(long boot)
    {
        var (a, b) = (PcTime.Key(boot, 0), PcTime.Key(boot, PcTime.MsMask));
        if (Long("SELECT 1 FROM thermal_group LIMIT 1") is null) return;
        var last = Math.Max(ThermalMarked("leituras", boot), Long("SELECT max(t1) FROM thermal_block WHERE tier=0 AND t0 BETWEEN $0 AND $1", a, b) ?? a - 1);
        var lastDay = Math.Max(ThermalMarked("resumos", boot), Long("SELECT max(t1) FROM thermal_block WHERE tier=2 AND t0 BETWEEN $0 AND $1", a, b) ?? a - 1);
        var all = new Dictionary<int, Group>();
        Group? Of(int rev)
        {
            if (all.TryGetValue(rev, out var g)) return g;
            Group? n;
            try { n = LoadGroup(rev); }
            catch (InvalidDataException) { return null; }
            if (n is null) return null;
            all[rev] = n; _groups = [.. all.Values.OrderBy(x => x.Cadence)];
            return n;
        }
        var offset = Offsets(_w, _tx, boot);
        var before = (_groups, _thermalBoot, _thermalLast, _thermalOffset);
        List<Group> none = [];
        lock (_openLock) _groups = none;
        (_thermalBoot, _thermalLast, _thermalHour, _thermalDay, _thermalOffset) = (boot, 0, -1, -1, offset);
        try
        {
            // Horas que esperavam o fim do dia: saem dos minutos, que já são blocos
            var waiting = new List<(int Rev, byte[] Body)>();
            using (var r = Cmd("SELECT revision,body FROM thermal_block WHERE tier=1 AND t0>$0 AND t0<=$1 ORDER BY t0", [lastDay, b]).ExecuteReader())
                while (r.Read()) waiting.Add((r.GetInt32(0), r.GetFieldValue<byte[]>(1)));
            foreach (var (rev, body) in waiting)
            {
                if (Of(rev) is not { } g) continue;
                List<(long T, Roll?[] R)> rows;
                try { rows = Unroll(DecodeThermal(body, 1, rev, g.Ids.Length, boot), g.Ids.Length); }
                catch (InvalidDataException) { continue; }
                var start = rows[0].T;
                var day = LocalDate(start + offset(start));
                if (_thermalDay >= 0 && day != _thermalDay) FlushDay(boot);
                _thermalDay = day;
                g.Hours.Add((start, Merge(rows, start)));
                _thermalLast = Math.Max(_thermalLast, rows[^1].T);
            }
            var frames = new List<ThermalTick>();
            Ticks(_w, _tx, last, b, TickKinds.Thermal, k => frames.Add((ThermalTick)k));
            foreach (var f in frames)
            {
                var ms = PcTime.Split(f.T).InterruptMs;
                if (Of(f.Revision) is not { } g) continue;
                long?[] v;
                byte[] why;
                try { if (!g.Frame.Decode(f.Body, g.Ids.Length, out v, out why)) continue; }
                catch (InvalidDataException) { g.Frame.Reset(); continue; }
                if (ms > _thermalLast) Boundary(boot, ms, offset(ms));
                Observe(g, ms, offset(ms), i => new("", v[i], (Quality)why[i], ms));
                g.T.Add(f.T); g.Rows.Add((v, why));
                _thermalLast = Math.Max(_thermalLast, ms);
            }
            ThermalFlush();
        }
        finally
        {
            lock (_openLock) _groups = before._groups;
            (_thermalBoot, _thermalLast, _thermalOffset, _thermalHour, _thermalDay) = (before._thermalBoot, before._thermalLast, before._thermalOffset, -1, -1);
        }
    }

    private static List<(long T, Roll?[] R)> Unroll(Block b, int sensors)
    {
        var l = new List<(long, Roll?[])>(b.T.Length);
        for (var k = 0; k < b.T.Length; k++)
        {
            var r = new Roll?[sensors];
            for (var i = 0; i < sensors; i++) r[i] = UnpackRoll(b, i, k);
            l.Add((b.T[k] & PcTime.MsMask, r));
        }
        return l;
    }

    private static Block DecodeThermal(byte[] body, int tier, int revision, int sensors, long boot, Func<int, bool>? want = null)
    {
        Block b;
        try { b = BlockCodec.Decode(body, want); }
        catch (IndexOutOfRangeException e) { throw new InvalidDataException("Contagem inválida no bloco térmico.", e); }
        if (b.Tier != tier || b.Revision != revision || b.T.Length == 0 || b.Cols.Length != sensors * (tier == 0 ? 1 : Roll.Fields))
            throw new InvalidDataException("Metadados inválidos no bloco térmico.");
        // Ajustes da hora civil podem reabrir um minuto durante a mesma partida no schema v4.
        if (b.T.Any(t => PcTime.Split(t).BootId != boot)) throw new InvalidDataException("Tempos inválidos no bloco térmico.");
        return b;
    }

    private static Roll? UnpackRoll(Block b, int sensor, int row)
    {
        var col = sensor * Roll.Fields;
        if (b.Cols[col][row] is null) return null;
        return Roll.Unpack(f => b.Cols[col + f][row] ?? throw new InvalidDataException("Resumo térmico incompleto."));
    }

    // Limpeza ------------------------------------------------------------------------------
    private static T? Parse<T>(string? json) where T : class { try { return json is { Length: > 0 } ? JsonSerializer.Deserialize<T>(json) : null; } catch (JsonException) { return null; } }
    private const string PolicyKey = "termica-cota", WaitKey = "termica-cota-espera", FlowLayoutKey = "termica-fluxo-grupos", FlowAfterKey = "termica-fluxo-data";
    private sealed record WaitingPolicy(QuotaPolicy Policy, long UtcMs);
    private QuotaPolicy PolicyNow => Parse<QuotaPolicy>(Setting(PolicyKey)) is { Valid: true } p ? p : new();

    /// <summary>Aumentar vale já. Diminuir apaga história: espera 24 h, e a pessoa pode desistir antes.</summary>
    /// <returns>Verdadeiro se já vale.</returns>
    public bool SetThermalPolicy(QuotaPolicy p, long utc)
    {
        if (!p.Valid) throw new ArgumentException("Limite fora do permitido.");
        var now = PolicyNow;
        p = p with { Revision = now.Revision + 1 };
        if (ThermalPreview(p, utc) is { Blocked: true } v) throw new ArgumentException($"O que está protegido não cabe. O menor limite possível agora é {v.MinimumBytes / 1e6:0} MB.");
        var waits = p.Shrinks(now);
        SetSetting(waits ? WaitKey : PolicyKey, waits ? JsonSerializer.Serialize(new WaitingPolicy(p, utc + 86_400_000)) : JsonSerializer.Serialize(p));
        if (!waits) SetSetting(WaitKey, "");
        return !waits;
    }
    public void CancelThermalPolicy() => SetSetting(WaitKey, "");

    private sealed record StoredBlock(BlockRef Ref, int Revision);

    private List<StoredBlock> BlockRefs()
    {
        var l = new List<StoredBlock>();
        using var r = Cmd("""
            SELECT block_id,tier,t0,t1,cost,EXISTS(SELECT 1 FROM thermal_pin p WHERE p.t0<=b.t1 AND p.t1>=b.t0) OR EXISTS(SELECT 1 FROM keep_range k WHERE k.t0<=b.t1 AND k.t1>=b.t0),revision
            FROM thermal_block b ORDER BY tier,t0
            """, []).ExecuteReader();
        while (r.Read()) l.Add(new(new(r.GetInt64(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5) == 1), r.GetInt32(6)));
        return l;
    }

    /// <summary>Um resumo mais novo ou de outro grupo não substitui o mesmo trecho.</summary>
    private static Dictionary<long, StoredBlock> CoveringSummaries(List<StoredBlock> all)
    {
        var groups = all.GroupBy(b => (b.Ref.Tier, b.Revision)).ToDictionary(g => g.Key, g => g.ToArray());
        var covers = new Dictionary<long, StoredBlock>();
        foreach (var (key, source) in groups)
        {
            if (!groups.TryGetValue((key.Tier + 1, key.Revision), out var summaries)) continue;
            var next = 0;
            StoredBlock? best = null;
            foreach (var block in source)
            {
                while (next < summaries.Length && summaries[next].Ref.T0 <= block.Ref.T0)
                {
                    var summary = summaries[next++];
                    if (best is null || summary.Ref.T1 > best.Ref.T1) best = summary;
                }
                if (best is not null && best.Ref.T1 >= block.Ref.T1) covers.Add(block.Ref.Id, best);
            }
        }
        return covers;
    }
    private const string FixedSql = "SELECT (SELECT count(*) FROM thermal_sensor)*400+(SELECT count(*) FROM thermal_group)*600+(SELECT coalesce(sum(length(detail)),0)+count(*)*120 FROM thermal_event)+60000";

    private List<StoredBlock> Expired(QuotaPolicy p, List<StoredBlock> all, long utc, Dictionary<long, StoredBlock> covers)
    {
        var o = new List<StoredBlock>();
        for (var tier = 0; tier < 4; tier++)
            if (p.Days(tier) is { } days && Long("SELECT t0 FROM host_min WHERE utc_ms>=$0 ORDER BY utc_ms LIMIT 1", utc - days * 86_400_000L) is { } edge)
                o.AddRange(all.Where(b => b.Ref.Tier == tier && !b.Ref.Pinned && b.Ref.T1 < edge && HasSummary(b.Ref, covers)));
        return o;
    }

    private static bool HasSummary(BlockRef block, Dictionary<long, StoredBlock> covers) => block.Tier == 3 || covers.ContainsKey(block.Id);

    private static IEnumerable<StoredBlock> QuotaCandidates(IEnumerable<StoredBlock> blocks, QuotaPolicy p, Dictionary<long, StoredBlock> covers)
    {
        var eligible = blocks.GroupBy(b => b.Ref.Tier).SelectMany(g => g.SkipLast(1))
            .Where(b => !b.Ref.Pinned && HasSummary(b.Ref, covers));
        return p.Order == EvictOrder.KeepRecent ? eligible.OrderBy(b => b.Ref.T0).ThenBy(b => b.Ref.Tier) : eligible;
    }

    /// <summary>O que aconteceria com esta política, sem apagar nada.</summary>
    public QuotaPreview ThermalPreview(QuotaPolicy p, long utc)
    {
        var all = BlockRefs();
        var covers = CoveringSummaries(all);
        var removed = Expired(p, all, utc, covers).ToHashSet();
        var rest = all.Where(b => !removed.Contains(b)).ToArray();
        var fixedCost = Long(FixedSql)!.Value;
        var used = rest.Sum(b => b.Ref.Cost) + fixedCost;
        var candidates = QuotaCandidates(rest, p, covers).ToHashSet();
        if (p.QuotaBytes is { } q && used > q && p.Action == QuotaAction.EvictOldest)
        {
            foreach (var b in QuotaCandidates(rest, p, covers))
            {
                if (used <= q * QuotaMath.Low) break;
                removed.Add(b);
                used -= b.Ref.Cost;
            }
        }
        long? Oldest(int t) => all.FirstOrDefault(b => b.Ref.Tier == t && !removed.Contains(b)) is { } oldest ? KeyUtc(oldest.Ref.T0) : null;
        var least = fixedCost + rest.Where(b => !candidates.Contains(b)).Sum(b => b.Ref.Cost);
        var blocked = p.Action == QuotaAction.EvictOldest && p.QuotaBytes is { } quota && used > quota;
        return new(removed.Sum(b => b.Ref.Cost), removed.Count, [.. Enumerable.Range(0, 4).Select(Oldest)], blocked, Math.Max(QuotaPolicy.Smallest, (long)Math.Ceiling(least / QuotaMath.Low)), p.Shrinks(PolicyNow));
    }
    private long KeyUtc(long key) { var (b, ms) = PcTime.Split(key); return ms + Offsets(_w, _tx, b)(ms); }

    /// <summary>Tira o que venceu e o que passou da cota, em lote curto. Nunca em jogo: quem chama decide.</summary>
    /// <param name="volumeFree">Espaço livre no disco. Nulo quando não deu para ler.</param>
    public void ThermalClean(long utc, long? volumeFree = null, long? volumeTotal = null, int limit = 200)
    {
        if (Parse<WaitingPolicy>(Setting(WaitKey)) is { } w && w.UtcMs <= utc)
        {
            SetSetting(WaitKey, "");
            SetSetting(PolicyKey, JsonSerializer.Serialize(w.Policy));
            ThermalEvent(utc, "cota", 0, null, "O limite menor passou a valer, 24 h depois do pedido");
        }
        var p = PolicyNow;
        VolumeLow = volumeFree is { } f && volumeTotal is { } total && f < Math.Max(1_000_000_000, total / 20);
        var used = (Long("SELECT sum(cost) FROM thermal_tier") ?? 0) + Long(FixedSql)!.Value;
        // Ver bloco por bloco só quando há o que tirar: passou da cota, ou uma vez por hora para o que venceu
        // Começou a limpar: vai até a folga, em quantos lotes precisar. Parar no limite faria uma limpeza a cada bloco novo
        var over = p.QuotaBytes is { } quota && used > (_draining ? quota * QuotaMath.Low : quota);
        if (!over && utc - _thermalAged < 3_600_000) { ThermalAdmission(false, p); return; }
        var all = BlockRefs();
        var covers = CoveringSummaries(all);
        var verified = new Dictionary<long, bool>();
        var sensorCounts = new Dictionary<int, int>();
        bool Valid(StoredBlock block)
        {
            if (verified.TryGetValue(block.Ref.Id, out var good)) return good;
            try
            {
                if (!sensorCounts.TryGetValue(block.Revision, out var count))
                    sensorCounts[block.Revision] = count = (LoadGroup(block.Revision)?.Ids ?? []).Length;
                if (count == 0 || Scalar("SELECT body FROM thermal_block WHERE block_id=$0", block.Ref.Id) is not byte[] body)
                    return verified[block.Ref.Id] = false;
                var decoded = DecodeThermal(body, block.Ref.Tier, block.Revision, count, PcTime.Split(block.Ref.T0).BootId, _ => false);
                return verified[block.Ref.Id] = decoded.T[0] == block.Ref.T0 && decoded.T[^1] <= block.Ref.T1;
            }
            catch (InvalidDataException) { return verified[block.Ref.Id] = false; }
        }
        bool CanRemove(StoredBlock b) => Valid(b) && (!covers.TryGetValue(b.Ref.Id, out var summary) || Valid(summary));
        var old = Expired(p, all, utc, covers).Where(CanRemove).Take(limit).ToHashSet();
        if (old.Count < limit) _thermalAged = utc;
        used -= old.Sum(b => b.Ref.Cost);
        var gone = new List<StoredBlock>(old);
        var evicting = over && p is { Action: QuotaAction.EvictOldest, QuotaBytes: not null };
        if (evicting)
        {
            var target = p.QuotaBytes!.Value * QuotaMath.Low;
            foreach (var b in QuotaCandidates(all.Where(b => !old.Contains(b)), p, covers))
            {
                if (used <= target || gone.Count >= limit) break;
                if (!CanRemove(b)) continue;
                gone.Add(b);
                used -= b.Ref.Cost;
            }
            _draining = used > target && gone.Count == limit;
        }
        else _draining = false;
        var blocked = p.QuotaBytes is { } q && used > q && (!evicting || !_draining);
        foreach (var b in gone) Run("DELETE FROM thermal_block WHERE block_id=$0", b.Ref.Id);
        foreach (var g in gone.GroupBy(b => b.Ref.Tier))
        {
            var freed = g.Sum(b => b.Ref.Cost);
            Run("UPDATE thermal_tier SET blocks=blocks-$1,cost=cost-$2 WHERE tier=$0", g.Key, g.Count(), freed);
            Flow(LocalDate(utc), g.Key, 0, freed, 0);
        }
        if (gone.Count > old.Count)
            ThermalEvent(utc, "limpeza", 0, null, $"{gone.Sum(b => b.Ref.Cost) / 1e6:0.0} MB liberados para o limite de {p.QuotaBytes / 1e6:0} MB, de {Day(KeyUtc(gone.Min(b => b.Ref.T0)))} a {Day(KeyUtc(gone.Max(b => b.Ref.T1)))}");
        if (blocked && !QuotaBlocked)
            ThermalEvent(utc, "cota", 1, null, p.Action == QuotaAction.PauseHistory ? "Histórico pausado: o limite de espaço foi atingido" : "O limite foi atingido e faltam blocos elegíveis. As leituras pararam de entrar, os resumos continuam");
        ThermalAdmission(blocked, p);
    }

    private void ThermalAdmission(bool blocked, QuotaPolicy policy)
    {
        var raw = !blocked && !VolumeLow;
        var summary = !VolumeLow && (!blocked || policy.Action != QuotaAction.PauseHistory);
        if (_admitRaw != raw) foreach (var g in _groups) g.Frame.Reset();
        if (_admitSummary != summary)
            lock (_openLock) foreach (var g in _groups) { CloseMinute(g); Array.Clear(g.LastAt); }
        (QuotaBlocked, _admitRaw, _admitSummary) = (blocked, raw, summary);
    }
    private static string Day(long utc) => DateTimeOffset.FromUnixTimeMilliseconds(utc).ToLocalTime().ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    public void ThermalEvent(long utc, string kind, int severity, string? subject, string detail, long? endUtc = null) =>
        Run("INSERT INTO thermal_event(t,utc_ms,t1,kind,severity,subject,detail) VALUES($0,$1,$2,$3,$4,$5,$6)", _rowT, utc, endUtc, kind, severity, subject, detail);

    /// <summary>Um alerta é uma linha só: aberta quando começa, fechada quando acaba.</summary>
    public void ThermalAlert(long utc, long? endUtc, string rule, int severity, string detail)
    {
        if (endUtc is null) ThermalEvent(utc, "alerta", severity, rule, detail);
        else if (Run("UPDATE thermal_event SET t1=$1,detail=$2 WHERE event_id=(SELECT max(event_id) FROM thermal_event WHERE kind='alerta' AND subject=$0 AND t1 IS NULL)", rule, endUtc, detail) == 0) ThermalEvent(utc, "alerta", severity, rule, detail, endUtc);
    }
    /// <summary>Alertas abertos quando o serviço caiu: ninguém viu o fim.</summary>
    public void CloseLostAlerts() => Run("UPDATE thermal_event SET t1=utc_ms,detail=detail||' (o fim não foi visto)' WHERE kind='alerta' AND t1 IS NULL");
    public List<CalibrationResult> Calibrations(bool simulated)
    {
        var l = new List<CalibrationResult>();
        using var r = Cmd("SELECT body FROM thermal_calibration WHERE simulated=$0 ORDER BY utc_ms DESC", [simulated ? 1 : 0]).ExecuteReader();
        while (r.Read()) if (Parse<CalibrationResult>(r.GetString(0)) is { } c && !l.Any(x => x.Control == c.Control && x.Print == c.Print)) l.Add(c);
        return l;
    }

    /// <summary>Protege as leituras em volta de um alerta grave ou do que a pessoa escolheu.</summary>
    public void ThermalPin(long bootId, long fromMs, long toMs, string reason, string? note) =>
        Run("INSERT INTO thermal_pin(t0,t1,reason,note) VALUES($0,$1,$2,$3)", PcTime.Key(bootId, Math.Max(0, fromMs)), PcTime.Key(bootId, toMs), reason, note);
    /// <summary>Um trecho escolhido na tela, em hora civil.</summary>
    public bool ThermalKeep(long from, long to, long now)
    {
        if (to - from > 7 * 86_400_000L) throw new ArgumentException("Proteja até 7 dias por vez.");
        var l = Keys(from, to, now);
        foreach (var (a, b, _) in l) Run("INSERT INTO thermal_pin(t0,t1,reason,note) VALUES($0,$1,'user',NULL)", a, b);
        return l.Count > 0;
    }
    public int ThermalUnpin(string reason) => Run("DELETE FROM thermal_pin WHERE reason=$0", reason);

    public bool EditSensor(SensorEditRequest e)
    {
        var alias = e.Alias is null ? null : new string([.. e.Alias.Where(c => !char.IsControl(c)).Take(60)]).Trim();
        return Run("UPDATE thermal_sensor SET alias=$1,favorite=$2,hidden=$3 WHERE sensor_id=$0", e.Id, alias is "" ? null : alias, e.Favorite ? 1 : 0, e.Hidden ? 1 : 0) > 0;
    }

    // Perfis e calibração --------------------------------------------------------------------
    /// <summary>Guarda uma revisão. Igual a uma que já existe devolve a mesma.</summary>
    public int SaveProfile(ThermalProfile p, string origin, long utc)
    {
        var body = p.ToJson();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(body));
        if (Long("SELECT revision FROM thermal_profile WHERE profile=$0 AND hash=$1", p.Id, hash) is { } same) return (int)same;
        Run("INSERT INTO thermal_profile(profile,name,hash,body,created_utc,origin) VALUES($0,$1,$2,$3,$4,$5)", p.Id, p.Name, hash, body, utc, origin);
        return (int)Long("SELECT last_insert_rowid()")!.Value;
    }
    /// <summary>Confere o resumo antes de abrir: perfil mexido por fora não vale.</summary>
    public ThermalProfile? LoadProfile(int revision)
    {
        using var r = Cmd("SELECT body,hash FROM thermal_profile WHERE revision=$0", [revision]).ExecuteReader();
        if (!r.Read()) return null;
        var body = r.GetString(0);
        return SHA256.HashData(Encoding.UTF8.GetBytes(body)).AsSpan().SequenceEqual(r.GetFieldValue<byte[]>(1)) ? ThermalProfile.FromJson(body) : throw new InvalidDataException("O perfil foi alterado fora do Lastro.");
    }
    public bool ApproveProfile(int revision, long utc) => Run("UPDATE thermal_profile SET approved_utc=coalesce(approved_utc,$1) WHERE revision=$0", revision, utc) > 0;
    public bool ProfileApproved(int revision) => Long("SELECT approved_utc FROM thermal_profile WHERE revision=$0", revision) is not null;
    public int DeleteProfile(int revision) => Run("DELETE FROM thermal_profile WHERE revision=$0", revision);
    public void SaveCalibration(CalibrationResult c, bool simulated, long utc) =>
        Run("INSERT OR REPLACE INTO thermal_calibration VALUES($0,$1,$2,$3,$4)", c.Control, utc, c.Print, simulated ? 1 : 0, JsonSerializer.Serialize(c));
}
