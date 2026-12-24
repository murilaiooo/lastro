namespace Lastro.Core;

/// <summary>Um ponto do traço: o valor desenhado e o menor e o maior das leituras que ele resume.</summary>
public readonly record struct Knot(double X, double Y, double Low, double High);

/// <summary>
/// Curva suave que não inventa: passa por todos os pontos e nunca sobe acima nem desce abaixo dos vizinhos
/// (Hermite cúbica monótona, Fritsch e Carlson, 1980). Muda o traço, nunca o número.
/// </summary>
public static class Smooth
{
    /// <summary>
    /// Junta leituras mais próximas que <paramref name="every"/>. O traço usa a média de cada grupo, e a faixa guarda o menor e o maior.
    /// A leitura mais alta e a mais baixa do trecho ficam no próprio traço, no instante em que aconteceram. O primeiro e o último ponto não mudam.
    /// </summary>
    public static Knot[] Group(IReadOnlyList<(double X, double Y)> p, double every)
    {
        if (p.Count < 3 || every <= 0 || (p[^1].X - p[0].X) / (p.Count - 1) >= every) return [.. p.Select(q => new Knot(q.X, q.Y, q.Y, q.Y))];
        int top = 0, low = 0; for (var i = 1; i < p.Count; i++) { if (p[i].Y > p[top].Y) top = i; if (p[i].Y < p[low].Y) low = i; }
        var l = new List<Knot> { new(p[0].X, p[0].Y, p[0].Y, p[0].Y) };
        for (var i = 1; i < p.Count - 1;)
        {
            var a = i; var end = Math.Floor((p[i].X - p[0].X) / every) + 1; double sx = 0, sy = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (; i < p.Count - 1 && (i == a || (p[i].X - p[0].X) / every < end); i++) { sx += p[i].X; sy += p[i].Y; min = Math.Min(min, p[i].Y); max = Math.Max(max, p[i].Y); }
            var pin = top >= a && top < i ? top : low >= a && low < i ? low : -1;
            // O mais alto e o mais baixo no mesmo grupo: os dois ficam, na ordem em que vieram
            if (top >= a && top < i && low >= a && low < i && top != low) foreach (var k in new[] { Math.Min(top, low), Math.Max(top, low) }) l.Add(new(p[k].X, p[k].Y, min, max));
            else l.Add(pin >= 0 ? new(p[pin].X, p[pin].Y, min, max) : new(sx / (i - a), sy / (i - a), min, max));
        }
        l.Add(new(p[^1].X, p[^1].Y, p[^1].Y, p[^1].Y)); return [.. l];
    }

    /// <summary>A inclinação em cada ponto. X sempre crescente.</summary>
    public static double[] Slopes(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        var n = x.Length; var m = new double[n]; if (n < 2) return m;
        var d = new double[n - 1]; for (var i = 0; i < n - 1; i++) d[i] = x[i + 1] > x[i] ? (y[i + 1] - y[i]) / (x[i + 1] - x[i]) : 0;
        (m[0], m[^1]) = (d[0], d[^1]);
        for (var i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
        for (var i = 0; i < n - 1; i++)
        {
            if (d[i] == 0) { m[i] = m[i + 1] = 0; continue; }
            double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b; if (s <= 9) continue;
            var t = 3 / Math.Sqrt(s); (m[i], m[i + 1]) = (t * a * d[i], t * b * d[i]);
        }
        return m;
    }
}
