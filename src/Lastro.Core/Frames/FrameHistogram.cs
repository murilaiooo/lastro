namespace Lastro.Core.Frames;

/// <summary>
/// Contagem de quadros por faixa de tempo, em faixas de 1 % de largura, de 0,5 ms a 5 s.
/// Guarda um minuto em poucas centenas de bytes e soma minutos sem perder o percentil:
/// o 1 % baixo de uma partida inteira sai da soma das faixas, com erro de no máximo 1 %.
/// </summary>
public sealed class FrameHistogram
{
    public const double MinMs = 0.5, Step = 1.01;
    public static readonly int Buckets = (int)Math.Ceiling(Math.Log(10_000) / Math.Log(Step)) + 1;
    private static readonly double LogStep = Math.Log(Step);
    private readonly SortedDictionary<int, long> _counts = [];

    public long Count { get; private set; }

    public static int Bucket(double ms) => ms <= MinMs ? 0 : Math.Min(Buckets - 1, (int)(Math.Log(ms / MinMs) / LogStep));

    /// <summary>Meio geométrico da faixa: o valor que a faixa representa.</summary>
    public static double Value(int bucket) => MinMs * Math.Pow(Step, bucket + 0.5);

    public void Add(double ms, long n = 1) { var b = Bucket(ms); _counts[b] = _counts.GetValueOrDefault(b) + n; Count += n; }

    public void Add(FrameHistogram other) { foreach (var (b, n) in other._counts) { _counts[b] = _counts.GetValueOrDefault(b) + n; Count += n; } }

    /// <summary>Mesma regra de <see cref="FrameMath.Percentile"/>: posição ceil(p·n).</summary>
    public double? Percentile(double p)
    {
        if (Count == 0) return null;
        var rank = Math.Clamp((long)Math.Ceiling(p * Count), 1, Count);
        long seen = 0;
        foreach (var (b, n) in _counts) { seen += n; if (seen >= rank) return Value(b); }
        return Value(_counts.Keys.Last());
    }

    public double? Max => Count == 0 ? null : Value(_counts.Keys.Last());

    /// <summary>Formato: versão 1, depois pares (distância da faixa anterior, contagem), em varint.</summary>
    public byte[] Encode()
    {
        var o = new List<byte>(8 + _counts.Count * 3) { 1 };
        var last = 0;
        foreach (var (b, n) in _counts) { Var(o, (ulong)(b - last)); Var(o, (ulong)n); last = b; }
        return [.. o];
    }

    public static FrameHistogram Decode(ReadOnlySpan<byte> s)
    {
        var h = new FrameHistogram();
        h.MergeEncoded(s);
        return h;
    }

    // O acumulador pertence à consulta. Uma falha descarta o resumo inteiro.
    internal void MergeEncoded(ReadOnlySpan<byte> s)
    {
        if (s.Length == 0 || s[0] != 1) throw new FormatException("Histograma de quadros em formato desconhecido.");
        var (i, b) = (1, 0);
        while (i < s.Length)
        {
            var delta = Read(s, ref i);
            if (delta >= (ulong)(Buckets - b)) throw new FormatException("Faixa de quadros inválida.");
            b += (int)delta;
            var n = (long)Read(s, ref i);
            if (n <= 0 || n > long.MaxValue - Count) throw new FormatException("Histograma de quadros corrompido.");
            _counts[b] = _counts.GetValueOrDefault(b) + n;
            Count += n;
        }
    }

    private static void Var(List<byte> o, ulong v) { while (v >= 0x80) { o.Add((byte)(v | 0x80)); v >>= 7; } o.Add((byte)v); }

    private static ulong Read(ReadOnlySpan<byte> s, ref int i)
    {
        ulong v = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            if (i >= s.Length) throw new FormatException("Histograma de quadros cortado.");
            var x = s[i++];
            if (shift == 63 && x > 1) throw new FormatException("Inteiro de histograma inválido.");
            v |= (ulong)(x & 0x7f) << shift;
            if (x < 0x80) return v;
        }
        throw new FormatException("Histograma de quadros corrompido.");
    }
}

/// <summary>O que se grava de um minuto de jogo. Durações em microssegundos.</summary>
public sealed record FrameMinute(long AppId, long UtcMs, int Frames, long DurationUs, int NotShown, int Stutters, long StutterUs, string? PresentMode, byte[] Histogram);

/// <summary>Junta os quadros de um minuto. Os engasgos usam a mesma regra e a mesma janela de <see cref="FrameMath"/>, contínua entre minutos.</summary>
public sealed class FrameMinuteBuilder
{
    private readonly StutterCounter _stutter = new();
    private FrameHistogram _h = new();
    private readonly Dictionary<string, int> _modes = [];
    private int _frames, _notShown;
    private double _sum;

    public int Frames => _frames;

    public void Add(Frame f)
    {
        if (!(f.FrameMs > 0) || double.IsInfinity(f.FrameMs)) return;
        _frames++; _sum += f.FrameMs; _h.Add(f.FrameMs);
        if (f.DisplayedMs is null) _notShown++;
        if (f.PresentMode is { Length: > 0 } m) _modes[m] = _modes.GetValueOrDefault(m) + 1;
        _stutter.Add(f.FrameMs);
    }

    /// <summary>Fecha o minuto e zera a contagem. A janela de engasgos continua. Nulo sem quadros.</summary>
    public FrameMinute? Take(long appId, long utcMs)
    {
        if (_frames == 0) return null;
        var m = new FrameMinute(appId, utcMs, _frames, (long)Math.Round(_sum * 1000), _notShown, _stutter.Count, (long)Math.Round(_stutter.ExtraMs * 1000),
            _modes.Count == 0 ? null : _modes.MaxBy(x => x.Value).Key, _h.Encode());
        (_h, _frames, _notShown, _sum) = (new(), 0, 0, 0);
        _stutter.TakeCounts();
        _modes.Clear();
        return m;
    }

    /// <summary>Jogo trocado ou captura reiniciada: a janela de engasgos recomeça.</summary>
    public void Reset() { Take(0, 0); _stutter.Reset(); }

    /// <summary>Resumo de vários minutos, pelas mesmas regras do resumo exato. Percentis com erro de até 1 %.</summary>
    public static FrameSummary Summarize(IEnumerable<FrameMinute> minutes)
    {
        var h = new FrameHistogram();
        var modes = new Dictionary<string, int>();
        var (frames, us, notShown, stutters, stutterUs) = (0, 0L, 0, 0, 0L);
        foreach (var m in minutes)
        {
            h.MergeEncoded(m.Histogram);
            (frames, us, notShown, stutters, stutterUs) = (frames + m.Frames, us + m.DurationUs, notShown + m.NotShown, stutters + m.Stutters, stutterUs + m.StutterUs);
            if (m.PresentMode is { } p) modes[p] = modes.GetValueOrDefault(p) + m.Frames;
        }
        var mode = modes.Count == 0 ? null : modes.MaxBy(x => x.Value).Key;
        if (frames == 0 || us <= 0) return new(FrameMath.Method, 0, 0, null, null, null, null, null, null, 0, 0, notShown, mode);
        double? Fps(double? ms) => ms is > 0 ? 1000.0 / ms : null;
        var p99 = frames >= FrameMath.MinFramesLow1 ? h.Percentile(0.99) : null;
        return new(FrameMath.Method, frames, us / 1000.0, frames * 1_000_000.0 / us, Fps(p99),
            frames >= FrameMath.MinFramesLow01 ? Fps(h.Percentile(0.999)) : null, h.Percentile(0.5), p99, h.Max, stutters, stutterUs / 1000.0, notShown, mode);
    }
}
