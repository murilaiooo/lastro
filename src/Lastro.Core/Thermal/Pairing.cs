namespace Lastro.Core.Thermal;

public sealed record PairingCandidate(string Key, string Name, double DeltaRpm);
public sealed record PairingResult(PairingCandidate[] Candidates);

/// <summary>Compara os patamares alto, baixo e alto, sem gravar uma associação automaticamente.</summary>
public sealed class PairingProbe(ControlDescriptor control, IControlWriter writer, IReadOnlyList<SensorDescriptor> sensors)
{
    private readonly Dictionary<string, List<long>>[] _samples = [new(), new(), new()];
    private readonly Dictionary<string, long> _lastSample = [];
    private int _stage = -1;
    private long _stageAt, _lastWrite;
    private double _duty;
    private bool _attempted;
    public string Control => control.Key;
    public bool Running { get; private set; } = true;
    public string? Error { get; private set; }
    public PairingResult? Result { get; private set; }
    public double Progress => Running ? Math.Max(0, _stage) / 3.0 : 1;
    public string Step => !Running ? Error ?? "Comparação concluída" : _stage switch
    {
        0 => "Medindo a rotação no patamar alto",
        1 => "Procurando qual medidor desacelera",
        2 => "Conferindo quais medidores voltam a acelerar",
        _ => "Preparando o pareamento",
    };

    public void Cancel(string reason = "Cancelado") => Finish(reason);

    public void Tick(long now, IReadOnlyDictionary<string, SensorReading> readings, double? hottest)
    {
        if (!Running) return;
        if (hottest is not (< 80) || now - _lastWrite >= ControlEngine.LeaseMs && _attempted)
        {
            Finish("Leitura térmica ausente, temperatura alta ou comunicação interrompida");
            return;
        }
        if (_stage < 0) { Start(0, now); return; }
        if (now - _lastWrite >= 1000 && !Write(now)) return;
        var span = now - _stageAt;
        if (span >= 3000)
            foreach (var sensor in sensors)
            {
                if (!readings.TryGetValue(sensor.Key, out var r) || r is not { Value: >= 0 and < 30_000, Why: Quality.Good } ||
                    now - r.AtMs is < 0 or > 2000 || r.AtMs < _stageAt + 3000 || _lastSample.GetValueOrDefault(sensor.Key, -1) >= r.AtMs)
                    continue;
                _lastSample[sensor.Key] = r.AtMs;
                if (!_samples[_stage].TryGetValue(sensor.Key, out var list)) _samples[_stage][sensor.Key] = list = [];
                if (list.Count < 12) list.Add(r.Value.Value);
            }
        if (span < 7500) return;
        if (_stage < 2) { Start(_stage + 1, now); return; }

        var candidates = new List<PairingCandidate>();
        foreach (var sensor in sensors)
        {
            if (_samples.Any(stage => !stage.TryGetValue(sensor.Key, out var list) || list.Count < 3)) continue;
            var high1 = Median(_samples[0][sensor.Key]);
            var low = Median(_samples[1][sensor.Key]);
            var high2 = Median(_samples[2][sensor.Key]);
            var delta = Math.Min(high1, high2) - low;
            if (delta >= Math.Max(100, low * .12) && Math.Abs(high1 - high2) <= Math.Max(75, delta * .35))
                candidates.Add(new(sensor.Key, $"{sensor.Hardware} · {sensor.Name}", delta));
        }
        Result = new([.. candidates.OrderByDescending(c => c.DeltaRpm).ThenBy(c => c.Key, StringComparer.Ordinal)]);
        Finish(null);
    }

    private static double Median(List<long> values)
    {
        values.Sort();
        return (values[(values.Count - 1) / 2] + values[values.Count / 2]) / 2.0;
    }

    private void Start(int stage, long now)
    {
        _stage = stage;
        _stageAt = now;
        var lower = Math.Max(Math.Max(control.MinPct, 40), control.MaxPct - 30);
        if (control.Blocked is not null || control.MaxPct - lower < 15 || sensors.Count == 0)
        {
            Finish("Não há patamar seguro ou tacômetro para comparar");
            return;
        }
        _duty = stage == 1 ? lower : control.MaxPct;
        Write(now);
    }

    private bool Write(long now)
    {
        _attempted = true;
        try
        {
            if (writer.Set(control.Key, _duty, ControlEngine.LeaseMs) == WriteOutcome.Done)
            {
                _lastWrite = now;
                return true;
            }
        }
        catch (Exception) { /* A saída abaixo solicita devolução. */ }
        Finish("A peça não confirmou o comando");
        return false;
    }

    private void Finish(string? reason)
    {
        if (!Running) return;
        Running = false;
        Error = reason;
        if (!_attempted) return;
        try { if (writer.Release(control.Key)) return; }
        catch (Exception) { /* A recuperação do empréstimo pertence ao componente. */ }
        Result = null;
        Error = (reason is null ? "" : reason + ". ") + "O firmware não confirmou a devolução";
    }
}
