namespace Lastro.Core.Thermal;

public enum QuotaMode { Size = 0, Horizon = 1, Unlimited = 2 }
public enum QuotaAction { EvictOldest = 0, PauseHistory = 1 }
/// <summary>Resumo: some primeiro o que tem mais detalhe. Recente: some primeiro o que é mais antigo, em todas as camadas.</summary>
public enum EvictOrder { KeepSummary = 0, KeepRecent = 1 }

/// <summary>Limite do histórico térmico. Não mexe em nenhum outro dado.</summary>
/// <param name="QuotaBytes">Unidades decimais: 1 MB = 1.000.000. Nulo é sem limite de tamanho.</param>
/// <param name="HorizonDays">O que a pessoa pediu no modo por dias. Só recomenda: quem limita é QuotaBytes.</param>
public sealed record QuotaPolicy(QuotaMode Mode = QuotaMode.Size, long? QuotaBytes = 250_000_000, int HorizonDays = 90, QuotaAction Action = QuotaAction.EvictOldest, EvictOrder Order = EvictOrder.KeepSummary,
    int RawDays = 7, int MinuteDays = 90, int HourDays = 365, int? DayDays = null, int Revision = 1)
{
    public const long Smallest = 20_000_000, Largest = 100_000_000_000;
    public bool Valid => Enum.IsDefined(Mode) && Enum.IsDefined(Action) && Enum.IsDefined(Order) && (Mode == QuotaMode.Unlimited) == (QuotaBytes is null) && QuotaBytes is null or >= Smallest and <= Largest
        && HorizonDays is >= 1 and <= 3650 && RawDays is >= 1 and <= 30 && MinuteDays is >= 7 and <= 366 && HourDays is >= 30 and <= 3660 && DayDays is null or >= 365 and <= 36_600 && MinuteDays >= RawDays && HourDays >= MinuteDays;
    public int? Days(int tier) => tier switch { 0 => RawDays, 1 => MinuteDays, 2 => HourDays, _ => DayDays };
    /// <summary>Apaga algo que a política atual guardaria?</summary>
    public bool Shrinks(QuotaPolicy now) => (QuotaBytes ?? long.MaxValue) < (now.QuotaBytes ?? long.MaxValue) || RawDays < now.RawDays || MinuteDays < now.MinuteDays || HourDays < now.HourDays || (DayDays ?? int.MaxValue) < (now.DayDays ?? int.MaxValue);
}

/// <param name="Added">Bytes que entraram, por camada, por dia ligado (24 h de funcionamento).</param>
public sealed record FlowDay(long Date, long[] Added, long OnMs, int Sensors);

public enum Confidence { Initial = 0, Provisional = 1, Calibrated = 2 }

/// <param name="PerDay">Bytes por dia ligado, por camada: caso central.</param>
/// <param name="PerDayHigh">Caso conservador.</param>
/// <param name="Duty">Parte do calendário em que o PC ficou ligado.</param>
public sealed record Rate(double[] PerDay, double[] PerDayHigh, double Duty, double OnDays, Confidence Confidence, int Sensors);

public static class QuotaMath
{
    public const double Low = 0.9;

    /// <summary>F(D) = fixo + protegido + reserva + Σ taxa × min(D, prazo). Cada camada só cresce até o prazo dela.</summary>
    public static double Forecast(double days, double fixedBytes, IReadOnlyList<double> perDay, IReadOnlyList<double> caps, double eventsPerDay = 0)
    {
        var f = fixedBytes + eventsPerDay * days;
        for (var i = 0; i < perDay.Count; i++) f += perDay[i] * Math.Min(days, caps[i]);
        return f;
    }

    /// <summary>Tamanho com folga para a limpeza, no múltiplo de 10 MB acima.</summary>
    public static long Recommend(double forecast) => (long)Math.Ceiling(Math.Round(forecast / Low / 1e7, 9)) * 10_000_000;

    /// <summary>Quantos dias ligados cabem. Infinito quando todas as camadas param de crescer antes da cota.</summary>
    public static double Horizon(double quota, double fixedBytes, IReadOnlyList<double> perDay, IReadOnlyList<double> caps)
    {
        double left = quota * Low - fixedBytes, day = 0;
        if (left <= 0) return 0;
        foreach (var stop in caps.Distinct().Order().Append(double.PositiveInfinity).Distinct())
        {
            var rate = perDay.Where((_, i) => caps[i] > day).Sum();
            if (rate <= 0) return double.PositiveInfinity;
            var need = rate * (stop - day);
            if (need >= left) return day + left / rate;
            left -= need; day = stop;
        }
        return double.PositiveInfinity;
    }

    /// <summary>Até que idade cada camada chega com a cota cheia, na ordem em que a limpeza tira.</summary>
    public static double[] Reach(double quota, double fixedBytes, IReadOnlyList<double> perDay, IReadOnlyList<double> caps, EvictOrder order)
    {
        if (order == EvictOrder.KeepRecent) { var h = Horizon(quota, fixedBytes, perDay, caps); return [.. caps.Select(c => Math.Min(c, h))]; }
        var left = Math.Max(0, quota * Low - fixedBytes);
        var r = new double[perDay.Count];
        // O dia fica por último para sair: recebe espaço primeiro. Sem prazo, conta dez anos
        for (var i = perDay.Count - 1; i >= 0; i--)
        {
            r[i] = perDay[i] <= 0 ? caps[i] : Math.Min(caps[i], left / perDay[i]);
            left = Math.Max(0, left - perDay[i] * Math.Min(r[i], 3650));
        }
        return r;
    }

    private static double At(double[] sorted, double q) { var x = q * (sorted.Length - 1); var i = (int)x; return i + 1 < sorted.Length ? sorted[i] + (sorted[i + 1] - sorted[i]) * (x - i) : sorted[i]; }

    /// <summary>Taxa pelo que entrou, nunca pela diferença de tamanho: com a cota cheia, o tamanho não anda.</summary>
    /// <param name="sensors">Sensores de agora. Dia com outra quantidade não serve de base.</param>
    /// <param name="seed">Usada enquanto não há nem uma hora medida.</param>
    public static Rate Learn(IReadOnlyList<FlowDay> days, int sensors, double[] seed)
    {
        const double Day = 86_400_000;
        var l = days.Where(d => d.Sensors == sensors && d.OnMs >= 3_600_000).OrderByDescending(d => d.Date).Take(7).ToArray();
        var on = l.Sum(d => d.OnMs) / Day;
        if (l.Length == 0) return new(seed, [.. seed.Select(s => s * 1.3)], 1, 0, Confidence.Initial, sensors);
        var mid = new double[4]; var high = new double[4];
        for (var t = 0; t < 4; t++)
        {
            double[] x = [.. l.Select(d => d.Added[t] * Day / d.OnMs).Order()];
            // Camada que ainda não fechou bloco não é de graça: vale a semente
            if (x[^1] <= 0) { (mid[t], high[t]) = (seed[t], seed[t] * 1.3); continue; }
            mid[t] = At(x, .5); high[t] = l.Length < 3 ? x[^1] * 1.15 : At(x, .9);
        }
        return new(mid, high, Math.Clamp(on / l.Length, 0.01, 1), on, on >= 7 * .95 ? Confidence.Calibrated : on >= 1 ? Confidence.Provisional : Confidence.Initial, sensors);
    }
}

/// <summary>Bloco candidato a sair.</summary>
public sealed record BlockRef(long Id, int Tier, long T0, long T1, long Cost, bool Pinned);

public sealed record EvictPlan(IReadOnlyList<BlockRef> Out, long Freed, long Left, bool Blocked);

public static class Evictor
{
    /// <summary>
    /// Escolhe o que sai para a cota voltar a <paramref name="target"/>. Nunca toca no que está protegido, e nunca no último bloco de cada camada.
    /// Uma leitura só sai depois de existir o minuto que a resume; o minuto, depois da hora; a hora, depois do dia.
    /// </summary>
    /// <param name="rolled">Até que instante cada camada já foi resumida na seguinte.</param>
    public static EvictPlan Plan(IEnumerable<BlockRef> blocks, long used, long target, EvictOrder order, long[] rolled, int limit = 200)
    {
        var free = new List<BlockRef>(); var left = used;
        var by = blocks.GroupBy(b => b.Tier).ToDictionary(g => g.Key, g => g.OrderBy(b => b.T0).ToArray());
        IEnumerable<BlockRef> Can(int tier) => by.TryGetValue(tier, out var l) ? l.Take(l.Length - 1).Where(b => !b.Pinned && (tier == 3 || b.T1 <= rolled[tier])) : [];
        var line = order == EvictOrder.KeepSummary ? Enumerable.Range(0, 4).SelectMany(Can) : Enumerable.Range(0, 4).SelectMany(Can).OrderBy(b => b.T0).ThenBy(b => b.Tier);
        foreach (var b in line)
        {
            if (left <= target || free.Count >= limit) break;
            free.Add(b); left -= b.Cost;
        }
        return new(free, used - left, left, left > target && free.Count < limit);
    }
}
