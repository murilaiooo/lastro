using Lastro.Contracts;
using Lastro.Core.Frames;

namespace Lastro.Storage;

/// <summary>Quadros de jogo por minuto (Fase 1). O resumo de uma partida soma os minutos dela.</summary>
public sealed partial class Store
{
    /// <summary>Dentro da transação do gravador. Se o relógio voltar e o mesmo minuto chegar de novo, fica o primeiro.</summary>
    public void AddFrameMinute(FrameMinute m) =>
        Run("INSERT OR IGNORE INTO frame_min(app_id,utc_ms,frames,duration_us,not_shown,stutters,stutter_us,present_mode,histogram) VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8)",
            m.AppId, m.UtcMs, m.Frames, m.DurationUs, m.NotShown, m.Stutters, m.StutterUs, m.PresentMode, m.Histogram);

    /// <summary>Resumo dos minutos medidos de um aplicativo na faixa. Nulo se nenhum minuto foi medido.</summary>
    public FrameSummary? Frames(long appId, long fromUtc, long toUtc)
    {
        var minutes = Query("SELECT app_id,utc_ms,frames,duration_us,not_shown,stutters,stutter_us,present_mode,histogram FROM frame_min WHERE app_id=$0 AND utc_ms>=$1 AND utc_ms<$2",
            r => new FrameMinute(r.GetInt64(0), r.GetInt64(1), r.GetInt32(2), r.GetInt64(3), r.GetInt32(4), r.GetInt32(5), r.GetInt64(6), r.IsDBNull(7) ? null : r.GetString(7), (byte[])r[8]),
            appId, fromUtc, toUtc);
        return minutes.Count == 0 ? null : FrameMinuteBuilder.Summarize(minutes);
    }

    /// <summary>Partida sem quadros anotados: procura os minutos medidos dentro dela.</summary>
    private GameRow WithFrames(GameRow g)
    {
        if (g.AvgFps is { } had) return g with { Stutters = FrameMath.Believable(g.Stutters, had * g.PlayedMs / 1000) };
        // O minuto do fim entra inteiro: a partida termina no fim do último minuto com o jogo na frente
        var f = Frames(g.AppId, g.FromUtcMs - 60_000, g.ToUtcMs + 60_000);
        return f?.AvgFps is null ? g : g with { AvgFps = f.AvgFps, Low1Fps = f.Low1Fps, Low01Fps = f.Low01Fps, Stutters = FrameMath.Believable(f.Stutters, f.Frames), PresentMode = f.PresentMode };
    }

    internal void CleanFrames(long utcMs, int appDays, int limit) =>
        Run("DELETE FROM frame_min WHERE (app_id,utc_ms) IN (SELECT app_id,utc_ms FROM frame_min WHERE utc_ms<$0 ORDER BY utc_ms LIMIT $1)", utcMs - appDays * 86_400_000L, limit);
}
