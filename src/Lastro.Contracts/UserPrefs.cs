using System.Text.Json;

namespace Lastro.Contracts;

public sealed record ThermalSetupPair(string? Sensor, bool IgnoreTachometer = false);

/// <summary>Overlay de jogo. Janela própria do Lastro, por cima do jogo, sem injeção.</summary>
/// <param name="Corner">Canto da tela do jogo: "Superior esquerdo", "Superior direito", "Inferior esquerdo" ou "Inferior direito".</param>
/// <param name="Size">Escala do texto, em %: 80 a 200.</param>
/// <param name="Opacity">Opacidade do fundo, em %: 0 a 100. O texto fica sempre opaco.</param>
/// <param name="Items">O que mostrar, nesta ordem: fps, baixo, tempo, grafico, gpu, cpu, energia, modo.</param>
/// <param name="HideFromCapture">Some de gravações e transmissões.</param>
/// <param name="BenchSeconds">Duração da medição de benchmark. Zero: até apertar o atalho de novo.</param>
/// <param name="Rtss">Manda o mesmo texto para o outro programa, se ele estiver aberto. Para tela cheia exclusiva, onde nenhuma janela fica por cima.</param>
public sealed record OverlayPrefs(bool On = true, string Corner = "Superior esquerdo", int OffsetX = 16, int OffsetY = 16, int Size = 100, int Opacity = 75,
    string[]? Items = null, bool HideFromCapture = false, bool Rtss = false, int BenchSeconds = 60, string Font = "Segoe UI", string Palette = "Menta", string Layout = "Compacto")
{
    public static readonly string[] AllItems = ["fps", "baixo", "tempo", "grafico", "gputemp", "gpuuse", "cputemp", "cpuuse", "ram", "vram", "gpuclock", "cpuclock", "gpuw", "cpuw", "memtemp", "fan1", "fan2", "download", "upload", "energia", "modo", "medindo", "status"];
    public static readonly string[] Fonts = ["Segoe UI", "Bahnschrift", "Consolas"];
    public static readonly string[] Palettes = ["Menta", "Branco", "Azul", "Âmbar"];
    public static readonly string[] Layouts = ["Compacto", "Detalhado"];
    public static readonly string[] DetailedItems = ["fps", "baixo", "tempo", "grafico", "gputemp", "gpuuse", "cputemp", "cpuuse", "ram", "vram", "gpuclock", "cpuclock", "gpuw", "cpuw", "memtemp", "fan1", "fan2", "download", "upload", "modo", "medindo", "status"];
    public static readonly string[] DefaultItems = ["fps", "baixo", "tempo", "grafico", "gputemp", "gpuuse", "cputemp", "cpuuse", "ram", "vram", "medindo", "status"];
    public static readonly string[] Corners = ["Superior esquerdo", "Superior direito", "Inferior esquerdo", "Inferior direito"];
    public const string Hotkey = "Ctrl+Shift+F10", BenchHotkey = "Ctrl+Shift+F11";
    public static readonly int[] BenchChoices = [0, 30, 60, 120, 300];
    public string[] Shown => Items is null ? DefaultItems : NormalizeItems(Items);
    private static string[] NormalizeItems(string[] items) => items.SelectMany<string, string>(key => key switch
    {
        "gpu" => ["gputemp", "gpuuse"], "cpu" => ["cputemp", "cpuuse"],
        "fan" => ["fan1", "fan2"], "rede" => ["download", "upload"], _ => [key]
    }).Where(AllItems.Contains).Distinct().ToArray();
    public OverlayPrefs MoveItem(string key, int delta)
    {
        var items = Shown.ToArray();
        int i = Array.IndexOf(items, key), j = i + delta;
        if (i < 0 || j < 0 || j >= items.Length) return this;
        (items[i], items[j]) = (items[j], items[i]);
        return this with { Items = items };
    }

    public OverlayPrefs Valid() => this with
    {
        Corner = Corners.Contains(Corner) ? Corner : Corners[0],
        OffsetX = Math.Clamp(OffsetX, 0, 2000), OffsetY = Math.Clamp(OffsetY, 0, 2000),
        Size = Math.Clamp(Size, 80, 200), Opacity = Math.Clamp(Opacity, 0, 100), BenchSeconds = BenchChoices.Contains(BenchSeconds) ? BenchSeconds : 60,
        Items = Items is null ? null : NormalizeItems(Items),
        Font = Fonts.Contains(Font) ? Font : Fonts[0],
        Palette = Palettes.Contains(Palette) ? Palette : Palettes[0],
        Layout = Layouts.Contains(Layout) ? Layout : Layouts[0],
    };
}

/// <summary>Preferências da pessoa. Ficam no perfil dela, fora do banco, e servem à tela e ao ícone da bandeja.</summary>
/// <param name="RestW">Consumo do resto do PC, informado pela pessoa. Zero desliga a estimativa do PC inteiro.</param>
/// <param name="Efficiency">Eficiência da fonte, de 0,5 a 1.</param>
/// <param name="HeatShown">Sensores no gráfico de temperaturas. A posição é a cor. Zero é lugar vago.</param>
/// <param name="HeatNotice">Notificação dos alertas de temperatura e ventoinha.</param>
/// <param name="GpuAlertC">Zero desliga.</param>
/// <param name="LookForUpdate">Procurar versão nova do Lastro ao abrir e de hora em hora.</param>
/// <param name="Bar">Temperaturas e baterias na barra de tarefas do Windows, ao lado do relógio.</param>
/// <param name="BarNet">Download e upload de agora na barra de tarefas.</param>
/// <param name="LookEvery">De quantos em quantos dias procurar versões novas de programas e drivers. Zero desliga. Só procura e avisa.</param>
/// <param name="Language">"pt" ou "en" para fixar. Vazio ou nulo segue o Windows.</param>
/// <param name="Setup">Falso: a configuração inicial ainda não foi vista. Nulo é de quem já usava o Lastro antes dela, e não a vê sozinha.</param>
/// <param name="DiskAlertPct">Aviso quando sobra menos que isto. Zero desliga.</param>
public sealed record UserPrefs(string Theme = "sistema", double Tariff = 0.16, string Currency = "US$", string StartPage = "Visão geral", string StartPeriod = "Hoje", bool Compare = true,
    double RestW = 0, double Efficiency = 0.9, string[]? Cards = null, bool CrashNotice = true, int GpuAlertC = 0, int DiskAlertPct = 0, bool StoppedNotice = true, string Tray = "Energia e GPU", long[]? HeatShown = null, bool HeatNotice = true,
    bool Fahrenheit = false, string[]? TrayTemperatures = null, string[]? TemperatureOrder = null, string[]? FanOrder = null,
    int ThermalSetupStep = 0, Dictionary<string, ThermalSetupPair>? ThermalSetupPairs = null, OverlayPrefs? Overlay = null, string[]? Board = null, bool NetNotice = false, bool DiskHealthNotice = true, int Zoom = 0, string Sky = "Maré", bool LookForUpdate = true,
    bool Bar = true, bool BarCpu = true, bool BarGpu = true, bool BarBatteries = true, string? Language = null, bool? Setup = null, bool BarNet = true, int LookEvery = 7)
{
    public const int TrayTemperatureLimit = 12;
    public static readonly string[] DefaultCards = ["Energia", "Rede", "Em atividade", "Saúde"];
    public string[] ShownCards => Cards is { Length: 4 } ? Cards : DefaultCards;
    public OverlayPrefs OverlayNow => Overlay ?? new();

    /// <summary>LASTRO_TELA troca o arquivo em teste, para não mexer nas preferências de verdade.</summary>
    public static string File { get; } = Environment.GetEnvironmentVariable("LASTRO_TELA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lastro", "tela.json");
    public static UserPrefs Now { get; private set; } = First(System.Globalization.RegionInfo.CurrentRegion.ISOCurrencySymbol);
    /// <summary>Primeira vez neste PC: a moeda é a da região do Windows, com um preço de partida que a pessoa troca pelo da conta.</summary>
    public static UserPrefs First(string iso) => Money(iso) with { Language = "", Setup = false };
    private static UserPrefs Money(string iso) => iso switch { "BRL" => new(Tariff: .9, Currency: "R$"), "EUR" => new(Tariff: .28, Currency: "€"), "GBP" => new(Tariff: .27, Currency: "£"), _ => new() };
    private static DateTime _stamp;

    /// <summary>Lê de novo só se o arquivo mudou.</summary>
    public static UserPrefs Refresh()
    {
        try
        {
            var at = System.IO.File.GetLastWriteTimeUtc(File);
            if (at == _stamp) return Now;
            Now = JsonSerializer.Deserialize<UserPrefs>(System.IO.File.ReadAllText(File)) is { } p && p.Tariff is >= 0 and < 100 && p.Efficiency is >= .5 and <= 1 && p.RestW is >= 0 and <= 500 && p is { Theme: not null, Currency: not null, StartPage: not null, StartPeriod: not null, Tray: not null }
                ? p with
                {
                    TrayTemperatures = ValidKeys(p.TrayTemperatures, TrayTemperatureLimit),
                    TemperatureOrder = ValidKeys(p.TemperatureOrder, 1024),
                    FanOrder = ValidKeys(p.FanOrder, 1024),
                    LookEvery = Math.Clamp(p.LookEvery, 0, 90),
                    ThermalSetupStep = Math.Clamp(p.ThermalSetupStep, 0, 5),
                    Overlay = p.Overlay?.Valid(),
                    ThermalSetupPairs = p.ThermalSetupPairs?.Where(pair => KeyOk(pair.Key) &&
                        pair.Value is { } v && (v.Sensor is null || KeyOk(v.Sensor) && !v.IgnoreTachometer)).Take(64)
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                }
                : new();
            _stamp = at;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { /* sem arquivo, vale o padrão */ }
        return Now;
    }

    /// <returns>Falso quando o arquivo não pôde ser gravado.</returns>
    public static bool Save(UserPrefs p)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File + ".novo", JsonSerializer.Serialize(p));
            System.IO.File.Move(File + ".novo", File, true);
            _stamp = System.IO.File.GetLastWriteTimeUtc(File);
            Now = p;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string[]? ValidKeys(string[]? keys, int max) =>
        keys?.Where(KeyOk).Distinct(StringComparer.Ordinal).Take(max).ToArray();
    private static bool KeyOk(string? key) => !string.IsNullOrWhiteSpace(key) && key.Length <= 512;
}
