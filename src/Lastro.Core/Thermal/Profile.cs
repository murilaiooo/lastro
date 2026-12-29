using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lastro.Core.Thermal;

public enum MixOp { Max, Min, Average, Sum, Subtract }
public enum ChannelMode { Firmware, Manual, Curve }

/// <summary>Uma peça do perfil: sensor criado pela pessoa ou curva. As fontes são a chave de um sensor ou o Id de outra peça.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "tipo", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(MixSensor), "sensor-mistura")]
[JsonDerivedType(typeof(AverageSensor), "sensor-media")]
[JsonDerivedType(typeof(OffsetSensor), "sensor-ajuste")]
[JsonDerivedType(typeof(FileSensor), "sensor-arquivo")]
[JsonDerivedType(typeof(LinearCurve), "linear")]
[JsonDerivedType(typeof(GraphCurve), "grafico")]
[JsonDerivedType(typeof(MixCurve), "mistura")]
[JsonDerivedType(typeof(TriggerCurve), "gatilho")]
[JsonDerivedType(typeof(FlatCurve), "fixa")]
[JsonDerivedType(typeof(SyncCurve), "espelho")]
[JsonDerivedType(typeof(AutoCurve), "automatica")]
public abstract record Node(string Id, string Name)
{
    [JsonIgnore] public virtual IReadOnlyList<string> Sources => [];
    /// <summary>Sai em °C. As outras saem em % ou RPM.</summary>
    [JsonIgnore] public virtual bool Temperature => false;
}

public sealed record MixSensor(string Id, string Name, string[] From, MixOp Op, bool AllowPartial = false) : Node(Id, Name) { public override IReadOnlyList<string> Sources => From; public override bool Temperature => true; }
/// <param name="MinCover">Parte da janela que precisa ter leitura.</param>
public sealed record AverageSensor(string Id, string Name, string From, int WindowS, double MinCover = 0.5) : Node(Id, Name) { public override IReadOnlyList<string> Sources => [From]; public override bool Temperature => true; }
public sealed record OffsetSensor(string Id, string Name, string From, double Offset, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Proportional = false) : Node(Id, Name) { public override IReadOnlyList<string> Sources => [From]; public override bool Temperature => true; }
/// <param name="File">Só o nome do arquivo .sensor. A pasta é fixa e quem lê é o serviço.</param>
public sealed record FileSensor(string Id, string Name, string File, int StaleS = 10) : Node(Id, Name) { public override bool Temperature => true; }

/// <summary>Segura a curva contra vai e vem. A referência é a última temperatura aceita, não a anterior.</summary>
/// <param name="IgnoreAtEnds">Nos extremos da curva a resposta é na hora.</param>
public sealed record Hold(double UpC = 2, double DownC = 3, double UpS = 1, double DownS = 3, bool IgnoreAtEnds = true);
public sealed record LinearCurve(string Id, string Name, string From, double T0, double Y0, double T1, double Y1, Hold? Hold = null) : Node(Id, Name) { public override IReadOnlyList<string> Sources => [From]; }
public sealed record CurvePoint(double C, double Y);
public sealed record GraphCurve(string Id, string Name, string From, CurvePoint[] Points, Hold? Hold = null) : Node(Id, Name) { public override IReadOnlyList<string> Sources => [From]; }
public sealed record MixCurve(string Id, string Name, string[] From, MixOp Op) : Node(Id, Name) { public override IReadOnlyList<string> Sources => From; }
/// <param name="ResponseS">Tempo seguido além da temperatura antes de trocar de velocidade.</param>
public sealed record TriggerCurve(string Id, string Name, string From, double IdleC, double LoadC, double IdleY, double LoadY, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double ResponseS = 0) : Node(Id, Name) { public override IReadOnlyList<string> Sources => [From]; }
public sealed record FlatCurve(string Id, string Name, double Y) : Node(Id, Name);
/// <param name="Control">Chave do controle copiado.</param>
/// <param name="Offset">Pontos somados ou, se proporcional, porcentagem.</param>
public sealed record SyncCurve(string Id, string Name, string Control, double Offset = 0, bool Proportional = false) : Node(Id, Name) { public override IReadOnlyList<string> Sources => ["@" + Control]; }
/// <summary>Sobe quando a temperatura passa da faixa e desce devagar quando sobra folga.</summary>
public sealed record AutoCurve(string Id, string Name, string From, double IdleC, double LoadC, double MinY, double MaxY, double Step = 4, double DeadC = 2, double ResponseS = 4) : Node(Id, Name) { public override IReadOnlyList<string> Sources => [From]; }

public sealed record Band(double From, double To);

/// <summary>O que a pessoa quer de um controle. Os limites da peça valem sempre por cima disto.</summary>
/// <param name="Rpm">A curva sai em RPM. Exige calibração.</param>
/// <param name="StopPct">Abaixo disto, para. Só se a peça aceitar parar e <paramref name="AllowZero"/>.</param>
/// <param name="StartPct">Empurrão para sair do zero.</param>
/// <param name="UpPerS">Pontos por segundo. Zero é na hora.</param>
/// <param name="Avoid">Faixas com ruído ou vibração: o comando pula para o lado de cima.</param>
/// <param name="EmergencyC">Passou disto, 100 %. Nulo usa o padrão da peça.</param>
/// <param name="Guard">Sensores que disparam a emergência. Vazio usa as fontes da curva.</param>
public sealed record Channel(string Control, ChannelMode Mode = ChannelMode.Firmware, string? Curve = null, double ManualPct = 50, bool Rpm = false, string? Paired = null,
    double OffsetPct = 0, double MinPct = 20, double MaxPct = 100, bool AllowZero = false, double StopPct = 0, double StartPct = 35, int KickMs = 1500,
    double UpPerS = 8, double DownPerS = 4, Band[]? Avoid = null, double? EmergencyC = null, string[]? Guard = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IgnoreTachometer = false)
{
    public string? Tachometer(ControlDescriptor d) => IgnoreTachometer ? null : Paired ?? d.Rpm;
}

public sealed record ProfileIssue(string Path, string Text, bool Fatal = true);

/// <summary>Um perfil inteiro. Trocar de perfil troca tudo de uma vez.</summary>
public sealed record ThermalProfile(string Id, string Name, Node[] Nodes, Channel[] Channels, int Format = 1)
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() }, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16, AllowOutOfOrderMetadataProperties = true };
    public const int MaxNodes = 64, MaxPoints = 40, MaxChannels = 128;

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static ThermalProfile FromJson(string json)
    {
        if (json is null) throw new InvalidDataException("Perfil vazio."); // um arquivo estragado pode trazer nulo aqui
        if (json.Length > 256_000) throw new InvalidDataException("Perfil grande demais.");
        try { return JsonSerializer.Deserialize<ThermalProfile>(json, Json) is { Nodes: not null, Channels: not null } p && p.Nodes.All(n => n is not null) && p.Channels.All(c => c is not null) ? p : throw new InvalidDataException("Perfil vazio."); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { throw new InvalidDataException("Perfil ilegível: " + e.Message, e); }
    }

    /// <summary>Confere tudo antes de valer: limites, referências, ciclos e o que a peça aceita. Uma falha grave impede a ativação.</summary>
    /// <param name="calibrated">Controles com calibração desta mesma peça.</param>
    public List<ProfileIssue> Check(Inventory inv, IReadOnlySet<string> calibrated)
    {
        var l = new List<ProfileIssue>();
        void Bad(string path, string text, bool fatal = true) => l.Add(new(path, text, fatal));
        if (Format != 1) Bad("", "O perfil é de uma versão mais nova do Lastro.");
        if (Id is not { Length: > 0 and <= 40 } || Name is not { Length: > 0 and <= 60 }) Bad("", "O perfil precisa de nome.");
        if (Nodes.Length > MaxNodes || Channels.Length > MaxChannels)
            return [new("", $"Use até {MaxNodes} curvas e sensores e {MaxChannels} canais.")];
        if (Nodes.Any(n => n is null || n.Id is not { Length: > 0 and <= 128 } || n.Id.StartsWith('@') ||
            n.Sources is null || n.Sources.Any(s => s is not { Length: > 0 and <= 256 }) ||
            n is GraphCurve { Points: { } points } && points.Any(p => p is null)) ||
            Channels.Any(c => c is null || c.Control is not { Length: > 0 and <= 256 } || !Enum.IsDefined(c.Mode) ||
                c.Avoid?.Any(b => b is null) == true))
            return [new("", "Há identificadores, fontes ou canais inválidos no perfil.")];
        var nodes = new Dictionary<string, Node>();
        foreach (var n in Nodes) if (n.Id is not { Length: > 0 } || !nodes.TryAdd(n.Id, n)) Bad(n.Name, "Identificador repetido ou vazio.");
        var temps = inv.Sensors.Where(s => s.Kind == SensorKind.Temperature).Select(s => s.Key).ToHashSet();
        var controls = inv.Controls.ToDictionary(c => c.Key);
        static bool Pct(double v) => v is >= 0 and <= 100;
        static bool C(double v) => v is >= -20 and <= 125;
        var rpm = Channels.Where(c => c is { Rpm: true, Curve: not null }).Select(c => c.Curve!).ToHashSet();

        foreach (var n in Nodes)
        {
            void Temp(string s) { if (nodes.TryGetValue(s, out var x) ? !x.Temperature : !temps.Contains(s)) Bad(n.Name, nodes.ContainsKey(s) ? "Usa uma curva onde cabe um sensor." : $"O sensor não existe neste PC: {s}"); }
            void Curve(string s) { if (!nodes.TryGetValue(s, out var x) || x.Temperature) Bad(n.Name, "Usa uma curva que não existe."); }
            void Y(params double[] v) { if (v.Any(y => rpm.Contains(n.Id) ? y is not (>= 0 and <= 30_000) : !Pct(y))) Bad(n.Name, rpm.Contains(n.Id) ? "Rotação fora de 0 a 30.000." : "Velocidade fora de 0 a 100 %."); }
            void H(Hold? h) { if (h is not null && !(h.UpC is >= 0 and <= 30 && h.DownC is >= 0 and <= 30 && h.UpS is >= 0 and <= 120 && h.DownS is >= 0 and <= 600)) Bad(n.Name, "Histerese fora do limite."); }
            switch (n)
            {
                case MixSensor m: if (m.From is not { Length: >= 1 and <= 16 }) Bad(n.Name, "Escolha de 1 a 16 sensores."); else foreach (var s in m.From) Temp(s); break;
                case AverageSensor a: Temp(a.From); if (a.WindowS is < 2 or > 600 || a.MinCover is not (>= 0.1 and <= 1)) Bad(n.Name, "A janela vai de 2 a 600 s."); break;
                case OffsetSensor o:
                    Temp(o.From);
                    if (!(Math.Abs(o.Offset) <= (o.Proportional ? 100 : 50)))
                        Bad(n.Name, o.Proportional ? "O ajuste proporcional vai de −100 a 100 %." : "O ajuste vai de −50 a 50 °C.");
                    break;
                case FileSensor f: if (!SafeFile(f.File) || f.StaleS is < 2 or > 3600) Bad(n.Name, "Use só o nome de um arquivo .sensor, sem pasta."); break;
                case LinearCurve x: Temp(x.From); Y(x.Y0, x.Y1); H(x.Hold); if (!C(x.T0) || !C(x.T1) || !(x.T0 < x.T1)) Bad(n.Name, "A primeira temperatura tem de ser menor que a segunda."); if (x.Y1 < x.Y0) Bad(n.Name, "A velocidade cai quando esquenta.", false); break;
                case GraphCurve g:
                    Temp(g.From); H(g.Hold);
                    if (g.Points is not { Length: >= 2 and <= MaxPoints }) { Bad(n.Name, $"Use de 2 a {MaxPoints} pontos."); break; }
                    Y([.. g.Points.Select(p => p.Y)]);
                    for (var i = 0; i < g.Points.Length; i++)
                    {
                        if (!C(g.Points[i].C) || i > 0 && !(g.Points[i].C > g.Points[i - 1].C)) { Bad(n.Name, "As temperaturas precisam crescer, sem repetir."); break; }
                        if (i > 0 && g.Points[i].Y < g.Points[i - 1].Y) { Bad(n.Name, "A velocidade cai quando esquenta.", false); break; }
                    }
                    break;
                case MixCurve m: if (m.From is not { Length: >= 1 and <= 16 }) Bad(n.Name, "Escolha de 1 a 16 curvas."); else foreach (var s in m.From) Curve(s); break;
                case TriggerCurve t: Temp(t.From); Y(t.IdleY, t.LoadY); if (!C(t.IdleC) || !C(t.LoadC) || !(t.IdleC < t.LoadC)) Bad(n.Name, "A temperatura de repouso tem de ser menor que a de carga."); if (t.ResponseS is not (>= 0 and <= 120)) Bad(n.Name, "O tempo de resposta vai de 0 a 120 s."); break;
                case FlatCurve f: Y(f.Y); break;
                case SyncCurve s: if (!controls.ContainsKey(s.Control)) Bad(n.Name, "O controle copiado não existe neste PC."); if (!(Math.Abs(s.Offset) <= 100)) Bad(n.Name, "Ajuste fora do limite."); break;
                case AutoCurve a: Temp(a.From); Y(a.MinY, a.MaxY); if (!C(a.IdleC) || !C(a.LoadC) || !(a.IdleC < a.LoadC) || !(a.MinY < a.MaxY) || a.Step is not (> 0 and <= 50) || a.DeadC is not (>= 0 and <= 20) || a.ResponseS is not (>= 1 and <= 120)) Bad(n.Name, "Faixa ou passo inválido."); break;
            }
        }

        foreach (var g in Channels.GroupBy(c => c.Control).Where(g => g.Count() > 1)) Bad(g.Key, "O mesmo controle aparece duas vezes.");
        foreach (var c in Channels)
        {
            if (!controls.TryGetValue(c.Control, out var d)) { Bad(c.Control, "O controle não existe neste PC.", c.Mode != ChannelMode.Firmware); continue; }
            if (c.Mode == ChannelMode.Firmware) continue;
            if (d.Blocked is { } why) Bad(d.Name, why);
            if (!Pct(c.MinPct) || !Pct(c.MaxPct) || !(c.MinPct <= c.MaxPct) || !Pct(c.StopPct) || !Pct(c.StartPct) || !Pct(c.ManualPct) || !(Math.Abs(c.OffsetPct) <= 100)) Bad(d.Name, "Porcentagem fora de 0 a 100.");
            if (c.UpPerS is not (>= 0 and <= 100) || c.DownPerS is not (>= 0 and <= 100) || c.KickMs is < 0 or > 10_000) Bad(d.Name, "Passo ou empurrão fora do limite.");
            if (c.AllowZero && (d.Critical || !d.CanZero)) Bad(d.Name, d.Critical ? "Ventoinha de processador ou bomba não pode parar." : "Esta peça não confirmou que pode parar.");
            if (c.EmergencyC is { } e && e is not (>= 40 and <= 110)) Bad(d.Name, "A temperatura de emergência vai de 40 a 110 °C.");
            if (c.Avoid is { } z && (z.Length > 8 || z.Any(b => !(b.From < b.To) || !Pct(b.From) || !Pct(b.To) || b.To - b.From > 40 || b.To > Math.Min(c.MaxPct, d.MaxPct)))) Bad(d.Name, "Faixa evitada inválida.");
            if (c.Guard is { } guards && guards.Any(s => !temps.Contains(s))) Bad(d.Name, "Um sensor de emergência não existe neste PC.");
            if (c.Paired is { } p && (c.IgnoreTachometer || inv.Sensors.All(s => s.Key != p || s.Kind != SensorKind.Rpm))) Bad(d.Name, "Selecione um medidor de rotação válido.");
            if (c.Mode == ChannelMode.Curve && c.Rpm && !calibrated.Contains(c.Control)) Bad(d.Name, "Curva em RPM precisa de calibração com este tacômetro.");
            if (c.Mode == ChannelMode.Curve && (c.Curve is null || !nodes.TryGetValue(c.Curve, out var v) || v.Temperature)) Bad(d.Name, "Escolha uma curva.");
        }
        if (Order() is null) Bad("", "As curvas formam um círculo: uma depende da outra.");
        return l;
    }

    public static bool SafeFile(string? f) => f is { Length: > 7 and <= 80 } && f.EndsWith(".sensor", StringComparison.OrdinalIgnoreCase) && f.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ' ') && !f.Contains("..") && f[0] != ' ';

    /// <summary>Ordem de cálculo, com as fontes antes. "@chave" é o controle. Nulo quando há círculo.</summary>
    public List<string>? Order()
    {
        var nodes = new Dictionary<string, Node>(); foreach (var n in Nodes) nodes.TryAdd(n.Id, n);
        var chans = new Dictionary<string, Channel>(); foreach (var c in Channels) chans.TryAdd("@" + c.Control, c);
        var state = new Dictionary<string, int>(); var o = new List<string>();
        bool Go(string id)
        {
            if (!nodes.ContainsKey(id) && !chans.ContainsKey(id)) return true; // sensor de verdade
            if (state.TryGetValue(id, out var s)) return s == 2;
            state[id] = 1;
            var from = nodes.TryGetValue(id, out var n) ? n.Sources : chans[id] is { Mode: ChannelMode.Curve, Curve: { } c } ? [c] : [];
            foreach (var x in from) if (!Go(x)) return false;
            state[id] = 2; o.Add(id);
            return true;
        }
        foreach (var id in nodes.Keys.Concat(chans.Keys)) if (!Go(id)) return null;
        return o;
    }
}
