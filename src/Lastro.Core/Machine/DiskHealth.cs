using System.Buffers.Binary;

namespace Lastro.Core.Machine;

public enum Health { Unknown, Good, Watch, Bad }
/// <param name="Failing">O próprio disco avisou ao Windows que prevê falha.</param>
public sealed record SataHealth(bool Failing, long? Hours, long? Reallocated, long? Pending, long? Uncorrectable, long? CableErrors);
public sealed record Verdict(Health Level, string Why);

/// <summary>Nota de saúde de disco. Método 1. Conta só o que os fabricantes escrevem do mesmo jeito, e nunca prevê data.</summary>
public static class DiskHealth
{
    /// <param name="page">Página de saúde do disco: 2 bytes de versão e 30 atributos de 12 bytes.</param>
    public static SataHealth? Read(bool failing, ReadOnlySpan<byte> page)
    {
        if (page.Length < 362) return null;
        long? Get(byte id)
        {
            for (var i = 0; i < 30; i++) if (P(i)[0] == id) return BinaryPrimitives.ReadUInt32LittleEndian(P(i)[5..]);
            return null;
        }
        // ref local não entra em lambda: a página é copiada uma vez
        var copy = page[..362].ToArray();
        ReadOnlySpan<byte> P(int i) => copy.AsSpan(2 + i * 12, 12);
        if (Enumerable.Range(0, 30).All(i => P(i)[0] == 0)) return null;
        // Alguns discos contam minutos ou guardam outra coisa nos bytes de cima: acima de 40 anos não é hora
        return new(failing, Get(9) is { } h && h < 350_000 ? h : null, Get(5), Get(0xC5), Get(0xC6), Get(0xC7));
    }

    public static Verdict Of(SataHealth? s)
    {
        if (s is null) return new(Health.Unknown, "O disco não entregou a página de saúde");
        if (s.Failing) return new(Health.Bad, "O próprio disco avisa que pode falhar. Copie os seus arquivos agora");
        var l = new List<string>();
        if (s.Pending > 0) l.Add(N(s.Pending.Value, "setor esperando conferência", "setores esperando conferência"));
        if (s.Uncorrectable > 0) l.Add(N(s.Uncorrectable.Value, "setor que não pôde ser lido", "setores que não puderam ser lidos"));
        if (s.Reallocated > 0) l.Add(N(s.Reallocated.Value, "setor trocado por reserva", "setores trocados por reserva"));
        if (l.Count > 0) return new(Health.Watch, "Tem " + string.Join(", ", l) + ". Mantenha uma cópia dos seus arquivos");
        return s is { Pending: null, Reallocated: null, Uncorrectable: null } ? new(Health.Unknown, "O disco não informa setores com defeito") : new(Health.Good, "Nenhum setor com defeito");
    }

    /// <summary>SSD NVMe: o desgaste e os erros têm lugar fixo na norma.</summary>
    public static Verdict Of(int? wearPct, long? mediaErrors) =>
        wearPct is null && mediaErrors is null ? new(Health.Unknown, "O disco não entregou a página de saúde")
        : wearPct >= 100 ? new(Health.Watch, "Passou da vida útil prevista pelo fabricante. Mantenha uma cópia dos seus arquivos")
        : mediaErrors > 0 ? new(Health.Watch, N(mediaErrors.Value, "erro ao guardar ou ler dados", "erros ao guardar ou ler dados") + ". Mantenha uma cópia dos seus arquivos")
        : wearPct >= 90 ? new(Health.Watch, $"Já usou {wearPct} % da vida útil prevista")
        : new(Health.Good, wearPct is { } w ? $"Usou {w} % da vida útil prevista" : "Nenhum erro de dados");
    /// <summary>Quem passou para uma nota pior, contando o disco visto pela primeira vez já com problema. Atualiza a memória; sem leitura, ela fica como está.</summary>
    public static (string Name, Verdict Now)[] Worse(Dictionary<string, Health> known, IEnumerable<(string Name, Verdict Now)> seen)
    {
        var l = new List<(string, Verdict)>();
        foreach (var g in seen.GroupBy(x => x.Name)) // dois discos do mesmo modelo dividem a nota: vale a pior
        {
            var worst = g.MaxBy(x => x.Now.Level).Now; if (worst.Level == Health.Unknown) continue;
            var before = known.GetValueOrDefault(g.Key, Health.Good); if (worst.Level > before) l.Add((g.Key, worst));
            if (worst.Level > before || g.All(x => x.Now.Level != Health.Unknown)) known[g.Key] = worst.Level; // com um parado, a nota não melhora
        }
        return [.. l];
    }
    private static string N(long n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
