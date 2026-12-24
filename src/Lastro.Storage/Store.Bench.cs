using System.Text.Json;
using Lastro.Contracts;

namespace Lastro.Storage;

/// <summary>Medições de benchmark (Fase 3). Ficam em <c>session</c>, tipo 'saved', para sempre, até a pessoa apagar.</summary>
public sealed partial class Store
{
    private const int BenchRuleVersion = 1;

    /// <summary>Dentro da transação do gravador. Devolve o id da medição.</summary>
    public long SaveBench(BenchRow b, long t0, long t1, int epoch)
    {
        Run("INSERT INTO session(kind,app_id,t0,t1,utc_ms,epoch_id,rule_version,summary) VALUES('saved',$0,$1,$2,$3,$4,$5,$6)",
            b.AppId, t0, t1, b.FromUtcMs, epoch, BenchRuleVersion, JsonSerializer.Serialize(b with { Id = 0 }, SessionJson));
        return Long("SELECT last_insert_rowid()") ?? 0;
    }

    /// <summary>Medições na faixa, mais novas primeiro. O nome é o de hoje do aplicativo.</summary>
    public BenchRow[] Benches(RangeRequest q) =>
        [.. Query("SELECT s.session_id,s.summary,a.name FROM session s JOIN app a ON a.app_id=s.app_id WHERE s.kind='saved' AND s.utc_ms>=$0 AND s.utc_ms<$1 ORDER BY s.utc_ms DESC LIMIT 1000",
            r => JsonSerializer.Deserialize<BenchRow>(r.GetString(1), SessionJson) is { } b ? b with { Id = r.GetInt64(0), Name = r.GetString(2) } : null, q.FromUtcMs, q.ToUtcMs)
            .OfType<BenchRow>()];

    /// <summary>Anota ou apaga. Falso se a medição não existe.</summary>
    public bool EditBench(BenchEditRequest e)
    {
        if (e.Delete) { Run("DELETE FROM session WHERE kind='saved' AND session_id=$0", e.Id); return Long("SELECT changes()") > 0; }
        var json = Query("SELECT summary FROM session WHERE kind='saved' AND session_id=$0", r => r.GetString(0), e.Id).FirstOrDefault();
        if (json is null || JsonSerializer.Deserialize<BenchRow>(json, SessionJson) is not { } b) return false;
        var note = e.Note?.Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, 200)] : null;
        Run("UPDATE session SET summary=$1, edited=1 WHERE session_id=$0", e.Id, JsonSerializer.Serialize(b with { Note = note }, SessionJson));
        return true;
    }
}
