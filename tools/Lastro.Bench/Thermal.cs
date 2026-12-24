#if !ANTES
using System.Diagnostics;
using Lastro.Contracts;
using Lastro.Core.Thermal;
using Lastro.Storage;

namespace Lastro.Bench;

/// <summary>Tamanho real por camada e tempo das consultas térmicas. Banco descartável, dados falsos: sensor de verdade pode comprimir melhor ou pior.</summary>
internal static class ThermalBench
{
    public static void Run(string dir, int sensors, int days)
    {
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) throw new InvalidOperationException("A pasta precisa estar vazia.");
        var db = Path.Combine(dir, "lastro.db");
        var end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 3_600_000 * 3_600_000;
        using var s = new Store(db);
        s.Transaction(() => s.SetThermalPolicy(new(QuotaMode.Unlimited, null), end));
        var pc = new FakePc(s, end - days * 86_400_000L - 60_000) { Sensors = sensors, RawDays = 2 };
        var clock = Stopwatch.StartNew();
        while (pc.Utc < end) s.Transaction(() => { for (var i = 0; i < 1800 && pc.Utc < end; i++) pc.Tick(); });
        s.Transaction(() => { s.ThermalFlush(); s.FlushRollUp(); });
        var t = s.ThermalStorage(dir);
        Console.WriteLine($"{sensors} sensores, {days} dias, enchimento em {clock.Elapsed.TotalSeconds:0} s");
        for (var k = 0; k < 4; k++) Console.WriteLine($"  camada {k}: {t.Blocks[k],6} blocos  {t.Cost[k] / 1e6,8:0.000} MB  {t.Cost[k] / (double)days / sensors,8:0} bytes por sensor por dia");
        Console.WriteLine($"  diário térmico no banco medido: {t.JournalBytes / 1e6:0.000} MB");
        Console.WriteLine($"  estimador: {t.Rate.Confidence}, {t.Rate.OnDays:0.00} dias ligados, {t.Rate.Sensors} sensores ativos");
        Console.WriteLine($"  taxas por camada, central: {string.Join(", ", t.Rate.PerDay.Select(n => (n / 1e6).ToString("0.000")))} MB/dia ligado");
        Console.WriteLine($"  taxas por camada, conservadora: {string.Join(", ", t.Rate.PerDayHigh.Select(n => (n / 1e6).ToString("0.000")))} MB/dia ligado");
        double[] defaultCaps = [7, 90, 365, double.PositiveInfinity];
        foreach (var age in new[] { 7, 30, 90, 365 })
        {
            var central = QuotaMath.Forecast(age, t.FixedCost, t.Rate.PerDay, defaultCaps);
            var high = QuotaMath.Forecast(age, t.FixedCost, t.Rate.PerDayHigh, defaultCaps);
            Console.WriteLine($"  projeção térmica para {age} dias, ligado 24 h: {central / 1e6:0.00}–{high / 1e6:0.00} MB (metadados incluídos; diário e backups fora)");
        }
        var ids = s.Sensors().Take(8).Select(x => x.Id).ToArray();
        foreach (var (name, step, count) in new[] { ("1 hora", 5, 720), ("1 dia", 60, 1440), ("período inteiro", days * 86_400 / 1000, 1000) })
        {
            var ms = new List<double>();
            for (var i = 0; i < 40; i++) { var w = Stopwatch.GetTimestamp(); s.ThermalSeries(new(ids, end - (long)step * count * 1000, step, count), end); ms.Add(Stopwatch.GetElapsedTime(w).TotalMilliseconds); }
            ms.Sort(); Console.WriteLine($"  consulta de {ids.Length} sensores, {name}: mediana {ms[20]:0.0} ms, p95 {ms[38]:0.0} ms");
        }
    }
}
#endif
