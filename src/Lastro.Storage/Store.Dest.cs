using Lastro.Contracts;

namespace Lastro.Storage;

/// <summary>Histórico de destinos por domínio (Fase 6). Só o domínio reduzido e os bytes por hora; nunca endereço.</summary>
public sealed partial class Store
{
    /// <summary>Teto de linhas: passou disso, as horas mais antigas saem antes do prazo. Cerca de 10 MB.</summary>
    public const int DestMaxRows = 200_000;
    private int _destDays = 30;
    public int DestDays { get => _destDays; set => _destDays = Math.Clamp(value, 7, 180); }

    public void AddDest(long hourUtc, long appId, string domain, int kind, long rx, long tx) =>
        Run("INSERT INTO dest_hour(app_id,hour_utc,domain,kind,rx,tx) SELECT $0,$1,$2,$3,$4,$5 WHERE NOT EXISTS(SELECT 1 FROM dest_skip WHERE app_id=$0) " +
            "ON CONFLICT(app_id,hour_utc,domain,kind) DO UPDATE SET rx=rx+excluded.rx, tx=tx+excluded.tx", appId, hourUtc, domain, kind, rx, tx);

    public DestReply Destinations(RangeRequest q, bool on, string? why)
    {
        // A hora que começou antes do período entra se termina dentro dele
        var rows = Query("""
            SELECT d.app_id,a.name,d.domain,d.kind,sum(d.rx),sum(d.tx) FROM dest_hour d JOIN app a ON a.app_id=d.app_id
            WHERE d.hour_utc>$0 AND d.hour_utc<$1 GROUP BY d.app_id,d.domain,d.kind ORDER BY sum(d.rx)+sum(d.tx) DESC LIMIT 2000
            """, r => new DestRow(r.GetInt64(0), r.GetString(1), r.GetString(2), (int)r.GetInt64(3), r.GetInt64(4), r.GetInt64(5)), q.FromUtcMs - 3_600_000, q.ToUtcMs);
        var skip = Query("SELECT s.app_id,a.name FROM dest_skip s JOIN app a ON a.app_id=s.app_id ORDER BY a.name", r => new AppName(r.GetInt64(0), r.GetString(1)));
        return new(on, why, [.. rows], [.. skip], Long("SELECT min(hour_utc) FROM dest_hour"));
    }

    /// <summary>Tira um aplicativo do histórico e apaga o que já havia dele, ou o devolve.</summary>
    public bool SkipDest(DestSkipRequest r)
    {
        if (r.Skip)
        {
            Run("INSERT OR IGNORE INTO dest_skip VALUES($0)", r.AppId);
            Run("DELETE FROM dest_hour WHERE app_id=$0", r.AppId);
        }
        else Run("DELETE FROM dest_skip WHERE app_id=$0", r.AppId);
        return true;
    }

    /// <summary>Apaga o histórico inteiro de destinos. As exclusões por aplicativo continuam.</summary>
    public bool EraseDest() { Run("DELETE FROM dest_hour"); return true; }

    internal void CleanDest(long utcMs, int limit)
    {
        Run("DELETE FROM dest_hour WHERE (app_id,hour_utc,domain,kind) IN (SELECT app_id,hour_utc,domain,kind FROM dest_hour WHERE hour_utc<$0 ORDER BY hour_utc LIMIT $1)", utcMs - _destDays * 86_400_000L, limit * 10);
        var over = Long("SELECT count(*) FROM dest_hour") - DestMaxRows;
        if (over > 0) Run("DELETE FROM dest_hour WHERE (app_id,hour_utc,domain,kind) IN (SELECT app_id,hour_utc,domain,kind FROM dest_hour ORDER BY hour_utc LIMIT $0)", Math.Min(over.Value, 20_000));
    }
}
