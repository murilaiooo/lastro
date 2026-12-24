namespace Lastro.ChartProbe;

/// <summary>30 dias inventados, minuto a minuto, e os mesmos dias em degraus maiores. Nada aqui vem do PC.</summary>
internal sealed class Demo
{
    public const int Days = 30, N = Days * 1440;
    private readonly float[] _w = new float[N], _lo = new float[N], _hi = new float[N], _rx = new float[N], _tx = new float[N], _tg = new float[N], _tn = new float[N];
    private readonly Ground[] _g = new Ground[N];
    private readonly byte[] _u = new byte[N];
    private readonly List<Mark> _marks = [];
    public static readonly DateTime Origin = new(2026, 10, 16);

    public Demo()
    {
        var r = new Random(41);
        double tg = 33, tn = 34;
        for (var d = 0; d < Days; d++)
        {
            int up = 420 + r.Next(120), down = 1260 + r.Next(170), gameAt = 840 + r.Next(240), gameLen = r.Next(3) == 0 ? 0 : 60 + r.Next(120);
            var crash = d is 3 or 12 or 18 or 29 && gameLen > 0;
            int voidAt = d % 9 == 5 ? 700 : -1, dl = 600 + r.Next(600), dlLen = r.Next(40);
            for (var m = 0; m < 1440; m++)
            {
                var i = d * 1440 + m;
                var g = m < up || m >= down ? Ground.Off : Ground.On;
                if (crash && m >= gameAt + gameLen && m < gameAt + gameLen + 7) g = Ground.Lost;
                if (voidAt > 0 && m >= voidAt && m < voidAt + 22) g = Ground.Void;
                _g[i] = g;
                if (g != Ground.On) { _w[i] = _lo[i] = _hi[i] = _rx[i] = _tx[i] = _tg[i] = _tn[i] = float.NaN; tg = 30; tn = 30; continue; }
                var game = m >= gameAt && m < gameAt + gameLen;
                var idle = !game && (m / 37 + d) % 6 == 0;
                _u[i] = (byte)(game || !idle ? 1 : (m / 37 + d) % 12 == 0 ? 3 : 2);
                var load = m >= dl && m < dl + dlLen;
                var w = (game ? 262 : idle ? 72 : 104 + 18 * Math.Sin(m / 90.0)) * (.93 + r.NextDouble() * .14);
                _w[i] = (float)w; _lo[i] = (float)(w * (.78 + r.NextDouble() * .08)); _hi[i] = (float)Math.Min(335, w * (1.1 + r.NextDouble() * .25));
                _rx[i] = (float)(load ? 290 + r.NextDouble() * 90 : (game || idle ? 1 : 11) * r.NextDouble() * 2);
                _tx[i] = (float)(_rx[i] * .04 + r.NextDouble() * 2);
                tg += ((31 + (game ? 34 : 4)) - tg) * .2 + (r.NextDouble() - .5) * .5; tn += ((35 + (load ? 13 : 0)) - tn) * .15 + (r.NextDouble() - .5) * .3;
                _tg[i] = (float)tg; _tn[i] = (float)tn;
            }
            _marks.Add(new(d * 1440 + up, 'i', ""));
            if (crash) _marks.Add(new(d * 1440 + gameAt + gameLen, 'x', "Desligamento inesperado"));
        }
    }

    public Step Step(int seconds, string label)
    {
        var k = seconds / 60.0;
        if (seconds <= 60)
        {
            // Degraus finos repetem o minuto: o protótipo mede desenho, não dado
            var per = 60 / seconds;
            long I(long u) => u < 0 || u >= (long)N * per ? -1 : u / per;
            Func<long, float> F(float[] a) => u => I(u) is >= 0 and var i ? a[i] : float.NaN;
            return new(seconds, label, Lanes(F(_w), F(_lo), F(_hi), F(_rx), F(_tx), F(_tg), F(_tn)),
                u => I(u) is >= 0 and var i ? _g[i] : Ground.Future, u => I(u) is >= 0 and var i ? _u[i] : (byte)0,
                [.. _marks.Select(m => m with { Unit = m.Unit * per })], (long)N * per);
        }
        var s = seconds / 60; var n = N / s;
        float[] Agg(float[] a, Func<float, float, float> f, bool mean)
        {
            var o = new float[n];
            for (var i = 0; i < n; i++)
            {
                float v = float.NaN; var c = 0;
                for (var j = i * s; j < (i + 1) * s; j++) if (!float.IsNaN(a[j])) { v = c == 0 ? a[j] : f(v, a[j]); c++; }
                o[i] = c == 0 ? float.NaN : mean ? v / c : v;
            }
            return o;
        }
        static float Sum(float a, float b) => a + b;
        Func<long, float> G(float[] a) => u => u >= 0 && u < n ? a[u] : float.NaN;
        var g = new Ground[n]; var us = new byte[n];
        for (var i = 0; i < n; i++)
        {
            var span = Enumerable.Range(i * s, s);
            g[i] = span.Any(j => _g[j] == Ground.On) ? Ground.On : _g[i * s];
            us[i] = span.Max(j => _g[j] == Ground.On ? (byte)(4 - _u[j]) : (byte)0) is > 0 and var z ? (byte)(4 - z) : (byte)0;
        }
        return new(seconds, label, Lanes(G(Agg(_w, Sum, true)), G(Agg(_lo, Math.Min, false)), G(Agg(_hi, Math.Max, false)), G(Agg(_rx, Sum, true)), G(Agg(_tx, Sum, true)), G(Agg(_tg, Sum, true)), G(Agg(_tn, Sum, true))),
            u => u >= 0 && u < n ? g[u] : Ground.Future, u => u >= 0 && u < n ? us[u] : (byte)0,
            [.. _marks.Where(m => m.Kind == 'x' || s < 10).Select(m => m with { Unit = m.Unit / s, Text = s > 1 ? "" : m.Text })], n);
    }

    private static Lane[] Lanes(Func<long, float> w, Func<long, float> lo, Func<long, float> hi, Func<long, float> rx, Func<long, float> tx, Func<long, float> tg, Func<long, float> tn) =>
    [
        new("Eventos", LaneKind.Events, 28, "", 0, 1, [], []),
        new("Uso", LaneKind.Use, 84, "", 0, 1, [], []),
        new("Energia", LaneKind.Line, 176, "W", 0, 340, [100, 200, 300], [new(w, lo, hi, p => p.En)]) { Note = "CPU + GPU" },
        new("Rede", LaneKind.Mirror, 128, "Mbit/s", 0, 400, [0, 100, 400], [new(rx, null, null, p => p.Net), new(tx, null, null, p => p.Net)]) { Note = "escala em raiz" },
        new("Temperatura", LaneKind.Line, 104, "°C", 20, 80, [40, 60], [new(tg, null, null, p => p.Maq), new(tn, null, null, p => p.Ctl)]) { Note = "GPU e NVMe" },
    ];
}
