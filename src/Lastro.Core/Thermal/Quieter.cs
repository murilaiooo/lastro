namespace Lastro.Core.Thermal;

/// <summary>
/// Versões mais silenciosas de um perfil. Só o meio das curvas desce: o começo, os mínimos de cada ventoinha e os últimos graus antes do topo ficam iguais,
/// então a temperatura em que tudo vai ao máximo nunca muda.
/// </summary>
public static class Quieter
{
    /// <summary>Quanto sobra da subida da curva, longe do topo.</summary>
    public const double Balanced = 0.75, Silent = 0.5;
    /// <summary>Até tantos graus abaixo do topo nada muda; daí até <see cref="Far"/> a redução entra aos poucos.</summary>
    public const double Near = 8, Far = 25;

    public static ThermalProfile Of(ThermalProfile p, double keep, string id, string name) =>
        keep >= 1 ? p with { Id = id, Name = name } : p with { Id = id, Name = name, Nodes = [.. p.Nodes.Select(n => n switch
        {
            GraphCurve { Points.Length: > 1 } g => g with { Points = Bend(g.Points, keep) },
            LinearCurve l when l.T1 - l.T0 > Near => new GraphCurve(l.Id, l.Name, l.From, Bend(Middle(l), keep), l.Hold),
            _ => n,
        })] };

    private static CurvePoint[] Middle(LinearCurve l) => [.. new[] { l.T0, l.T0 + (l.T1 - l.T0) / 3, l.T0 + (l.T1 - l.T0) * 2 / 3, l.T1 }.Append(l.T1 - Near).Where(t => t >= l.T0).Distinct().Order()
        .Select(t => new CurvePoint(Math.Round(t, 1), Math.Round(l.Y0 + (l.Y1 - l.Y0) * (t - l.T0) / (l.T1 - l.T0), 1)))];

    private static CurvePoint[] Bend(CurvePoint[] points, double keep)
    {
        var (top, low) = (points[^1].C, points[0].Y);
        // Curva que desce em algum trecho é escolha da pessoa: não há "mais silencioso" óbvio
        for (var i = 1; i < points.Length; i++) if (points[i].Y < points[i - 1].Y) return points;
        return [.. points.Select(q =>
        {
            var far = Math.Clamp((top - q.C - Near) / (Far - Near), 0, 1);
            // Parada é parada: quem começa a girar continua girando na mesma temperatura
            var from = low > 0 ? low : points.First(x => x.Y > 0 || x == points[^1]).Y;
            return q.Y <= from ? q : q with { Y = Math.Round(from + (q.Y - from) * (1 - (1 - keep) * far), 1) };
        })];
    }
}
