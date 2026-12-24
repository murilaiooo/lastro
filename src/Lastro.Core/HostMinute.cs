namespace Lastro.Core;

/// <summary>Colunas de medida de host_min, host_hour e host_day, na ordem do esquema. Um teste confere com schema_v1.sql.</summary>
public enum Host
{
    awake_ms, asleep_ms, input_ms, present_ms, noinput_ms, locked_ms, nosession_ms, agentlost_ms,
    cpu_mj, cpu_cov_ms, cpu_mw_min, cpu_mw_max, cpu_win_ms,
    gpu_mj, gpu_cov_ms, gpu_mw_min, gpu_mw_max, gpu_win_ms,
    both_cpu_mj, both_gpu_mj, both_cov_ms, away_both_mj, away_both_cov_ms,
    load_cov_ms, cpu_busy_ms, cpu_busy_pm_max, ram_mib_ms, ram_mib_max, commit_mib_max,
    gpu_busy_ms, gpu_busy_pm_max, vram_mib_max,
    gpu_c10_ms, gpu_c10_max, gpu_fan_pm_ms, gpu_thr_power_ms, gpu_thr_thermal_ms, gpu_thr_other_ms,
    net_cov_ms, rx_b, tx_b, rx_bps_max, tx_bps_max,
}

public static class HostColumns
{
    public static readonly Host[] All = Enum.GetValues<Host>();

    /// <summary>Colunas em que zero é um valor verdadeiro: tempos e coberturas. As outras nascem ausentes.</summary>
    public static bool IsRequired(Host c) => c <= Host.agentlost_ms || c.ToString().EndsWith("cov_ms", StringComparison.Ordinal);

    /// <summary>"sum", "min" ou "max", ao juntar minutos. Regra em DATABASE_DESIGN.md, "Agregação".</summary>
    public static string Aggregate(string column) =>
        column.EndsWith("_min", StringComparison.Ordinal) ? "min"
        : column.EndsWith("_max", StringComparison.Ordinal) || column.EndsWith("_win_ms", StringComparison.Ordinal) ? "max"
        : "sum";
}

public sealed class MinuteRow(long startMs, long utcMs, int epochId)
{
    private readonly long?[] _v = [.. HostColumns.All.Select(c => HostColumns.IsRequired(c) ? 0L : (long?)null)];

    public long StartMs => startMs;
    public long UtcMs => utcMs;
    public int EpochId => epochId;
    public long EndMs { get; internal set; }
    public long LenMs => EndMs - startMs;
    /// <summary>bit0 parcial, bit1 hora incerta, bit2 jogo.</summary>
    public int Flags { get; internal set; }

    public long? this[Host c] { get => _v[(int)c]; internal set => _v[(int)c] = value; }
    internal void Add(Host c, long x) => _v[(int)c] = (_v[(int)c] ?? 0) + x;
    internal void Max(Host c, long x) => _v[(int)c] = _v[(int)c] is { } o && o > x ? o : x;
    internal void Min(Host c, long x) => _v[(int)c] = _v[(int)c] is { } o && o < x ? o : x;

    // Trechos cobertos, para achar o tempo em que CPU e GPU tinham leitura juntas
    internal readonly List<(long From, long To, long Mj)> CpuSpans = [], GpuSpans = [];
    internal readonly List<(long From, long To)> Away = [];

    internal void Finish()
    {
        double cpu = 0, gpu = 0, away = 0;
        long cov = 0, awayCov = 0;
        foreach (var c in CpuSpans)
            foreach (var g in GpuSpans)
            {
                long a = Math.Max(c.From, g.From), b = Math.Min(c.To, g.To);
                if (b <= a) continue;
                double pc = c.Mj / (double)(c.To - c.From), pg = g.Mj / (double)(g.To - g.From);
                cov += b - a; cpu += pc * (b - a); gpu += pg * (b - a);
                foreach (var w in Away)
                {
                    var o = Math.Min(b, w.To) - Math.Max(a, w.From);
                    if (o > 0) { awayCov += o; away += (pc + pg) * o; }
                }
            }
        this[Host.both_cov_ms] = cov;
        this[Host.away_both_cov_ms] = awayCov;
        if (cov > 0)
        {
            // Cobertura igual à da fonte: o valor é o dela, sem arredondar
            this[Host.both_cpu_mj] = cov == this[Host.cpu_cov_ms] ? this[Host.cpu_mj] : (long)Math.Round(cpu);
            this[Host.both_gpu_mj] = cov == this[Host.gpu_cov_ms] ? this[Host.gpu_mj] : (long)Math.Round(gpu);
        }
        if (awayCov > 0) this[Host.away_both_mj] = (long)Math.Round(away);
        else if (cov > 0) this[Host.away_both_mj] = 0;
    }
}
