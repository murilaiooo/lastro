namespace Lastro.Core.Frames;

/// <summary>Um quadro apresentado pelo jogo, como o PresentMon o descreve. Tempos em milissegundos.</summary>
/// <param name="CpuStartMs">Quando a CPU começou o quadro, desde o início da captura.</param>
/// <param name="FrameMs">Tempo desde a apresentação anterior (MsBetweenPresents).</param>
/// <param name="DisplayedMs">Quanto tempo ficou na tela. Nulo: não chegou à tela.</param>
public readonly record struct Frame(double CpuStartMs, double FrameMs, double? DisplayedMs, string? PresentMode);

/// <summary>Resumo de um trecho. Nulo quando não há quadros bastantes para o número valer.</summary>
/// <param name="Method">Versão das fórmulas. Muda quando uma fórmula muda (regra 10).</param>
/// <param name="DurationMs">Soma dos tempos de quadro: o tempo que os quadros cobrem.</param>
/// <param name="Low1Fps">1 % baixo: 1000 ÷ percentil 99 do tempo de quadro.</param>
/// <param name="Low01Fps">0,1 % baixo: 1000 ÷ percentil 99,9 do tempo de quadro.</param>
/// <param name="Stutters">Engasgos pela definição de <see cref="FrameMath.IsStutter"/>.</param>
/// <param name="StutterMs">Tempo além do esperado somado nos engasgos.</param>
/// <param name="NotShown">Quadros apresentados que não chegaram à tela.</param>
/// <param name="PresentMode">Modo de apresentação mais frequente no trecho.</param>
public sealed record FrameSummary(int Method, int Frames, double DurationMs, double? AvgFps, double? Low1Fps, double? Low01Fps,
    double? FrameMsP50, double? FrameMsP99, double? FrameMsMax, int Stutters, double StutterMs, int NotShown, string? PresentMode);

/// <summary>
/// As fórmulas de desempenho em jogo, num lugar só. Overlay, partidas, comparações e terminal usam estas.
/// Método 2, 17/12/2026 (o 1 contava cada quadro longo e deu 12 mil engasgos em 8 min de um jogo de ritmo irregular):
/// <list type="bullet">
/// <item>FPS médio = quadros ÷ tempo coberto. Não é a média dos FPS instantâneos, que pesaria demais os quadros rápidos.</item>
/// <item>Percentis por posição na lista ordenada (nearest-rank). 1 % baixo pede 100 quadros; 0,1 % baixo pede 1000.</item>
/// <item>Engasgo: quadro com 2,5 vezes a mediana dos 30 anteriores ou mais, e pelo menos 20 ms acima dela. Quadros longos seguidos contam como um engasgo só.</item>
/// <item>Método 3, 24/12/2026: e também 1,5 vez o percentil 90 dos últimos 30 quadros. Jogo que entrega dois quadros juntos e espera um longo (1, 1, 36 ms) tem ritmo, não engasgo:
/// o método 2 contava um terço dos quadros.</item>
/// </list>
/// </summary>
public static class FrameMath
{
    public const int Method = 3;
    public const int StutterWindow = 30;
    public const double StutterRatio = 2.5, StutterMinExtraMs = 20.0, StutterOverRhythm = 1.5;
    public const int MinFramesLow1 = 100, MinFramesLow01 = 1000;

    /// <summary>Valor na posição ceil(p·n) da lista ordenada.</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) throw new ArgumentException("Lista vazia.");
        var rank = (int)Math.Ceiling(p * sorted.Count);
        return sorted[Math.Clamp(rank, 1, sorted.Count) - 1];
    }

    public static bool IsStutter(double frameMs, double median) => median > 0 && frameMs >= median * StutterRatio && frameMs - median >= StutterMinExtraMs;

    /// <summary>Engasgo é raro por definição. Contagem acima de 2 % dos quadros veio de ritmo irregular lido pelo método 2: não vale, e a tela diz isso.</summary>
    public static int? Believable(int? stutters, double frames) => stutters > frames / 50 ? null : stutters;

    public static FrameSummary Summarize(IReadOnlyList<Frame> frames)
    {
        var times = new List<double>(frames.Count);
        var notShown = 0;
        var modes = new Dictionary<string, int>();
        var stutter = new StutterCounter();
        foreach (var f in frames)
        {
            if (!(f.FrameMs > 0) || double.IsInfinity(f.FrameMs)) continue; // primeiro quadro, ou leitura inválida
            times.Add(f.FrameMs);
            if (f.DisplayedMs is null) notShown++;
            if (f.PresentMode is { Length: > 0 } m) modes[m] = modes.GetValueOrDefault(m) + 1;
            stutter.Add(f.FrameMs);
        }
        var (stutters, stutterMs) = (stutter.Count, stutter.ExtraMs);
        var mode = modes.Count == 0 ? null : modes.MaxBy(x => x.Value).Key;
        if (times.Count == 0) return new(Method, 0, 0, null, null, null, null, null, null, 0, 0, notShown, mode);
        var sum = times.Sum();
        times.Sort();
        double Fps(double ms) => 1000.0 / ms;
        return new(Method, times.Count, sum, times.Count * 1000.0 / sum,
            times.Count >= MinFramesLow1 ? Fps(Percentile(times, 0.99)) : null,
            times.Count >= MinFramesLow01 ? Fps(Percentile(times, 0.999)) : null,
            Percentile(times, 0.5), times.Count >= MinFramesLow1 ? Percentile(times, 0.99) : null, times[^1], stutters, stutterMs, notShown, mode);
    }

    internal static double Median(IEnumerable<double> values)
    {
        var s = values.Order().ToArray();
        return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
    }
}

/// <summary>Conta engasgos pela regra de <see cref="FrameMath.IsStutter"/>. A janela e a sequência continuam entre chamadas.</summary>
public sealed class StutterCounter
{
    private readonly Queue<double> _window = new(FrameMath.StutterWindow);
    /// <summary>Os últimos 30 quadros, longos ou não: é o ritmo de verdade do jogo.</summary>
    private readonly double[] _all = new double[FrameMath.StutterWindow];
    private int _next;
    private bool _inside;

    public int Count { get; private set; }
    /// <summary>Tempo além da mediana, somado em todos os quadros longos.</summary>
    public double ExtraMs { get; private set; }

    public void Add(double frameMs)
    {
        if (_window.Count == FrameMath.StutterWindow)
        {
            Span<double> samples = stackalloc double[FrameMath.StutterWindow];
            var i = 0;
            foreach (var v in _window) samples[i++] = v;
            samples.Sort();
            var median = (samples[FrameMath.StutterWindow / 2 - 1] + samples[FrameMath.StutterWindow / 2]) / 2;
            var hit = FrameMath.IsStutter(frameMs, median) && frameMs >= Rhythm() * FrameMath.StutterOverRhythm;
            if (hit) { if (!_inside) Count++; ExtraMs += frameMs - median; }
            _inside = hit;
            // O quadro longo não entra na janela: senão um engasgo comprido puxaria a mediana para cima
            if (hit) { Remember(frameMs); return; }
            _window.Dequeue();
        }
        _window.Enqueue(frameMs); Remember(frameMs);
    }
    private void Remember(double ms) { _all[_next] = ms; _next = (_next + 1) % _all.Length; }
    private double Rhythm()
    {
        Span<double> s = stackalloc double[FrameMath.StutterWindow]; _all.CopyTo(s); s = s[..FrameMath.StutterWindow]; s.Sort();
        return s[(int)Math.Ceiling(.9 * FrameMath.StutterWindow) - 1];
    }

    /// <summary>Zera as contagens, mantendo a janela e a sequência.</summary>
    public void TakeCounts() { Count = 0; ExtraMs = 0; }

    public void Reset() { _window.Clear(); _inside = false; _next = 0; TakeCounts(); }
}

/// <summary>
/// Janela ao vivo para o overlay e as telas: FPS do último segundo e os últimos tempos de quadro para o gráfico.
/// Não guarda nada: quem grava é o resumo por segundo.
/// </summary>
public sealed class FrameWindow(int graphCapacity = 512)
{
    private readonly double[] _graph = new double[graphCapacity];
    private int _next, _count;
    private bool _lowDirty = true;
    private double? _low1;
    // Consultas repetidas sem quadros novos não ordenam novamente.
    public double? Low1Fps
    {
        get
        {
            if (!_lowDirty) return _low1;
            _lowDirty = false;
            if (_count < FrameMath.MinFramesLow1) return _low1 = null;
            Span<double> sorted = _count <= 1024 ? stackalloc double[_count] : new double[_count];
            _graph.AsSpan(0, _count).CopyTo(sorted);
            sorted.Sort();
            return _low1 = 1000.0 / sorted[(int)Math.Ceiling(.99 * _count) - 1];
        }
    }
    private readonly Queue<(double At, double Ms)> _second = new();
    private double _secondSum;

    public void Add(Frame f)
    {
        if (!(f.FrameMs > 0) || double.IsInfinity(f.FrameMs)) return;
        _lowDirty = true;
        _graph[_next] = f.FrameMs; _next = (_next + 1) % _graph.Length; _count = Math.Min(_count + 1, _graph.Length);
        _second.Enqueue((f.CpuStartMs, f.FrameMs)); _secondSum += f.FrameMs;
        while (_second.Count > 1 && _secondSum - _second.Peek().Ms >= 1000) _secondSum -= _second.Dequeue().Ms;
    }

    /// <summary>Quadros por segundo no último segundo coberto. Nulo antes de haver quadros.</summary>
    public double? Fps => _second.Count == 0 ? null : _second.Count * 1000.0 / _secondSum;

    /// <summary>Tempos de quadro do mais antigo para o mais novo.</summary>
    public double[] Graph()
    {
        var o = new double[_count];
        for (var i = 0; i < _count; i++) o[i] = _graph[(_next - _count + i + _graph.Length) % _graph.Length];
        return o;
    }
}
