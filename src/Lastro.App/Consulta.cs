using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>
/// Consulta só de leitura pelo terminal, para pessoas e para outras ferramentas (scripts, IA local).
/// Usa os mesmos comandos do pipe que as telas usam: nada aqui escreve no banco nem muda a coleta.
/// </summary>
internal static class Consulta
{
    internal sealed record Topic(string Name, string Help, bool Ranged, Func<PipeClient, RangeRequest, Task<object>> Ask);

    internal static readonly Topic[] Topics =
    [
        new("estado", "agora: carga, energia, temperatura e rede", false, async (p, _) => await p.AskAsync<LiveReply>(Op.Live, true)),
        new("sensores", "cada sensor, com valor, qualidade e idade da leitura", false, async (p, _) => (await p.AskAsync<ThermalLive>(Op.ThermalLive, false)).Sensors),
        new("lastro", "consumo do próprio Lastro e estado de cada fonte", false, async (p, _) => await p.AskAsync<StatusReply>(Op.Status)),
        new("inventario", "peças, drivers e versões que o Lastro conhece", false, async (p, _) => await p.AskAsync<Fact[]>(Op.Inventory)),
        new("pecas", "ficha das peças e saúde dos discos SATA, lida agora, sem número de série", false, async (_, _) => await Task.Run(() => new { Ficha = Machine.Read(), Discos = Machine.Disks() })),
        new("drivers", "driver de cada peça ligada: versão, data e problema", false, async (_, _) => await Task.Run(PresentDrivers.List)),
        new("resumo", "totais do período: tempo ligado, uso, energia, picos", true, async (p, r) => await p.AskAsync<SummaryReply>(Op.Summary, r)),
        new("dias", "um dia por linha: uso, jogos, energia, rede", true, async (p, r) => await p.AskAsync<DayRow[]>(Op.Days, r)),
        new("aplicativos", "uso por aplicativo: frente, CPU, GPU, disco", true, async (p, r) => await p.AskAsync<AppRow[]>(Op.Apps, r)),
        new("jogos", "partidas de jogo do período, com FPS médio, 1 % e 0,1 % baixos quando medidos", true, async (p, r) => await p.AskAsync<GameRow[]>(Op.Games, r)),
        new("avisos", "avisos automáticos do Lastro: regra, título, texto e voto", true, async (p, r) => await p.AskAsync<InsightRow[]>(Op.Insights, r)),
        new("destinos", "domínios por aplicativo, quando o histórico de destinos está ligado (confirmado, provável, sem nome)", true, async (p, r) => await p.AskAsync<DestReply>(Op.Destinations, r)),
        new("medicoes", "medições de benchmark do período, com cada número exato e a linha de picos", true, async (p, r) => await p.AskAsync<BenchRow[]>(Op.Benches, r)),
        new("quadros", "agora: FPS, 1 % baixo e tempo de quadro do jogo na frente", false, async (p, _) => await p.AskAsync<FramesLive>(Op.FramesLive, new FramesLiveRequest(false))),
        new("rede", "bytes por aplicativo e cobertura da leitura", true, async (p, r) => await p.AskAsync<NetAppsReply>(Op.NetApps, r)),
        new("eventos", "eventos do Windows, travamentos e desligamentos", true, async (p, r) => await p.AskAsync<EventRow[]>(Op.Events, r)),
        new("mudancas", "atualizações, drivers e mudanças de hardware", true, async (p, r) => await p.AskAsync<ChangeRow[]>(Op.Changes, r)),
        new("discos", "saúde, desgaste, temperatura e uso dos discos", true, async (p, r) => await p.AskAsync<DisksReply>(Op.Disks, r)),
    ];

    public const string Help = """
        Lastro.exe --consulta <assunto> [--de quando] [--ate quando] [--csv]
          Só lê. Saída em JSON (padrão) ou CSV. Horários em UTC e no fuso do PC.
          quando: 2026-12-16, 2026-12-16T14:30, hoje, ontem, 24h, 7d, 30d. Padrão: últimas 24 h.
          Lastro.exe --consulta assuntos    lista os assuntos
        """;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <returns>0 deu certo, 2 pedido errado, 1 e 3 como no resto do terminal.</returns>
    public static async Task<int> Run(string[] args, TextWriter o)
    {
        var csv = args.Contains("--csv");
        int Wrong(string why) { Write(o, csv, new JsonObject { ["erro"] = why, ["codigo"] = 2 }); return 2; }
        var words = args.Where(a => a is not ("--consulta" or "--csv" or "--dev")).ToList();
        string? Take(string flag)
        {
            var i = words.IndexOf(flag);
            if (i < 0) return null;
            if (i + 1 >= words.Count) { words.RemoveAt(i); return ""; }
            var v = words[i + 1]; words.RemoveRange(i, 2); return v;
        }
        var (fromText, toText) = (Take("--de"), Take("--ate"));
        if (words.Count != 1) return Wrong("Diga um assunto. Use --consulta assuntos para ver a lista.");
        var name = words[0].ToLowerInvariant();
        if (name == "assuntos")
        {
            if (csv) { o.WriteLine("assunto;periodo;descricao"); foreach (var t in Topics) o.WriteLine($"{t.Name};{(t.Ranged ? "sim" : "não")};{t.Help}"); }
            else o.WriteLine(new JsonArray([.. Topics.Select(t => (JsonNode)new JsonObject { ["assunto"] = t.Name, ["usaPeriodo"] = t.Ranged, ["descricao"] = t.Help })]).ToJsonString(Json));
            return 0;
        }
        if (Array.Find(Topics, t => t.Name == name) is not { } topic) return Wrong($"Assunto desconhecido: {name}. Use --consulta assuntos.");
        var now = DateTimeOffset.Now;
        if (!When(toText, now, true, out var to)) return Wrong("Não entendi --ate. Exemplos: 2026-12-16, 2026-12-16T14:30, hoje, 24h.");
        if (!When(fromText, to, false, out var from)) return Wrong("Não entendi --de. Exemplos: 2026-12-16, ontem, 7d.");
        if (from >= to) return Wrong("--de precisa vir antes de --ate.");

        var range = new RangeRequest(from.ToUnixTimeMilliseconds(), to.ToUnixTimeMilliseconds());
        JsonNode data;
        try
        {
            using var pipe = PipeClient.FromArgs(args);
            data = JsonSerializer.SerializeToNode(await topic.Ask(pipe, range), Json)!;
        }
        catch (ServiceError e) { Write(o, csv, new JsonObject { ["erro"] = e.Message, ["codigo"] = 1 }); return 1; }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or InvalidDataException)
        { Write(o, csv, new JsonObject { ["erro"] = "O gravador do Lastro não respondeu.", ["codigo"] = 3 }); return 3; }
        var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Annotate(data, units);
        var envelope = new JsonObject
        {
            ["assunto"] = topic.Name,
            ["geradoEm"] = now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            ["fuso"] = TimeZoneInfo.Local.Id,
            ["periodo"] = topic.Ranged ? new JsonObject { ["deUtcMs"] = range.FromUtcMs, ["ateUtcMs"] = range.ToUtcMs, ["de"] = Local(range.FromUtcMs), ["ate"] = Local(range.ToUtcMs) } : null,
            ["unidades"] = new JsonObject([.. units.Select(u => KeyValuePair.Create(u.Key, (JsonNode?)u.Value))]),
            ["nulo"] = "sem leitura: o Lastro não mediu. Zero é medido.",
            ["dados"] = data,
        };
        Write(o, csv, envelope);
        return 0;
    }

    /// <summary>Aceita data, data e hora, hoje, ontem e durações para trás.</summary>
    internal static bool When(string? text, DateTimeOffset reference, bool isEnd, out DateTimeOffset at)
    {
        at = reference;
        if (text is null) { if (!isEnd) at = reference.AddHours(-24); return true; }
        var t = text.Trim().ToLowerInvariant();
        var today = new DateTimeOffset(reference.Date, reference.Offset);
        switch (t)
        {
            case "agora": return true;
            case "hoje": at = isEnd ? reference : today; return true;
            case "ontem": at = isEnd ? today : today.AddDays(-1); return true;
        }
        if (t.Length > 1 && t[^1] is 'h' or 'd' && int.TryParse(t[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 3660)
        {
            at = t[^1] == 'h' ? reference.AddHours(-n) : reference.AddDays(-n);
            return true;
        }
        string[] formats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss"];
        if (!DateTime.TryParseExact(t.ToUpperInvariant(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)) return false;
        // Só a data, no fim do período: o dia inteiro entra
        if (isEnd && t.Length == 10) d = d.AddDays(1);
        at = new DateTimeOffset(d);
        return true;
    }

    private static string Local(long utcMs) => DateTimeOffset.FromUnixTimeMilliseconds(utcMs).ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>Unidade pelo fim do nome do campo, a mesma convenção do código. Cada hora UTC ganha a hora local ao lado.</summary>
    internal static string? UnitOf(string field) => field switch
    {
        _ when field.EndsWith("Fps", StringComparison.Ordinal) => "quadros por segundo",
        _ when field.EndsWith("UtcMs", StringComparison.Ordinal) => "ms desde 1970-01-01 UTC",
        _ when field.EndsWith("Ms", StringComparison.Ordinal) => "milissegundos",
        _ when field.EndsWith("Mib", StringComparison.Ordinal) => "MiB",
        _ when field.EndsWith("Kib", StringComparison.Ordinal) => "KiB",
        _ when field.EndsWith("Kwh", StringComparison.Ordinal) => "kWh",
        _ when field.EndsWith("Mbit", StringComparison.Ordinal) => "Mbit/s",
        _ when field.EndsWith("Mb", StringComparison.Ordinal) => "MB",
        _ when field.EndsWith("Ghz", StringComparison.Ordinal) => "GHz",
        _ when field.EndsWith("Mhz", StringComparison.Ordinal) => "MHz",
        _ when field.EndsWith("Pct", StringComparison.Ordinal) || field.EndsWith("Percent", StringComparison.Ordinal) => "%",
        _ when field.EndsWith("Bps", StringComparison.Ordinal) => "bytes/s",
        _ when field.EndsWith("Bytes", StringComparison.Ordinal) => "bytes",
        _ when field is "RxB" or "TxB" || field.EndsWith("B", StringComparison.Ordinal) && field.Length > 1 && char.IsLower(field[^2]) => "bytes",
        _ when field.EndsWith("W", StringComparison.Ordinal) => "W",
        _ when field.EndsWith("C", StringComparison.Ordinal) && field.Length > 1 && char.IsLower(field[^2]) => "°C",
        _ => null,
    };

    private static void Annotate(JsonNode? node, IDictionary<string, string> units)
    {
        switch (node)
        {
            case JsonArray a: foreach (var x in a) Annotate(x, units); break;
            case JsonObject o:
                foreach (var (k, v) in o.ToArray())
                {
                    if (UnitOf(k) is { } u) units[k] = u;
                    if (k.EndsWith("UtcMs", StringComparison.Ordinal) && v is JsonValue jv && jv.TryGetValue<long>(out var ms)) o[k.Length == 5 ? "HoraLocal" : k[..^5] + "Local"] = Local(ms);
                    else Annotate(v, units);
                }
                break;
        }
    }

    private static void Write(TextWriter o, bool csv, JsonObject envelope)
    {
        if (!csv) { o.WriteLine(envelope.ToJsonString(Json)); return; }
        if (envelope["erro"] is { } e) { o.WriteLine("erro;codigo"); o.WriteLine($"{Cell(e)};{envelope["codigo"]}"); return; }
        // CSV: as linhas são a maior lista de objetos dentro de "dados"
        var data = envelope["dados"];
        var rows = data as JsonArray ?? (data as JsonObject)?.Select(p => p.Value).OfType<JsonArray>().MaxBy(x => x.Count) ?? [];
        if (rows.Count == 0 && data is JsonObject single) rows = [single.DeepClone()];
        var cols = rows.OfType<JsonObject>().SelectMany(r => r.Select(p => p.Key)).Distinct().ToArray();
        o.WriteLine(string.Join(';', cols));
        foreach (var r in rows.OfType<JsonObject>()) o.WriteLine(string.Join(';', cols.Select(c => Cell(r[c]))));
    }

    private static string Cell(JsonNode? v) => v switch
    {
        null => "",
        JsonValue x when x.TryGetValue<string>(out var s) => s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s,
        JsonValue x when x.TryGetValue<double>(out var d) => d.ToString("0.######", CultureInfo.InvariantCulture),
        JsonValue x => x.ToJsonString(),
        JsonArray a => string.Join('|', a.Select(Cell)),
        _ => "\"" + v.ToJsonString().Replace("\"", "\"\"") + "\"",
    };
}
