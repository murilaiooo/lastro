using System.Globalization;
using Lastro.Core.Thermal;

namespace Lastro.Contracts;

/// <summary>Uma linha do overlay. A mesma lista vira desenho na janela do Lastro e texto no outro programa.</summary>
/// <param name="Kind">fps (número grande), grafico, medindo (benchmark em andamento), ou linha comum.</param>
/// <param name="Warn">Valor fora do normal, em cor de aviso.</param>
public sealed record OverlayRow(string Kind, string Label, string Value, bool Warn = false);

/// <summary>O que o overlay mostra, a partir dos dados de agora. Sem desenho aqui: só texto, em português, com vírgula decimal.</summary>
public static class OverlayText
{
    private static CultureInfo Pt => Lang.Culture;

    public static List<OverlayRow> Rows(FramesLive f, LiveReply? live, OverlayPrefs p, ThermalLive? heat = null, bool fahrenheit = false)
    {
        var rows = new List<OverlayRow>();
        string Deg(double? c) => c is { } v ? TemperatureDisplay.Format(v, fahrenheit) : "-";
        if (f.Why is { } why) { if (p.Shown.Contains("status")) rows.Add(new("linha", Lang.Show("Quadros"), Lang.Show(why), true)); return rows; }
        foreach (var item in p.Shown)
            switch (item)
            {
                case "fps": rows.Add(new("fps", "FPS", f.Fps is { } fps ? N(fps, 0) : "–")); break;
                case "baixo": rows.Add(new("linha", "1 % baixo", f.Low1Fps is { } l ? N(l, 0) : "–", f.Low1Fps is { } lo && f.Fps is { } a && lo < a * 0.5)); break;
                case "tempo": rows.Add(new("linha", "Quadro", f.FrameMs is { } ms ? N(ms, 1) + " ms" : "–")); break;
                case "grafico": if (f.Graph.Length > 1) rows.Add(new("grafico", "", "")); break;
                case "gputemp": rows.Add(new("linha", "Temp. GPU", Deg(live?.GpuC), live?.GpuC >= 83)); break;
                case "gpuuse": rows.Add(new("linha", "Uso GPU", live?.GpuPct is { } g ? N(g, 0) + " %" : "-")); break;
                case "cputemp": rows.Add(new("linha", "Temp. CPU", Deg(CpuC(heat)))); break;
                case "cpuuse": rows.Add(new("linha", "Uso CPU", live?.CpuPct is { } cpu ? N(cpu, 0) + " %" : "-")); break;
                case "ram": rows.Add(new("linha", "RAM", live?.RamMib is { } ram ? N(ram / 1024.0, 1) + " GiB" : "-")); break;
                case "vram": rows.Add(new("linha", "VRAM", live?.VramMib is { } vram ? N(vram / 1024.0, 1) + " GiB" : "-")); break;
                case "gpuclock": rows.Add(new("linha", "Clock GPU", live?.GpuMhz is { } gm ? N(gm, 0) + " MHz" : "-")); break;
                case "cpuclock": rows.Add(new("linha", "Clock CPU", live?.CpuGhz is { } cg ? N(cg, 2) + " GHz" : "-")); break;
                case "gpuw": rows.Add(new("linha", "Potência GPU", live?.GpuW is { } gpuWatts ? N(gpuWatts, 0) + " W" : "-")); break;
                case "cpuw": rows.Add(new("linha", "Potência CPU", live?.CpuW is { } cw0 ? N(cw0, 0) + " W" : "-")); break;
                case "memtemp": rows.Add(new("linha", "Memória GPU", Deg(Temp(heat, s => s.Hardware.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && s.Name.Contains("Memory Junction", StringComparison.OrdinalIgnoreCase))))); break;
                case "fan1": case "fan2":
                    var index = item == "fan1" ? 0 : 1;
                    var rpm = heat is { Simulated: false } ? heat.Sensors.FirstOrDefault(s => s.Kind == SensorKind.Rpm && s.Key.StartsWith("nvml:", StringComparison.Ordinal) && s.Key.EndsWith("/fan/" + index, StringComparison.Ordinal) && Fresh(s))?.Value : null;
                    rows.Add(new("linha", "Fan GPU " + (index + 1), rpm is { } r ? N(r, 0) + " RPM" : "-"));
                    break;
                case "download": rows.Add(new("linha", "Download", live?.RxMbit is { } rx ? N(rx, 1) + " Mbps" : "-")); break;
                case "upload": rows.Add(new("linha", "Upload", live?.TxMbit is { } tx ? N(tx, 1) + " Mbps" : "-")); break;
                case "medindo": if (f.BenchMs is { } bench) rows.Add(new("medindo", "Medindo", f.BenchLimitS is > 0 and var lim ? $"{Clock(bench)} de {Clock(lim * 1000L)}" : Clock(bench))); break;
                case "status": break;
                case "energia": if (live is { CpuW: { } cw, GpuW: { } gw }) rows.Add(new("linha", "CPU + GPU", N(cw + gw, 0) + " W")); break;
                case "modo": if (Mode(f.PresentMode) is { } m) rows.Add(new("linha", "Tela", m, m == "Compositor")); break;
            }
        return Lang.English ? [.. rows.Select(r => r with { Label = Lang.Show(r.Label), Value = Lang.Show(r.Value) })] : rows;
    }

    /// <summary>Modo de apresentação em uma palavra. "Compositor" quer dizer que o Windows está montando a tela: costuma somar atraso.</summary>
    public static string? Mode(string? m) => m switch
    {
        null or "" => null,
        "Hardware: Independent Flip" or "Hardware Composed: Independent Flip" => "Direta",
        "Hardware: Legacy Flip" or "Hardware: Legacy Copy to front buffer" => "Exclusiva",
        _ when m.StartsWith("Composed", StringComparison.Ordinal) => "Compositor",
        _ => null,
    };

    /// <summary>Texto puro, uma linha por item, para o outro programa. O gráfico fica de fora.</summary>
    public static string Plain(IEnumerable<OverlayRow> rows) =>
        string.Join("\n", rows.Where(r => r.Kind != "grafico").Select(r => r.Kind == "fps" ? $"{r.Value} FPS" : r.Kind == "medindo" ? $"● {r.Label} {r.Value}" : $"{r.Label} {r.Value}"));

    /// <summary>Temperatura do processador inteiro, a mesma do overlay e da barra de tarefas.</summary>
    public static double? CpuC(ThermalLive? heat) => Temp(heat, s => SensorGroup.Of(s.Key) == "cpu" && s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)) ?? Temp(heat, s => SensorGroup.Of(s.Key) == "cpu")
        ?? Temp(heat, s => s.Name == Nct6687.CpuName); // a placa-mãe mede a mesma peça por outro caminho, como nas telas do Lastro
    public static bool HasCpu(ThermalLive? heat) => heat is { Simulated: false } && heat.Sensors.Any(s => s.Kind == SensorKind.Temperature && s.Present && (SensorGroup.Of(s.Key) == "cpu" || s.Name == Nct6687.CpuName));
    /// <summary>Uma leitura perdida, com outro programa segurando o sensor, não apaga o número: a resposta anterior vale por mais uns segundos.</summary>
    public static bool Replaces(ThermalLive now, ThermalLive? was, long wasAgeMs) => CpuC(now) is not null || CpuC(was) is null || wasAgeMs is < 0 or > 6000;

    private static string Clock(long ms) => $"{ms / 60_000}:{ms / 1000 % 60:00}";
    private static string N(double v, int d) => v.ToString(d == 0 ? "0" : d == 2 ? "0.00" : "0.0", Pt);
    private static bool Fresh(SensorRow s) => s.Present && s.Why == Quality.Good && s.Value is not null && double.IsFinite(s.Value.Value) && s.AgeMs >= 0 && s.AgeMs <= 3L * Math.Max(1000, s.CadenceMs); // o mesmo prazo do serviço e das telas: com um jogo pesado a leitura atrasa
    private static double? Temp(ThermalLive? heat, Func<SensorRow, bool> match) =>
        heat is { Simulated: false } ? heat.Sensors.FirstOrDefault(s => s.Kind == SensorKind.Temperature && Fresh(s) && match(s))?.Value : null;
    private static string Values(params string?[] values) => values.All(x => x is null) ? "-" : string.Join(" / ", values.Select(x => x ?? "-"));
    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(x => x is not null));
}
