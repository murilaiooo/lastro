using Lastro.Contracts;
using Lastro.Core;

namespace Lastro.Storage;

/// <summary>Contexto do instante de um evento (Fase 4): o que estava na frente, o jogo, a carga e o que mudou antes.</summary>
public sealed partial class Store
{
    public EventContext EventContext(EventContextRequest q)
    {
        var t = q.UtcMs;
        // Os dois minutos antes do evento: médias da mesma conta das outras telas
        var load = Query("""
            SELECT sum(gpu_c10_ms)/10.0/nullif(sum(CASE WHEN gpu_c10_ms IS NOT NULL THEN gpu_cov_ms END),0),
                   sum(gpu_mj)*1.0/nullif(sum(CASE WHEN gpu_mj IS NOT NULL THEN gpu_cov_ms END),0),
                   sum(cpu_mj)*1.0/nullif(sum(CASE WHEN cpu_mj IS NOT NULL THEN cpu_cov_ms END),0),
                   100.0*sum(cpu_busy_ms)/nullif(sum(CASE WHEN cpu_busy_ms IS NOT NULL THEN load_cov_ms END),0)
            FROM host_min WHERE utc_ms>$0 AND utc_ms<=$1
            """, r => (C: r.IsDBNull(0) ? (double?)null : r.GetDouble(0), G: r.IsDBNull(1) ? (double?)null : r.GetDouble(1), Cw: r.IsDBNull(2) ? (double?)null : r.GetDouble(2), Cpu: r.IsDBNull(3) ? (double?)null : r.GetDouble(3)),
            t - 120_000, t).FirstOrDefault();
        var fg = Query("""
            SELECT a.name FROM app_min d JOIN app a ON a.app_id=d.app_id JOIN host_min m ON m.t0=d.t0
            WHERE m.utc_ms>$0 AND m.utc_ms<=$1 AND d.fg_ms>0 AND a.kind NOT IN('private','system','service') GROUP BY a.app_id ORDER BY sum(d.fg_ms) DESC LIMIT 1
            """, r => r.GetString(0), t - 120_000, t).FirstOrDefault();
        var game = Games(new(t - 12 * 3_600_000L, t + 1)).FirstOrDefault(g => g.FromUtcMs <= t && t <= g.ToUtcMs + 60_000);
        var changes = Changes(new(t - 7 * 86_400_000L, t)).Take(10).ToArray();
        var same = (int)(Query("SELECT count(*) FROM event WHERE kind=$0 AND utc_ms>=$1 AND utc_ms<$2", r => r.GetInt64(0), q.Kind, t - 30 * 86_400_000L, t - 600_000).FirstOrDefault());
        return new(fg, game, load.C, load.G, load.Cw, load.Cpu, changes, same, EventCatalog.Hint(q.Kind));
    }
}
