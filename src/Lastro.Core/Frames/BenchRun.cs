namespace Lastro.Core.Frames;

/// <summary>
/// Uma medição de benchmark: todos os quadros de um trecho escolhido, sem histograma, para o número exato.
/// Começa e para pelo atalho, ou para sozinha no tempo escolhido. Guarda no máximo 30 min.
/// </summary>
public sealed class BenchRun(long appId, string name, int pid, long startMs, long startUtcMs, int limitS)
{
    public const int MaxSeconds = 1800;
    public const int TimelinePoints = 600;
    private readonly List<Frame> _frames = new(16_384);
    private double _sumMs;

    public long AppId => appId;
    public string Name => name;
    public int Pid => pid;
    public long StartMs => startMs;
    public long StartUtcMs => startUtcMs;
    /// <summary>Zero: até a pessoa parar (ou 30 min).</summary>
    public int LimitS => limitS;
    public int Count => _frames.Count;

    public void Add(Frame f) { if (f.FrameMs > 0 && !double.IsInfinity(f.FrameMs)) { _frames.Add(f); _sumMs += f.FrameMs; } }

    /// <summary>Acabou pelo tempo: o tempo coberto pelos quadros chegou ao pedido, ou passou dos 30 min.</summary>
    public bool Due(long nowMs) => (limitS > 0 && _sumMs >= limitS * 1000.0) || nowMs - startMs >= MaxSeconds * 1000L;

    public FrameSummary Summary() => FrameMath.Summarize(_frames);

    /// <summary>Até 600 pontos: o maior tempo de quadro de cada fatia, para o gráfico de comparação mostrar os picos.</summary>
    public float[] Timeline()
    {
        var n = _frames.Count;
        if (n == 0) return [];
        var points = Math.Min(TimelinePoints, n);
        var o = new float[points];
        for (var i = 0; i < points; i++)
        {
            int a = (int)((long)i * n / points), b = (int)((long)(i + 1) * n / points);
            var max = 0.0;
            for (var j = a; j < b; j++) max = Math.Max(max, _frames[j].FrameMs);
            o[i] = (float)Math.Round(max, 2);
        }
        return o;
    }
}
