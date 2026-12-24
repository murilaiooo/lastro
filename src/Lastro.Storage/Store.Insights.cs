using System.Text.Json;
using Lastro.Contracts;

namespace Lastro.Storage;

/// <summary>
/// Avisos automáticos (Fase 5). Regras fixas, com versão, sobre o que já está gravado. Sem modelo, sem nuvem.
/// Cada aviso diz o que foi visto e onde olhar, nunca a causa. O mesmo aviso não volta antes de 7 dias.
/// </summary>
public sealed partial class Store
{
    private const long DayMs = 86_400_000;
    private static readonly JsonSerializerOptions InsightJson = new(JsonSerializerDefaults.Web);

    private sealed record InsightBody(string Key, int Severity, string Title, string Text, string Go, int Version);

    /// <summary>Roda as regras e grava os avisos novos. Dentro da transação do gravador. Devolve quantos entraram.</summary>
    public int RunInsights(long now)
    {
        var found = new List<(string Rule, InsightBody Body)>();
        var week = new RangeRequest(now - 7 * DayMs, now);
        var events = Events(new(now - 30 * DayMs, now));

        // R1: driver de vídeo reiniciando
        var resets = events.Where(e => e.Kind == "gpu_reset" && e.UtcMs >= week.FromUtcMs).Sum(e => e.Count);
        if (resets >= 2)
            found.Add(("gpu-reset", new($"semana-{now / (7 * DayMs)}", 1, $"O driver de vídeo reiniciou {resets} vezes nesta semana",
                "O Windows reiniciou o driver porque a placa parou de responder. Veja em Saúde do sistema o que estava na frente e a temperatura em cada vez.", "Saúde do sistema", 1)));

        // R2: desligamentos inesperados
        var crashes = events.Count(e => e.Kind == "crash");
        if (crashes >= 2)
            found.Add(("crash", new($"mes-{now / (30 * DayMs)}-{crashes}", 2, $"{crashes} desligamentos inesperados em 30 dias",
                "O PC parou sem desligar normalmente mais de uma vez. Em cada um, Saúde do sistema mostra os números de antes da queda.", "Saúde do sistema", 1)));

        // R3: o mesmo programa fechando com erro
        foreach (var g in events.Where(e => e.Kind == "app_crash" && e.UtcMs >= week.FromUtcMs).GroupBy(e => e.Title).Where(g => g.Sum(e => e.Count) >= 3))
            found.Add(("app-crash", new($"{g.Key}-{now / (7 * DayMs)}", 1, $"{System.Text.RegularExpressions.Regex.Replace(g.Key.Replace(" fechou com erro", ""), @" \(\d+ vezes\)$", "")} fechou com erro {g.Sum(e => e.Count)} vezes nesta semana",
                "Veja o módulo de cada erro em Saúde do sistema, em Todos os eventos. Módulo do próprio programa aponta para ele; de driver, para o driver.", "Saúde do sistema", 1)));

        // R4: jogo limitado pela temperatura
        var games = Games(week);
        foreach (var g in games.Where(g => g.PlayedMs >= 10 * 60_000 && g.ThermalLimitMs >= g.PlayedMs / 10).GroupBy(g => g.AppId).Select(x => x.First()))
            found.Add(("thermal-limit", new($"{g.AppId}-{now / (7 * DayMs)}", 1, $"{g.Name} rodou limitado pela temperatura",
                $"A placa de vídeo reduziu a velocidade por calor em {Time(g.ThermalLimitMs)} de {Time(g.PlayedMs)} de jogo. Ventilação, curva das ventoinhas e poeira são o primeiro lugar para olhar.", "Temperaturas", 1)));

        // R5: o mesmo jogo, mais lento que antes
        var month = Games(new(now - 60 * DayMs, now)).Where(g => g.AvgFps is not null && g.PlayedMs >= 5 * 60_000).OrderBy(g => g.FromUtcMs).ToList();
        foreach (var byGame in month.GroupBy(g => g.AppId))
        {
            var l = byGame.ToList();
            if (l.Count < 5) continue;
            var recent = l.TakeLast(2).ToList();
            var before = l.SkipLast(2).Select(g => g.AvgFps!.Value).Order().ToList();
            var median = before[before.Count / 2];
            var now2 = recent.Average(g => g.AvgFps!.Value);
            if (now2 > median * 0.85) continue;
            var since = l[^3].ToUtcMs;
            var changed = Changes(new(since, recent[0].FromUtcMs)).Select(c => c.Component).Distinct().Take(3).ToList();
            found.Add(("fps-drop", new($"{byGame.Key}-{recent[^1].FromUtcMs}", 1, $"{l[0].Name} está {100 - now2 / median * 100:0} % mais lento",
                $"As duas últimas partidas tiveram {now2:0} FPS de média; antes, a mediana era {median:0}." +
                (changed.Count > 0 ? $" Entre uma e outra mudou: {string.Join(", ", changed)}." : " Nada mudou no PC entre elas, pelo que o Lastro viu: pode ser o próprio jogo, a cena ou a configuração."), "Jogos", 1)));
        }

        var added = 0;
        foreach (var (rule, b) in found)
        {
            // Mesmo aviso (regra e chave) não volta em 7 dias
            var recentSame = Query("SELECT body FROM insight WHERE rule=$0 AND utc_ms>=$1", r => r.GetString(0), rule, now - 7 * DayMs)
                .Any(x => JsonSerializer.Deserialize<InsightBody>(x, InsightJson)?.Key == b.Key);
            if (recentSame) continue;
            Run("INSERT INTO insight(rule,rule_version,utc_ms,body) VALUES($0,$1,$2,$3)", rule, b.Version, now, JsonSerializer.Serialize(b, InsightJson));
            added++;
        }
        return added;
    }

    public InsightRow[] Insights(RangeRequest q) =>
        [.. Query("SELECT insight_id,rule,utc_ms,body,vote FROM insight WHERE utc_ms>=$0 AND utc_ms<$1 ORDER BY utc_ms DESC LIMIT 200", r =>
        {
            var b = JsonSerializer.Deserialize<InsightBody>(r.GetString(3), InsightJson)!;
            return new InsightRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2), b.Severity, b.Title, b.Text, b.Go, r.IsDBNull(4) ? null : r.GetInt32(4));
        }, q.FromUtcMs, q.ToUtcMs)];

    /// <summary>Útil (1), não útil (-1) ou sem voto (0). O voto fica só aqui; serve para a pessoa e para ajustar as regras.</summary>
    public bool VoteInsight(InsightVote v)
    {
        Run("UPDATE insight SET vote=$1 WHERE insight_id=$0", v.Id, v.Vote is 1 or -1 ? v.Vote : null);
        return Long("SELECT changes()") > 0;
    }

    private static string Time(long ms) => ms >= 3_600_000 ? $"{ms / 3_600_000} h {ms / 60_000 % 60:00}" : $"{Math.Max(1, ms / 60_000)} min";
}
