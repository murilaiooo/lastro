namespace Lastro.Core.Thermal;

/// <summary>O que um perfil pediria com as leituras de agora, sem ativar. O que depende do tempo, como média e histerese, aparece sem essa parte.</summary>
public static class Preview
{
    /// <param name="read">Valor de agora de um sensor do PC, pela chave.</param>
    public static double? Eval(ThermalProfile p, Func<string, double?> read, string id, int depth = 0)
    {
        if (depth > 20) return null;
        if (p.Nodes.FirstOrDefault(n => n.Id == id) is not { } n) return read(id);
        double? Mix(MixOp op, string[] from, bool partial) { var v = from.Select(f => Eval(p, read, f, depth + 1)).ToArray(); var ok = v.OfType<double>().ToArray(); return ok.Length == 0 || !partial && ok.Length < v.Length ? null : CurveMath.Mix(op, ok); }
        double? On(string from, Func<double, double?> f) => Eval(p, read, from, depth + 1) is { } t ? f(t) : null;
        return n switch
        {
            MixSensor x => Mix(x.Op, x.From, x.AllowPartial), MixCurve x => Mix(x.Op, x.From, false), AverageSensor x => Eval(p, read, x.From, depth + 1), OffsetSensor x => On(x.From, t => x.Proportional ? t * (1 + x.Offset / 100) : t + x.Offset),
            LinearCurve x when x.T0 < x.T1 => On(x.From, t => CurveMath.Linear(x, t)), GraphCurve { Points.Length: > 0 } x => On(x.From, t => CurveMath.Graph(x.Points, t)), FlatCurve x => x.Y,
            TriggerCurve x => On(x.From, t => t > x.IdleC ? x.LoadY : x.IdleY),
            SyncCurve x => p.Channels.FirstOrDefault(c => c.Control == x.Control) is { Mode: ChannelMode.Curve, Curve: { } cv } && Eval(p, read, cv, depth + 1) is { } y ? x.Proportional ? y * (1 + x.Offset / 100) : y + x.Offset : null,
            _ => null,
        };
    }

    /// <summary>Velocidade pedida para uma ventoinha, em %. Nulo no automático, na curva em RPM e sem leitura.</summary>
    public static double? Pct(ThermalProfile p, Func<string, double?> read, Channel c) => c switch
    {
        { Mode: ChannelMode.Manual } => c.ManualPct,
        { Mode: ChannelMode.Curve, Rpm: false, Curve: { } id } => Eval(p, read, id) is { } y ? Math.Clamp(y + c.OffsetPct, c.AllowZero ? 0 : c.MinPct, c.MaxPct) : null,
        _ => null,
    };
}
