using System.Net;

namespace Lastro.Core;

/// <summary>Como o Lastro sabe o nome do destino. A tela mostra os três separados.</summary>
public enum DestKind : byte
{
    /// <summary>O próprio programa pediu esse nome ao DNS e recebeu este endereço.</summary>
    Confirmed = 0,
    /// <summary>Outro programa pediu o nome, ou o endereço serve a mais de um nome.</summary>
    Inferred = 1,
    /// <summary>Nenhum pedido de DNS visto para o endereço. Só os bytes; o endereço não é guardado.</summary>
    Unidentified = 2,
}

/// <param name="Site">Domínio reduzido (exemplo.com.br), vazio quando não identificado.</param>
public readonly record struct DestUse(int Pid, string Site, DestKind Kind, long RxB, long TxB);

/// <summary>
/// Destinos por processo (Fase 6, opcional). Liga endereço a nome pelos pedidos de DNS que o Windows registra,
/// só na memória e só por 30 min. Sai daqui apenas o domínio reduzido com os bytes. Endereço, URL e conteúdo nunca.
/// Recebe da thread da fonte de rede e entrega à do gravador.
/// </summary>
public sealed class DestLedger
{
    public const long KeepMs = 30 * 60_000;
    private const int PerAddress = 4, MaxAddresses = 50_000, MaxKeys = 20_000;

    private readonly record struct Seen(int Pid, string Site, long Ms);
    private readonly Lock _gate = new();
    private readonly Dictionary<UInt128, List<Seen>> _names = [];
    private Dictionary<(int Pid, string Site, DestKind Kind), (long Rx, long Tx)> _bytes = [];

    /// <summary>Nulo enquanto os nomes estão chegando. O motivo, quando o Windows não deixa ler o DNS.</summary>
    public volatile string? Error;

    /// <summary>Um pedido de DNS respondido.</summary>
    public void Resolved(int pid, string query, string results, long ms)
    {
        var site = Domains.Site(query);
        if (site.Length == 0) return;
        var addrs = Domains.Addresses(results);
        if (addrs.Count == 0) return;
        lock (_gate)
        {
            foreach (var a in addrs)
            {
                if (!_names.TryGetValue(a, out var l))
                {
                    // Take libera os vencidos. Até lá, os bytes continuam sem nome.
                    if (_names.Count >= MaxAddresses) continue;
                    _names[a] = l = new(1);
                }
                l.RemoveAll(x => x.Pid == pid && x.Site == site);
                l.Add(new(pid, site, ms));
                if (l.Count > PerAddress) l.RemoveAt(0);
            }
        }
    }

    /// <summary>Bytes de uma conexão. Um dos dois endereços é o remoto; o que tiver nome conhecido vale.</summary>
    public void Bytes(int pid, UInt128 a, UInt128 b, long rx, long tx)
    {
        lock (_gate)
        {
            var (site, kind) = Name(pid, a) ?? Name(pid, b) ?? ("", DestKind.Unidentified);
            var key = (pid, site, kind);
            if (_bytes.Count >= MaxKeys && !_bytes.ContainsKey(key)) key = (pid, "", DestKind.Unidentified);
            ref var v = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_bytes, key, out _);
            v.Rx += rx;
            v.Tx += tx;
        }
    }

    private (string, DestKind)? Name(int pid, UInt128 addr)
    {
        if (!_names.TryGetValue(addr, out var l) || l.Count == 0) return null;
        Seen? own = null, last = null;
        var ownSites = 0;
        bool unique = true;
        foreach (var s in l)
        {
            if (s.Site != l[0].Site) unique = false;
            if (last is null || s.Ms >= last.Value.Ms) last = s;
            if (s.Pid == pid) { ownSites++; if (own is null || s.Ms >= own.Value.Ms) own = s; }
        }
        // Confirmado só sem dúvida: o próprio programa, um nome só para o endereço
        if (own is { } o && ownSites == 1 && unique) return (o.Site, DestKind.Confirmed);
        return ((own ?? last)!.Value.Site, DestKind.Inferred);
    }

    /// <summary>O que juntou desde a última vez. Esquece nomes vistos há mais de 30 min.</summary>
    public List<DestUse> Take(long nowMs)
    {
        Dictionary<(int Pid, string Site, DestKind Kind), (long Rx, long Tx)> got;
        lock (_gate)
        {
            (got, _bytes) = (_bytes, new(Math.Max(16, _bytes.Count)));
            Prune(nowMs);
        }
        return [.. got.Where(x => x.Value.Rx + x.Value.Tx > 0).Select(x => new DestUse(x.Key.Pid, x.Key.Site, x.Key.Kind, x.Value.Rx, x.Value.Tx))];
    }

    private void Prune(long nowMs)
    {
        foreach (var (k, l) in _names)
        {
            for (int i = l.Count - 1; i >= 0; i--)
                if (l[i].Ms < nowMs - KeepMs) l.RemoveAt(i);
            if (l.Count == 0) _names.Remove(k);
        }
    }
}

/// <summary>Nomes e endereços do DNS, no formato que a fonte de rede usa.</summary>
public static class Domains
{
    private static readonly HashSet<string> Second = ["com", "net", "org", "gov", "edu", "co", "ac", "or", "ne", "go", "mil", "art", "blog", "app"];

    /// <summary>
    /// Reduz o nome ao domínio que a pessoa reconhece: r3.sn-x.googlevideo.com vira googlevideo.com, www.uol.com.br vira uol.com.br.
    /// Guarda menos que o nome inteiro e junta os milhares de nomes de CDN. Vazio para o que não é nome de internet.
    /// </summary>
    public static string Site(string host)
    {
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (h.Length is 0 or > 253 || !h.Contains('.') || IPAddress.TryParse(h, out _)) return "";
        foreach (var c in h) if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_')) return "";
        if (h.EndsWith(".local", StringComparison.Ordinal) || h.EndsWith(".lan", StringComparison.Ordinal) || h.EndsWith(".arpa", StringComparison.Ordinal) || h.EndsWith(".home", StringComparison.Ordinal) || h.EndsWith(".internal", StringComparison.Ordinal)) return "";
        var p = h.Split('.');
        var keep = p.Length >= 3 && p[^1].Length == 2 && Second.Contains(p[^2]) ? 3 : 2;
        return string.Join('.', p[^Math.Min(keep, p.Length)..]);
    }

    /// <summary>
    /// Endereços da resposta do DNS. O Windows escreve "2606:4700::6810:84e5;::ffff:104.16.132.229;type:  5 alias;".
    /// IPv4 vai como o número de 32 bits na ordem da rede, lido como no evento de rede; IPv6 como os 16 bytes.
    /// </summary>
    public static List<UInt128> Addresses(string results)
    {
        var o = new List<UInt128>(4);
        foreach (var part in results.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IPAddress.TryParse(part, out var ip)) continue;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            o.Add(Key(ip));
        }
        return o;
    }

    public static UInt128 Key(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 ? BitConverter.ToUInt32(b) : new UInt128(BitConverter.ToUInt64(b, 8), BitConverter.ToUInt64(b, 0));
    }
}
