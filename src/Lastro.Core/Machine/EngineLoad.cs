namespace Lastro.Core.Machine;

/// <summary>
/// Uso da placa de vídeo pelos contadores do Windows, para placas sem biblioteca própria aqui: soma o tempo de todos os programas em cada motor e fica com o motor mais ocupado.
/// É a mesma ideia do Gerenciador de Tarefas.
/// </summary>
public sealed class EngineLoad
{
    private Dictionary<(int Pid, string Engine), long>? _last; private long _at;
    public long? Step(Dictionary<(int Pid, string Engine), long> now100ns, long ms)
    {
        var (last, at) = (_last, _at); (_last, _at) = (now100ns, ms);
        if (last is null || ms - at is <= 0 or > 60_000) return null;
        var sum = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (k, v) in now100ns)
            if (last.TryGetValue(k, out var before) && v > before) sum[k.Engine] = sum.GetValueOrDefault(k.Engine) + v - before;
        return sum.Count == 0 ? 0 : Math.Clamp((long)Math.Round(sum.Values.Max() / 100.0 / (ms - at)), 0, 100);
    }
}
