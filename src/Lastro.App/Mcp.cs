using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lastro.App;

/// <summary>
/// Servidor MCP local (Fase 8), só de leitura: `Lastro.exe --mcp`. Fala JSON-RPC por linhas na entrada e saída padrão,
/// como os clientes MCP esperam. Cada ferramenta é um assunto da consulta pelo terminal, com a mesma resposta:
/// nenhuma escreve no banco, muda a coleta ou mexe em ventoinha. Nada sai do PC por aqui; quem chama é um programa local.
/// </summary>
internal static class Mcp
{
    private const string Prefix = "lastro_";
    private static readonly JsonSerializerOptions Line = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> Serve(string[] args, Stream input, TextWriter output)
    {
        var dev = args.Contains("--dev");
        using var reader = new StreamReader(input, new UTF8Encoding(false));
        while (await reader.ReadLineAsync() is { } text)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            JsonObject? reply;
            try { reply = await Handle(JsonNode.Parse(text) as JsonObject, dev); }
            catch (JsonException) { reply = Error(null, -32700, "JSON inválido"); }
            if (reply is not null) { await output.WriteLineAsync(reply.ToJsonString(Line)); await output.FlushAsync(); }
        }
        return 0;
    }

    /// <summary>Uma mensagem. Notificação (sem id) não tem resposta.</summary>
    internal static async Task<JsonObject?> Handle(JsonObject? m, bool dev)
    {
        if (m is null) return Error(null, -32600, "Pedido inválido");
        var id = m["id"]?.DeepClone();
        var method = m["method"]?.GetValue<string>();
        if (id is null) return null;
        switch (method)
        {
            case "initialize":
                var asked = m["params"]?["protocolVersion"]?.GetValue<string>();
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = asked ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "lastro", ["version"] = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?" },
                    ["instructions"] = "Dados do monitor Lastro deste PC, só leitura. Horários em UTC e no fuso local; nulo é sem leitura, zero é medido. Para períodos, use de e ate como 2026-12-16, 2026-12-16T14:30, hoje, ontem, 24h ou 7d.",
                });
            case "ping": return Result(id, new JsonObject());
            case "tools/list": return Result(id, new JsonObject { ["tools"] = new JsonArray([.. Consulta.Topics.Select(Tool)]) });
            case "tools/call":
                var name = m["params"]?["name"]?.GetValue<string>() ?? "";
                if (!name.StartsWith(Prefix, StringComparison.Ordinal) || Array.Find(Consulta.Topics, t => t.Name == name[Prefix.Length..]) is not { } topic)
                    return Error(id, -32602, "Ferramenta desconhecida: " + name);
                var a = m["params"]?["arguments"] as JsonObject;
                var words = new List<string> { "--consulta", topic.Name };
                if (topic.Ranged)
                {
                    if (a?["de"]?.GetValue<string>() is { Length: > 0 } de) words.AddRange(["--de", de]);
                    if (a?["ate"]?.GetValue<string>() is { Length: > 0 } ate) words.AddRange(["--ate", ate]);
                }
                if (dev) words.Add("--dev");
                var o = new StringWriter();
                var code = await Consulta.Run([.. words], o);
                return Result(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = o.ToString().Trim() }),
                    ["isError"] = code != 0,
                });
            default: return Error(id, -32601, "Método não suportado: " + method);
        }
    }

    private static JsonNode Tool(Consulta.Topic t)
    {
        var props = new JsonObject();
        if (t.Ranged)
        {
            props["de"] = new JsonObject { ["type"] = "string", ["description"] = "Início. Data, data e hora, ontem, ou duração para trás (7d, 24h). Padrão: começo de hoje." };
            props["ate"] = new JsonObject { ["type"] = "string", ["description"] = "Fim. Mesmo formato. Padrão: agora." };
        }
        return new JsonObject
        {
            ["name"] = Prefix + t.Name,
            ["description"] = char.ToUpperInvariant(t.Help[0]) + t.Help[1..] + ". Só leitura.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = props, ["additionalProperties"] = false },
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["destructiveHint"] = false, ["openWorldHint"] = false },
        };
    }

    private static JsonObject Result(JsonNode id, JsonObject r) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = r };
    private static JsonObject Error(JsonNode? id, int code, string message) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
}
