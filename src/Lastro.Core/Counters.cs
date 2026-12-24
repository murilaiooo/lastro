namespace Lastro.Core;

/// <summary>Leitura absoluta de um contador. <paramref name="Ms"/> é o tempo do PC (interrupt time), nunca a hora civil.</summary>
public readonly record struct CounterReading(long Ms, long Value);

public enum DeltaKind
{
    /// <summary>Primeira leitura do segmento. Não há delta.</summary>
    Start,
    /// <summary>Espaçamento até 2,5 vezes a cadência. Pode ser repartido entre minutos.</summary>
    Normal,
    /// <summary>Lacuna: total conhecido, distribuição desconhecida.</summary>
    Bulk,
    /// <summary>O contador caiu. Segmento novo, sem delta.</summary>
    Decrease,
    /// <summary>Maior que o fisicamente possível. Segmento novo, sem delta.</summary>
    Implausible,
}

/// <param name="LowerBound">O contador pode ter dado voltas sem ser visto. O valor é "pelo menos".</param>
public readonly record struct CounterDelta(DeltaKind Kind, long FromMs, long ToMs, long Amount, bool LowerBound);

/// <param name="CadenceMs">Cadência combinada da fonte.</param>
/// <param name="MaxPerSecond">Trava contra valor absurdo, em unidades do contador por segundo.</param>
/// <param name="WrapAmount">Tamanho da volta do registro físico, ou nulo se não há volta conhecida.</param>
public sealed record CounterRules(long CadenceMs, double MaxPerSecond, double? WrapAmount = null);

/// <summary>Transforma leituras absolutas em deltas. Regras em ANALYTICS_ENGINE.md, "Contadores".</summary>
public sealed class CounterTracker(CounterRules rules)
{
    private CounterReading? _last;

    /// <summary>Partida, volta da suspensão, reinício de driver ou troca de dispositivo.</summary>
    public void BreakSegment() => _last = null;

    /// <param name="cadenceMs">Cadência combinada neste momento, se for diferente da normal.</param>
    public CounterDelta Next(CounterReading now, long? cadenceMs = null)
    {
        if (_last is not { } prev)
        {
            _last = now;
            return new(DeltaKind.Start, now.Ms, now.Ms, 0, false);
        }
        if (now.Ms <= prev.Ms)
            throw new ArgumentOutOfRangeException(nameof(now), "O tempo do PC tem de crescer.");

        _last = now;
        var dt = now.Ms - prev.Ms;
        var amount = now.Value - prev.Value;
        if (amount < 0) return new(DeltaKind.Decrease, prev.Ms, now.Ms, 0, false);
        if (amount > 1.1 * rules.MaxPerSecond * dt / 1000.0) return new(DeltaKind.Implausible, prev.Ms, now.Ms, 0, false);
        var kind = dt * 2 <= (cadenceMs ?? rules.CadenceMs) * 5 ? DeltaKind.Normal : DeltaKind.Bulk;
        var mayWrap = rules.WrapAmount is { } w && dt / 1000.0 > w / rules.MaxPerSecond;
        return new(kind, prev.Ms, now.Ms, amount, mayWrap);
    }
}

public static class Apportion
{
    /// <summary>
    /// Reparte <paramref name="amount"/> em proporção a <paramref name="weights"/>, em inteiros cuja soma é exata (maior resto).
    /// Empate vai para a parte mais antiga.
    /// </summary>
    public static long[] ByWeight(long amount, ReadOnlySpan<long> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Int128 total = 0;
        foreach (var w in weights)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(w, nameof(weights));
            total += w;
        }
        if (total == 0) throw new ArgumentException("Sem peso para repartir.", nameof(weights));

        var parts = new long[weights.Length];
        var rest = new (Int128 Remainder, int Index)[weights.Length];
        long given = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            var (q, r) = Int128.DivRem((Int128)amount * weights[i], total);
            parts[i] = (long)q;
            given += parts[i];
            rest[i] = (r, i);
        }
        Array.Sort(rest, static (a, b) => a.Remainder != b.Remainder ? b.Remainder.CompareTo(a.Remainder) : a.Index.CompareTo(b.Index));
        for (var i = 0; i < amount - given; i++) parts[rest[i].Index]++;
        return parts;
    }
}

/// <summary>Chave de tempo do PC: boot_id * 2^36 + interrupt_ms. Ver DATABASE_DESIGN.md, "Tempo".</summary>
public static class PcTime
{
    public const int MsBits = 36;
    public const long MsMask = (1L << MsBits) - 1;
    public const long MaxBootId = (1L << 27) - 1;

    public static long Key(long bootId, long interruptMs)
    {
        if (bootId is < 1 or > MaxBootId) throw new ArgumentOutOfRangeException(nameof(bootId));
        if (interruptMs is < 0 or > MsMask) throw new ArgumentOutOfRangeException(nameof(interruptMs));
        return (bootId << MsBits) | interruptMs;
    }

    public static (long BootId, long InterruptMs) Split(long key) => (key >> MsBits, key & MsMask);
}
