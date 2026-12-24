using System.Collections.Concurrent;

namespace Lastro.Core.Thermal;

public enum AlertKind { Above, Below, Stopped, NoReading }

/// <summary>Um aviso só, do começo ao fim. Não repete enquanto durar.</summary>
/// <param name="Limit">°C, RPM ou %, na unidade do sensor.</param>
/// <param name="Back">Quanto precisa voltar para acabar. Evita abre e fecha.</param>
/// <param name="ForS">Tempo seguido antes de avisar.</param>
public sealed record AlertRule(string Id, AlertKind Kind, string Sensor, double Limit = 0, double Back = 3, int ForS = 60, int Severity = 1, bool On = true)
{
    public bool Valid => Id is { Length: > 0 and <= 80 } && Sensor is { Length: > 0 and <= 300 } && Enum.IsDefined(Kind) && double.IsFinite(Limit) && Back is >= 0 and <= 1000 && ForS is >= 0 and <= 3600 && Severity is >= 0 and <= 2;
}

public sealed record AlertSpan(AlertRule Rule, long FromMs, long? ToMs, double? Peak);

public sealed class AlertEngine
{
    private sealed class State { public long Since = -1, SafeSince = -1; public AlertSpan? Open; }
    private readonly Dictionary<string, State> _s = [];
    private readonly ConcurrentDictionary<string, long> _silent = [];
    public AlertRule[] Rules { get; private set; } = [];
    public void Set(AlertRule[] rules)
    {
        Rules = [.. rules.Where(r => r.On && r.Valid).DistinctBy(r => r.Id)];
        foreach (var key in _s.Keys.Except(Rules.Select(r => r.Id)).ToArray())
        {
            _s.Remove(key);
            _silent.TryRemove(key, out _);
        }
    }

    public IReadOnlyList<AlertSpan> Open => [.. _s.Values.Where(x => x.Open is not null).Select(x => x.Open!)];
    public bool Silenced(string rule, long now) => _silent.TryGetValue(rule, out var until) && now < until;
    public void Silence(string rule, long until) { if (_s.ContainsKey(rule)) _silent[rule] = until; }

    /// <param name="read">Valor na unidade da tela. Nulo com motivo.</param>
    /// <returns>Avisos que começaram (sem fim) ou acabaram agora.</returns>
    public List<AlertSpan> Tick(long now, Func<string, (double? V, Quality Why)> read)
    {
        var o = new List<AlertSpan>();
        foreach (var r in Rules)
        {
            if (!_s.TryGetValue(r.Id, out var s)) _s[r.Id] = s = new();
            var (v, why) = read(r.Sensor);
            // Falta de leitura não é calor nem parada: só a regra de leitura olha para ela. Peça em repouso não conta
            bool? bad = r.Kind == AlertKind.NoReading ? v is null && why is not (Quality.Asleep or Quality.Paused) : v is not { } x ? null : r.Kind switch { AlertKind.Above => x >= r.Limit, AlertKind.Below => x <= r.Limit, _ => x <= 0 };
            if (s.Open is null)
            {
                if (bad != true) { s.Since = -1; continue; }
                if (s.Since < 0) s.Since = now;
                if (now - s.Since < r.ForS * 1000L) continue;
                s.Open = new(r, s.Since, null, v); s.SafeSince = -1; o.Add(s.Open);
                continue;
            }
            if (v is { } p) s.Open = s.Open with { Peak = r.Kind == AlertKind.Below ? Math.Min(s.Open.Peak ?? p, p) : Math.Max(s.Open.Peak ?? p, p) };
            var safe = r.Kind switch { AlertKind.Above => v < r.Limit - r.Back, AlertKind.Below => v > r.Limit + r.Back, AlertKind.Stopped => v > 0, _ => bad == false };
            if (!safe) { s.SafeSince = -1; continue; }
            if (s.SafeSince < 0) s.SafeSince = now;
            if (now - s.SafeSince < 10_000) continue;
            o.Add(s.Open with { ToMs = s.SafeSince });
            (s.Open, s.Since) = (null, -1);
        }
        return o;
    }
}
