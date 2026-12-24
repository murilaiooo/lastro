using System.Globalization;
using System.Text.Json;
using Lastro.Contracts;

namespace Lastro.Storage;

/// <summary>
/// Partidas gravadas. Até a 1.4 elas eram só calculadas dos minutos por aplicativo e sumiam quando esses minutos venciam.
/// Agora a partida fechada vira uma linha de <c>session</c> e fica para sempre, com o mesmo cálculo de antes.
/// </summary>
public sealed partial class Store
{
    /// <summary>Uma partida está fechada quando passou o intervalo que ainda a juntaria com a próxima.</summary>
    public const long GameBreakMs = 10 * 60_000;
    private const string GamesMarkKey = "sessoes-jogo-ate";
    private const int GameRuleVersion = 1;
    private static readonly JsonSerializerOptions SessionJson = new(JsonSerializerDefaults.Web);

    /// <summary>Partidas na faixa: as gravadas e as que ainda estão nos minutos, sem repetir.</summary>
    public GameRow[] Games(RangeRequest q)
    {
        var live = GamesFromMinutes(q);
        var seen = live.Select(g => (g.AppId, g.FromUtcMs)).ToHashSet();
        // O nome e o tipo valem os de hoje: quem desmarca um jogo tira as partidas dele da lista, como antes
        var saved = Query("SELECT s.summary,a.name FROM session s JOIN app a ON a.app_id=s.app_id AND a.kind='game' WHERE s.kind='game' AND s.utc_ms>=$0 AND s.utc_ms<$1 ORDER BY s.utc_ms DESC LIMIT 2000",
            r => JsonSerializer.Deserialize<GameRow>(r.GetString(0), SessionJson) is { } g ? g with { Name = r.GetString(1) } : null, q.FromUtcMs, q.ToUtcMs);
        var keep = new Dictionary<(long, long), GameRow>();
        foreach (var g in saved) if (g is not null) keep.TryAdd((g.AppId, g.FromUtcMs), g);
        // A partida ainda nos minutos usa os quadros que a gravada guardou, se os minutos de quadro já venceram
        for (var i = 0; i < live.Count; i++)
            if (keep.TryGetValue((live[i].AppId, live[i].FromUtcMs), out var k) && k.AvgFps is not null)
                live[i] = live[i] with { AvgFps = k.AvgFps, Low1Fps = k.Low1Fps, Low01Fps = k.Low01Fps, Stutters = k.Stutters, PresentMode = k.PresentMode };
        foreach (var (key, g) in keep) if (seen.Add(key)) live.Add(g);
        return [.. live.OrderByDescending(g => g.FromUtcMs).Take(500).Select(WithFrames)];
    }

    /// <summary>Grava as partidas que terminaram desde a última vez. Dentro da transação do gravador.</summary>
    /// <param name="appDays">Na primeira vez, recupera tudo o que ainda está nos minutos por aplicativo.</param>
    /// <returns>Quantas partidas novas entraram.</returns>
    public int SaveGames(long nowUtc, int appDays)
    {
        var mark = long.TryParse(Setting(GamesMarkKey), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? m : nowUtc - appDays * 86_400_000L;
        // Os minutos fechados chegam ao banco de 10 em 10 min: a margem evita gravar uma partida cortada
        var closedBefore = nowUtc - GameBreakMs - 20 * 60_000;
        if (closedBefore <= mark) return 0;
        // Volta dois dias para pegar inteira a partida que começou antes da marca e terminou depois
        var from = mark - 2 * 86_400_000L;
        var added = 0;
        foreach (var g in GamesFromMinutes(new(from, nowUtc)))
        {
            if (g.ToUtcMs > closedBefore || g.ToUtcMs <= mark) continue; // aberta, ou já gravada antes
            if (g.FromUtcMs <= from + GameBreakMs) continue; // pode ter começado antes da janela: não grava pedaço
            if (Long("SELECT 1 FROM session WHERE kind='game' AND app_id=$0 AND utc_ms=$1", g.AppId, g.FromUtcMs) is not null) continue;
            if (Long("SELECT t0 FROM host_min WHERE utc_ms>=$0 ORDER BY utc_ms LIMIT 1", g.FromUtcMs) is not { } t0) continue;
            var t1 = Long("SELECT t0 FROM host_min WHERE utc_ms<$0 ORDER BY utc_ms DESC LIMIT 1", g.ToUtcMs) ?? t0;
            var epoch = Long("SELECT epoch_id FROM epoch WHERE from_t<=$0 ORDER BY from_t DESC LIMIT 1", t0) ?? Long("SELECT min(epoch_id) FROM epoch");
            if (epoch is null) continue;
            Run("INSERT INTO session(kind,app_id,t0,t1,utc_ms,epoch_id,rule_version,summary) VALUES('game',$0,$1,$2,$3,$4,$5,$6)",
                g.AppId, t0, t1, g.FromUtcMs, epoch, GameRuleVersion, JsonSerializer.Serialize(WithFrames(g), SessionJson));
            added++;
        }
        SetSetting(GamesMarkKey, closedBefore.ToString(CultureInfo.InvariantCulture));
        return added;
    }

    // Sugestão de jogo ----------------------------------------------------------------------------
    private const string HintsOffKey = "jogo-sugestao-recusada";

    /// <summary>
    /// Aplicativos comuns que, nos últimos 14 dias, ficaram 10 min ou mais na frente usando a GPU em pelo menos 40 % desse tempo.
    /// Jogo fora das pastas da Steam, Epic e Xbox (um projeto próprio, por exemplo) aparece aqui.
    /// </summary>
    public GameHint[] GameHints(long nowUtc)
    {
        var off = HintsOff();
        return [.. Query("""
            SELECT a.app_id,a.name,sum(d.fg_ms),sum(coalesce(d.gpu_ms,0)) FROM app_min d JOIN app a ON a.app_id=d.app_id JOIN host_min m ON m.t0=d.t0
            WHERE a.kind='app' AND d.fg_ms>0 AND m.utc_ms>=$0 GROUP BY a.app_id
            HAVING sum(d.fg_ms)>=600000 AND sum(coalesce(d.gpu_ms,0))>=0.4*sum(d.fg_ms) ORDER BY 3 DESC LIMIT 5
            """, r => new GameHint(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3)), nowUtc - 14 * 86_400_000L).Where(h => !off.Contains(h.AppId))];
    }

    /// <summary>"Não é jogo": a sugestão daquele aplicativo não volta.</summary>
    public bool DismissGameHint(long appId)
    {
        var off = HintsOff();
        if (!off.Add(appId)) return false;
        SetSetting(HintsOffKey, JsonSerializer.Serialize(off.Order().TakeLast(500)));
        return true;
    }

    private HashSet<long> HintsOff()
    {
        // Pela conexão de leitura: quem pergunta é a tela, fora da thread do gravador
        try { return Query("SELECT value FROM setting WHERE key=$0", r => r.GetString(0), HintsOffKey).FirstOrDefault() is { } j ? JsonSerializer.Deserialize<HashSet<long>>(j) ?? [] : []; }
        catch (JsonException) { return []; }
    }
}
