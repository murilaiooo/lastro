using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Lastro.Core.Thermal;

public enum MatchKind { Same, Guess, Missing }
/// <param name="Theirs">Identificador no arquivo.</param>
/// <param name="Ours">Chave neste PC. Nula quando não existe.</param>
public sealed record ImportMatch(string Theirs, string Name, string Kind, string? Ours, MatchKind How);

/// <param name="Unknown">Campos que o Lastro não conhece. Nada some em silêncio.</param>
public sealed record ImportResult(string Version, string Sha256, ThermalProfile Profile, IReadOnlyList<ImportMatch> Matches, IReadOnlyList<string> Notes, IReadOnlyList<string> Unknown, IReadOnlyDictionary<string, string> Names);

/// <summary>
/// Lê uma cópia de um arquivo de curvas de outro programa. Não liga nada: devolve um perfil para a pessoa conferir.
/// Identificador que não bate não é adivinhado. Um palpite pelo número do canal aparece como palpite.
/// </summary>
public static class CurveImport
{
    public const int MaxBytes = 2_000_000;
    private static readonly string[] Known = ["230", "240", "250", "260", "270", "275", "280", "285", "289", "290"];

    public static ImportResult Read(byte[] file, Inventory inv)
    {
        if (file.Length is 0 or > MaxBytes) throw new InvalidDataException("O arquivo está vazio ou passa de 2 MB.");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(file.AsMemory(file is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0), new() { MaxDepth = 32, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException e) { throw new InvalidDataException("Não é um arquivo de curvas que o Lastro conheça: " + e.Message); }
        using var _ = doc;
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Prop(root, "FanControl") is not { ValueKind: JsonValueKind.Object } fc) throw new InvalidDataException("Não é um arquivo de curvas que o Lastro conheça: falta a parte das ventoinhas.");
        var version = Prop(root, "__VERSION__") is { } ver ? ver.ValueKind == JsonValueKind.String ? ver.GetString() ?? "" : ver.GetRawText() : "";
        var notes = new List<string>(); var unknown = new SortedSet<string>(StringComparer.Ordinal); var matches = new List<ImportMatch>(); var names = new Dictionary<string, string>();
        if (!int.TryParse(version, out var number) || number < 100) throw new InvalidDataException("Versão do arquivo desconhecida.");
        if (!Known.Contains(version)) notes.Add($"O arquivo é da versão {version}, que não foi conferida. Olhe cada curva antes de usar.");

        var drives = Drives(System.Text.Encoding.UTF8.GetString(file).Replace("\\/", "/"));
        void Strange(JsonElement e, string where, params string[] known) { foreach (var p in e.EnumerateObject()) if (!known.Contains(p.Name)) unknown.Add($"{where}.{p.Name}"); }
        string? Match(string id, string name, string kind)
        {
            if (matches.FirstOrDefault(m => m.Theirs == id) is { } seen) return seen.Ours;
            var (ours, how) = Find(id, kind, inv, drives);
            matches.Add(new(id, name, kind, ours, how));
            if (ours is not null && name.Length > 0) names[ours] = name;
            return ours;
        }

        foreach (var (list, kind) in new[] { ("FanSensors", "rotação"), ("TemperatureSensors", "temperatura") })
            foreach (var s in Items(fc, list)) { Strange(s, list, "Identifier", "IsHidden", "NickName"); if (Text(s, "Identifier") is { } id) Match(id, Text(s, "NickName") ?? "", kind); }

        var nodes = new List<Node>(); var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        string NewId(string name) { var id = $"fc{ids.Count + 1}"; ids[name] = id; return id; }
        string? Source(JsonElement e, string field)
        {
            if (Prop(e, field) is not { ValueKind: JsonValueKind.Object } o || (Text(o, "Identifier") ?? Text(o, "Name")) is not { } id) return null;
            return ids.TryGetValue("sensor:" + id, out var own) ? own : Match(id, Text(o, "NickName") ?? "", "temperatura") ?? "?" + id;
        }
        string[]? Sources(JsonElement e, string field) => Prop(e, field) is { ValueKind: JsonValueKind.Array } a
            ? [.. a.EnumerateArray().Select(o => (Text(o, "Identifier") ?? Text(o, "Name")) is { } id ? ids.TryGetValue("sensor:" + id, out var own) ? own : Match(id, "", "temperatura") ?? "?" + id : "?")] : null;

        // Sensores criados primeiro: as curvas podem usar
        var custom = Items(fc, "CustomSensors").ToList();
        foreach (var s in custom) if (Text(s, "Identifier") is { } id) NewId("sensor:" + id);
        foreach (var s in custom)
        {
            var name = Text(s, "NickName") ?? Text(s, "Name") ?? "Sensor"; var key = Text(s, "Identifier");
            if (key is null) { notes.Add($"O sensor {name} não tem identificador e ficou de fora."); continue; }
            var id = ids["sensor:" + key];
            Strange(s, "CustomSensors", "Identifier", "NickName", "Name", "IsHidden", "SelectedMixFunction", "SelectedTemperatureSensors", "SelectedSensors", "AllowMissingSensor", "Proportional", "SelectedTempSource", "SelectedTime", "TimeInSeconds", "Offset", "SelectedOffset", "FilePath", "File", "Path");
            if ((Sources(s, "SelectedSensors") ?? Sources(s, "SelectedTemperatureSensors")) is { } many) nodes.Add(new MixSensor(id, name, many, SensorOp(s), Prop(s, "AllowMissingSensor") is { ValueKind: JsonValueKind.True }));
            else if ((Num(s, "SelectedTime") ?? Num(s, "TimeInSeconds")) is { } secs && Source(s, "SelectedTempSource") is { } from) nodes.Add(new AverageSensor(id, name, from, (int)Math.Clamp(secs, 2, 600)));
            else if ((Num(s, "Offset") ?? Num(s, "SelectedOffset")) is { } off && Source(s, "SelectedTempSource") is { } from2) nodes.Add(new OffsetSensor(id, name, from2, off, Prop(s, "Proportional") is { ValueKind: JsonValueKind.True }));
            else if ((Text(s, "FilePath") ?? Text(s, "File") ?? Text(s, "Path")) is { } path) { nodes.Add(new FileSensor(id, name, System.IO.Path.GetFileName(path.Replace('\\', '/')))); notes.Add($"O sensor {name} lê um arquivo. Copie o arquivo para a pasta de sensores do Lastro."); }
            else notes.Add($"O sensor {name} é de um tipo que o Lastro não conhece e ficou de fora.");
        }

        var curves = Items(fc, "FanCurves").ToList();
        foreach (var c in curves) if (Text(c, "Name") is { } n && !ids.ContainsKey("curva:" + n)) NewId("curva:" + n);
        string CurveId(string n) => ids.TryGetValue("curva:" + n, out var x) ? x : "?" + n;
        foreach (var c in curves)
        {
            if (Text(c, "Name") is not { } name) { notes.Add("Uma curva sem nome ficou de fora."); continue; }
            var id = CurveId(name);
            if (nodes.Any(n => n.Id == id)) { notes.Add($"Há duas curvas chamadas {name}. Só a primeira veio."); continue; }
            Strange(c, "FanCurves", "Name", "CommandMode", "IsHidden", "SelectedTempSource", "MinimumTemperature", "MaximumTemperature", "MinimumCommand", "MaximumCommand", "Points", "HysteresisConfig", "SelectedHysteresis", "SelectedResponseTime",
                "IdleTemperature", "LoadTemperature", "IdleFanSpeed", "LoadFanSpeed", "SelectedMixFunction", "SelectedFanCurves", "SelectedCommand", "FanSpeed", "Command", "SelectedControl", "SelectedOffset", "Proportional", "MinFanSpeed", "MaxFanSpeed", "Step", "Deadband", "SelectedResponseTimeUp", "SelectedResponseTimeDown");
            if (Num(c, "CommandMode") is not (null or 0)) notes.Add($"A curva {name} está em RPM. Calibre a ventoinha no Lastro antes de usar.");
            var source = Source(c, "SelectedTempSource"); var hold = Hold(c);
            Node? node = null;
            if (Prop(c, "SelectedFanCurves") is { ValueKind: JsonValueKind.Array } mix) node = new MixCurve(id, name, [.. mix.EnumerateArray().Select(x => CurveId(Text(x, "Name") ?? ""))], CurveOp(c));
            else if (Prop(c, "SelectedControl") is { ValueKind: JsonValueKind.Object } sync && Text(sync, "Identifier") is { } target) node = new SyncCurve(id, name, Match(target, "", "controle") ?? "?" + target, Num(c, "SelectedOffset") ?? 0, Prop(c, "Proportional") is { ValueKind: JsonValueKind.True });
            else if (Prop(c, "Points") is { ValueKind: JsonValueKind.Array } pts) node = Points(pts) is { } p ? new GraphCurve(id, name, source ?? "?", p, hold) : null;
            else if (Num(c, "IdleTemperature") is { } it && Num(c, "LoadTemperature") is { } lt && (Num(c, "IdleFanSpeed") ?? Num(c, "MinFanSpeed")) is { } iy && (Num(c, "LoadFanSpeed") ?? Num(c, "MaxFanSpeed")) is { } ly)
                node = Prop(c, "Step") is null && Prop(c, "MinFanSpeed") is null ? new TriggerCurve(id, name, source ?? "?", it, lt, iy, ly, Math.Clamp(Num(c, "SelectedResponseTime") ?? 0, 0, 120)) : new AutoCurve(id, name, source ?? "?", it, lt, iy, ly, Num(c, "Step") ?? 4, Num(c, "Deadband") ?? 2);
            else if (Num(c, "MinimumTemperature") is { } t0 && Num(c, "MaximumTemperature") is { } t1 && Num(c, "MinimumCommand") is { } y0 && Num(c, "MaximumCommand") is { } y1) node = new LinearCurve(id, name, source ?? "?", t0, y0, t1, y1, hold);
            else if ((Num(c, "SelectedCommand") ?? Num(c, "FanSpeed") ?? Num(c, "Command")) is { } flat) node = new FlatCurve(id, name, flat);
            if (node is null) notes.Add($"A curva {name} é de um tipo que o Lastro não conhece e ficou de fora."); else nodes.Add(node);
        }

        var channels = new List<Channel>();
        foreach (var c in Items(fc, "Controls"))
        {
            Strange(c, "Controls", "NickName", "Name", "Identifier", "IsHidden", "Enable", "SelectedFanCurve", "SelectedOffset", "PairedFanSensor", "SelectedStart", "SelectedStop", "MinimumPercent", "MaximumPercent", "SelectedCommandStepUp", "SelectedCommandStepDown", "ManualControlValue", "ManualControl", "ForceApply", "Calibration");
            if (Text(c, "Identifier") is not { } id) continue;
            var name = Text(c, "NickName") ?? Text(c, "Name") ?? id;
            var ours = Match(id, name, "controle");
            if (ours is null) continue;
            var d = inv.Controls.First(x => x.Key == ours);
            var curve = Prop(c, "SelectedFanCurve") is { ValueKind: JsonValueKind.Object } sc && Text(sc, "Name") is { } cn ? CurveId(cn) : null;
            var on = Prop(c, "Enable") is { ValueKind: JsonValueKind.True };
            var manual = Prop(c, "ManualControl") is { ValueKind: JsonValueKind.True };
            if (!on) notes.Add($"{name} estava desligado no outro programa: continua com o firmware.");
            var zero = d is { CanZero: true, Critical: false } && (Num(c, "MinimumPercent") ?? 0) <= 0 && (Num(c, "SelectedStop") ?? 0) > 0;
            var paired = Prop(c, "PairedFanSensor") is { ValueKind: JsonValueKind.Object } pf && Text(pf, "Identifier") is { } pid ? Match(pid, "", "rotação") : null;
            if (channels.Any(x => x.Control == ours)) continue;
            var min = Math.Clamp(Math.Max(Num(c, "MinimumPercent") ?? 0, zero ? 0 : 20), 0, 100);
            channels.Add(new(ours, !on ? ChannelMode.Firmware : manual ? ChannelMode.Manual : curve is null ? ChannelMode.Firmware : ChannelMode.Curve, curve, Math.Clamp(Num(c, "ManualControlValue") ?? 50, 0, 100), false, paired,
                Math.Clamp(Num(c, "SelectedOffset") ?? 0, -100, 100), min, Math.Clamp(Num(c, "MaximumPercent") ?? 100, min, 100), zero, Math.Clamp(Num(c, "SelectedStop") ?? 0, 0, 100), Math.Clamp(Num(c, "SelectedStart") is > 0 and var st ? st : 35, 0, 100), 1500,
                Math.Clamp(Num(c, "SelectedCommandStepUp") ?? 8, 0, 100), Math.Clamp(Num(c, "SelectedCommandStepDown") ?? 8, 0, 100)));
            if (Prop(c, "Calibration") is { ValueKind: JsonValueKind.Array }) notes.Add($"A calibração de {name} não veio: o Lastro mede de novo.");
        }
        DropMissing(nodes, notes);
        if (curves.Count == 0) notes.Add("O arquivo não tem nenhuma curva salva. Ele pode não ser o perfil que está em uso.");
        var bad = matches.Count(m => m.Ours is null);
        if (bad > 0) notes.Add($"{bad} de {matches.Count} peças do arquivo não existem neste PC.");
        var sha = Convert.ToHexString(SHA256.HashData(file));
        return new(version, sha, new("importado-" + sha[..8].ToLowerInvariant(), "Importado", [.. nodes], [.. channels]), matches, notes, [.. unknown], names);
    }

    /// <summary>
    /// A mistura que aceita sensor faltando segue sem ele, e o aviso diz qual. Sensor que ninguém mais usa e que não tem fonte neste PC sai junto.
    /// Uma curva ligada direto num sensor que não existe fica como está: o perfil acusa e não liga.
    /// </summary>
    private static void DropMissing(List<Node> nodes, List<string> notes)
    {
        var dead = new HashSet<string>(); bool Gone(string s) => s.StartsWith('?') || dead.Contains(s);
        for (var again = true; again;)
        {
            again = false;
            foreach (var n in nodes)
                if (n is OffsetSensor or AverageSensor && Gone(n.Sources[0]) || n is MixSensor { AllowPartial: true } m && m.From.All(Gone)) again |= dead.Add(n.Id);
        }
        for (var i = 0; i < nodes.Count; i++)
            if (nodes[i] is MixSensor { AllowPartial: true } m && m.From.Any(Gone) && !dead.Contains(m.Id))
            {
                notes.Add($"{m.Name} ficou sem: {string.Join(", ", m.From.Where(Gone).Select(s => nodes.FirstOrDefault(n => n.Id == s)?.Name ?? s[1..]))}.");
                nodes[i] = m with { From = [.. m.From.Where(s => !Gone(s))] };
            }
        while (nodes.RemoveAll(n => dead.Contains(n.Id) && !nodes.Any(x => x.Sources.Contains(n.Id))) > 0) { }
    }

    /// <summary>As chaves do Lastro para o LibreHardwareMonitor terminam no mesmo identificador que o arquivo usa.</summary>
    private static (string?, MatchKind) Find(string id, string kind, Inventory inv, string[] drives)
    {
        var keys = kind == "controle" ? inv.Controls.Select(c => c.Key).ToArray() : [.. inv.Sensors.Where(s => s.Kind == (kind == "rotação" ? SensorKind.Rpm : SensorKind.Temperature)).Select(s => s.Key)];
        if (keys.FirstOrDefault(k => k == id || k.EndsWith(":" + id, StringComparison.Ordinal)) is { } same) return (same, MatchKind.Same);
        // GPU: o mesmo número de canal, e só quando há uma placa só
        if (id.StartsWith("NVApiWrapper/", StringComparison.Ordinal) && id.LastIndexOf('/') is var i && int.TryParse(id[(i + 1)..], out var n))
        {
            foreach (var prefix in new[] { "nvml:", "lhm:/gpu-nvidia/" })
            {
                var gpu = keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
                if (gpu.Length == 0) continue;
                if (gpu.Select(k => k[prefix.Length..].Split('/')[0]).Distinct().Count() != 1) break;
                var l = gpu.OrderBy(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).ToArray();
                return n < l.Length ? (l[n], MatchKind.Guess) : (null, MatchKind.Missing);
            }
        }
        // Disco: lá o número é o da unidade física, aqui a lista segue a mesma ordem. Só vale quando a quantidade é igual
        foreach (var (theirs, mine) in new[] { ("/nvme/", "nvme:"), ("/ahci/", "sata:") })
            if (id.StartsWith(theirs, StringComparison.Ordinal) && id.EndsWith("/temperature/0", StringComparison.Ordinal))
            {
                var disks = keys.Where(k => k.StartsWith(mine, StringComparison.Ordinal)).ToArray();
                var at = Array.IndexOf(drives.Where(d => d.StartsWith(theirs, StringComparison.Ordinal)).ToArray(), id);
                return at >= 0 && disks.Length == drives.Count(d => d.StartsWith(theirs, StringComparison.Ordinal)) ? (disks[at], MatchKind.Guess) : (null, MatchKind.Missing);
            }
        return (null, MatchKind.Missing);
    }
    /// <summary>Todos os discos que o arquivo cita, na ordem dos números.</summary>
    private static string[] Drives(string text) => [.. System.Text.RegularExpressions.Regex.Matches(text, @"/(?:nvme|ahci)/(\d{1,2})/temperature/0").DistinctBy(m => m.Value).OrderBy(m => int.Parse(m.Groups[1].Value)).Select(m => m.Value)];

    private static Hold? Hold(JsonElement c)
    {
        if (Prop(c, "HysteresisConfig") is { ValueKind: JsonValueKind.Object } h)
            return new(Math.Clamp(Num(h, "HysteresisValueUp") ?? 0, 0, 30), Math.Clamp(Num(h, "HysteresisValueDown") ?? 0, 0, 30), Math.Clamp(Num(h, "ResponseTimeUp") ?? 1, 0, 120), Math.Clamp(Num(h, "ResponseTimeDown") ?? 1, 0, 600), Prop(h, "IgnoreHysteresisAtLimits") is not { ValueKind: JsonValueKind.False });
        return Num(c, "SelectedHysteresis") is { } v ? new(Math.Clamp(v, 0, 30), Math.Clamp(v, 0, 30), Math.Clamp(Num(c, "SelectedResponseTime") ?? 1, 0, 120), Math.Clamp(Num(c, "SelectedResponseTime") ?? 1, 0, 600)) : null;
    }
    private static CurvePoint[]? Points(JsonElement a)
    {
        var l = new List<CurvePoint>();
        foreach (var p in a.EnumerateArray())
        {
            double? x = null, y = null;
            if (p.ValueKind == JsonValueKind.String && p.GetString()!.Split(',', ';') is [var sx, var sy] && double.TryParse(sx, CultureInfo.InvariantCulture, out var dx) && double.TryParse(sy, CultureInfo.InvariantCulture, out var dy)) (x, y) = (dx, dy);
            else if (p.ValueKind == JsonValueKind.Object) (x, y) = (Num(p, "X") ?? Num(p, "Temperature"), Num(p, "Y") ?? Num(p, "Command"));
            if (x is null || y is null) return null;
            l.Add(new(x.Value, y.Value));
        }
        return [.. l.OrderBy(p => p.C).DistinctBy(p => p.C)];
    }
    // O arquivo tem duas listas com ordens diferentes: SensorMixFunction e MixFunction
    private static MixOp SensorOp(JsonElement e) => Num(e, "SelectedMixFunction") switch { 0 => MixOp.Average, 2 => MixOp.Min, 3 => MixOp.Sum, 4 => MixOp.Subtract, _ => MixOp.Max };
    private static MixOp CurveOp(JsonElement e) => Num(e, "SelectedMixFunction") switch { 1 => MixOp.Sum, 2 => MixOp.Average, 3 => MixOp.Min, 4 => MixOp.Subtract, _ => MixOp.Max };
    private static JsonElement? Prop(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    private static string? Text(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() is { Length: < 400 } s ? s : null : null;
    private static double? Num(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
    private static IEnumerable<JsonElement> Items(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Take(256) : [];
}
