namespace Lastro.Core.Thermal;

/// <summary>Valor de uma peça do perfil agora. Nulo sempre diz por quê.</summary>
public readonly record struct Value(double? V, string? Why = null)
{
    public static Value None(string why) => new(null, why);
}

/// <summary>Contas puras. A tela usa as mesmas para desenhar a prévia.</summary>
public static class CurveMath
{
    public static double Linear(LinearCurve c, double t) => c.Y0 + (c.Y1 - c.Y0) * Math.Clamp((t - c.T0) / (c.T1 - c.T0), 0, 1);

    public static double Graph(CurvePoint[] p, double t)
    {
        if (t <= p[0].C) return p[0].Y;
        for (var i = 1; i < p.Length; i++)
            if (t <= p[i].C) return p[i - 1].Y + (p[i].Y - p[i - 1].Y) * (t - p[i - 1].C) / (p[i].C - p[i - 1].C);
        return p[^1].Y;
    }

    /// <summary>Subtração é a primeira menos todas as outras. Sem cortar aqui: quem corta é o fim da linha.</summary>
    public static double Mix(MixOp op, IReadOnlyList<double> v) => op switch
    {
        MixOp.Max => v.Max(), MixOp.Min => v.Min(), MixOp.Average => v.Average(), MixOp.Sum => v.Sum(), _ => v[0] - v.Skip(1).Sum(),
    };

    /// <summary>Temperaturas nos extremos da curva: ali a resposta pode ser imediata.</summary>
    public static (double Lo, double Hi) Ends(Node n) => n switch { LinearCurve l => (l.T0, l.T1), GraphCurve g => (g.Points[0].C, g.Points[^1].C), _ => (double.NegativeInfinity, double.PositiveInfinity) };
}

/// <summary>
/// Calcula sensores criados e curvas, na ordem em que um depende do outro. Guarda o que precisa de memória: histerese, médias, gatilhos.
/// O tempo vem de fora e nunca volta.
/// </summary>
public sealed class CurveRunner(ThermalProfile profile)
{
    private sealed class Memory
    {
        public double? Accepted; public long PendingSince = -1; public int Side;
        public readonly Queue<(long At, double V, long Dt)> Window = new(); public long LastAt = -1;
        public bool? Load; public double? Auto; public long AutoAt;
    }
    private readonly Dictionary<string, Memory> _memory = [];
    private readonly Dictionary<string, Node> _nodes = profile.Nodes.ToDictionary(n => n.Id);
    private readonly Dictionary<string, Channel> _channels = profile.Channels.ToDictionary(c => "@" + c.Control);
    private readonly List<string> _order = profile.Order() ?? throw new ArgumentException("O perfil tem um círculo.");

    public ThermalProfile Profile => profile;

    /// <param name="sensor">°C de um sensor de verdade, ou por que não há.</param>
    /// <param name="file">°C de um arquivo .sensor.</param>
    /// <param name="apply">Recebe o alvo de um controle e devolve o que ele vai mesmo usar, em %. Quem copia um controle copia isto.</param>
    public Dictionary<string, Value> Run(long now, Func<string, Value> sensor, Func<FileSensor, Value> file, Func<Channel, Value, Value> apply)
    {
        var o = new Dictionary<string, Value>();
        Value Get(string s) => o.TryGetValue(s, out var v) ? v : sensor(s);
        foreach (var id in _order)
        {
            if (_channels.TryGetValue(id, out var ch)) { o[id] = apply(ch, ch.Mode switch { ChannelMode.Curve => Get(ch.Curve!), ChannelMode.Manual => new(ch.ManualPct), _ => Value.None("Está no automático") }); continue; }
            var n = _nodes[id];
            if (!_memory.TryGetValue(id, out var m)) _memory[id] = m = new();
            o[id] = n switch
            {
                MixSensor x => Mix(x.Op, [.. x.From.Select(Get)], x.AllowPartial),
                MixCurve x => Mix(x.Op, [.. x.From.Select(Get)], false),
                OffsetSensor x => Get(x.From) is { V: { } v } ? new(x.Proportional ? v * (1 + x.Offset / 100) : v + x.Offset) : Get(x.From),
                FileSensor x => file(x),
                AverageSensor x => Average(x, m, now, Get(x.From)),
                FlatCurve x => new(x.Y),
                LinearCurve x => Held(x, x.Hold, m, now, Get(x.From)) is { V: { } t } ? new(CurveMath.Linear(x, t)) : Get(x.From),
                GraphCurve x => Held(x, x.Hold, m, now, Get(x.From)) is { V: { } t } ? new(CurveMath.Graph(x.Points, t)) : Get(x.From),
                TriggerCurve x => Trigger(x, m, now, Get(x.From)),
                SyncCurve x => Sync(x, o),
                AutoCurve x => Auto(x, m, now, Get(x.From)),
                _ => Value.None("Peça desconhecida"),
            };
            if (o[id].V is { } bad && !double.IsFinite(bad)) o[id] = Value.None("A conta não fecha");
        }
        return o;
    }

    private static Value Mix(MixOp op, Value[] v, bool partial)
    {
        var ok = v.Where(x => x.V is not null).Select(x => x.V!.Value).ToArray();
        if (ok.Length == 0 || !partial && ok.Length < v.Length) return Value.None(v.First(x => x.V is null).Why ?? "Falta uma fonte");
        // Na subtração a primeira é a base: sem ela não há conta
        return partial && op == MixOp.Subtract && v[0].V is null ? Value.None(v[0].Why ?? "Falta a primeira fonte") : new(CurveMath.Mix(op, ok));
    }

    /// <summary>Média pelo tempo coberto, e não pela quantidade de leituras.</summary>
    private static Value Average(AverageSensor x, Memory m, long now, Value v)
    {
        var dt = m.LastAt >= 0 ? now - m.LastAt : 0;
        m.LastAt = now;
        if (v.V is { } c) m.Window.Enqueue((now, c, Math.Min(dt, 5000)));
        var from = now - x.WindowS * 1000L;
        while (m.Window.Count > 0 && m.Window.Peek().At <= from) m.Window.Dequeue();
        double sum = 0, cov = 0;
        foreach (var w in m.Window) { sum += w.V * w.Dt; cov += w.Dt; }
        if (m.Window.Count > 0 && cov >= x.WindowS * 1000.0 * x.MinCover) return new(sum / cov);
        return Value.None(v.V is null ? v.Why ?? "Sem leitura" : "Juntando leituras para a média");
    }

    private static Value Held(Node n, Hold? h, Memory m, long now, Value v)
    {
        if (v.V is not { } t) { m.PendingSince = -1; return v; } // a referência aceita fica: voltou a ler, continua dela
        if (h is null || m.Accepted is not { } a) { m.Accepted = t; return v; }
        var (lo, hi) = CurveMath.Ends(n);
        if (h.IgnoreAtEnds && (t <= lo || t >= hi)) { m.Accepted = t; m.PendingSince = -1; return v; }
        var side = t >= a + h.UpC && t > a ? 1 : t <= a - h.DownC && t < a ? -1 : 0;
        if (side == 0) { m.PendingSince = -1; return new(a); }
        if (m.PendingSince < 0 || side != m.Side) (m.PendingSince, m.Side) = (now, side);
        if (now - m.PendingSince < (side > 0 ? h.UpS : h.DownS) * 1000) return new(a);
        m.Accepted = t; m.PendingSince = -1;
        return v;
    }

    private static Value Trigger(TriggerCurve x, Memory m, long now, Value v)
    {
        if (v.V is not { } t) return v;
        // Entre as duas temperaturas fica como estava. Começando ali, vale a carga: é o lado seguro
        var load = t >= x.LoadC || t > x.IdleC && m.Load != false;
        if (m.Load is not { } was || load == was) (m.Load, m.PendingSince) = (load, -1);
        else
        {
            if (m.PendingSince < 0) m.PendingSince = now;
            if (now - m.PendingSince >= x.ResponseS * 1000) (m.Load, m.PendingSince) = (load, -1);
        }
        return new(m.Load.Value ? x.LoadY : x.IdleY);
    }

    private static Value Sync(SyncCurve x, Dictionary<string, Value> o) =>
        !o.TryGetValue("@" + x.Control, out var v) || v.V is not { } y ? Value.None(v.Why is { } w ? "O controle copiado: " + w : "O controle copiado não está sob comando") : new(x.Proportional ? y * (1 + x.Offset / 100) : y + x.Offset);

    private static Value Auto(AutoCurve x, Memory m, long now, Value v)
    {
        if (v.V is not { } t) return v;
        // Primeiro palpite: reta entre repouso e carga. Depois só passos
        if (m.Auto is not { } y) { m.Auto = y = x.MinY + (x.MaxY - x.MinY) * Math.Clamp((t - x.IdleC) / (x.LoadC - x.IdleC), 0, 1); m.AutoAt = now; return new(y); }
        var ms = x.ResponseS * 1000;
        if (t >= x.LoadC) { if (now - m.AutoAt >= ms) { y = t >= x.LoadC + 8 ? x.MaxY : y + x.Step; m.AutoAt = now; } }
        else if (t < x.LoadC - x.DeadC) { if (now - m.AutoAt >= ms * 2) { y = t <= x.IdleC ? x.MinY + Math.Max(0, (y - x.MinY) / 2 - x.Step / 2) : y - x.Step / 2; m.AutoAt = now; } }
        m.Auto = y = Math.Clamp(y, x.MinY, x.MaxY);
        return new(y);
    }
}
