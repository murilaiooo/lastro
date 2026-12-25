using Lastro.Core.Thermal;

namespace Lastro.Contracts;

/// <param name="Kind">cpu, gpu, mouse, teclado, fone, controle ou outro.</param>
/// <param name="Level">Quanto do anel acende, de 0 a 1: a carga da bateria, ou a temperatura entre 20 e 100 °C.</param>
/// <param name="Old">O aparelho está dormindo: o número é de minutos atrás.</param>
public sealed record BarItem(string Kind, string Text, double Level, bool Charging = false, bool Old = false);

/// <summary>O que aparece na barra de tarefas, e onde cabe. Conta pura: o desenho e as janelas ficam no ícone da bandeja.</summary>
public static class TaskbarText
{
    /// <summary>Peça que o PC não mede não aparece. Peça medida sem leitura agora aparece com um traço.</summary>
    public static BarItem[] Items(UserPrefs p, LiveReply? live, ThermalLive? heat, IEnumerable<WirelessBattery> batteries)
    {
        var l = new List<BarItem>();
        if (p.BarCpu && OverlayText.HasCpu(heat)) l.Add(Heat("cpu", OverlayText.CpuC(heat), p.Fahrenheit));
        if (p.BarGpu && live is { GpuC: not null } or { GpuAsleep: true }) l.Add(Heat("gpu", live!.GpuAsleep ? null : live.GpuC, p.Fahrenheit));
        if (p.BarBatteries) foreach (var b in batteries.Take(4)) l.Add(new(b.Kind, b.Text.Replace(" %", "%"), b.Percent is { } pct ? pct / 100.0 : b.Word switch { "vazia" => .05, "baixa" => .2, "média" => .6, "cheia" => 1, _ => 0 }, b.Charging, b.AgeMin >= 5));
        return [.. l];
    }
    private static BarItem Heat(string kind, double? c, bool f) =>
        new(kind, c is { } v ? $"{Math.Round(TemperatureDisplay.ToDisplay(v, f)):0}°" : "–", c is { } t ? Math.Clamp((t - 20) / 80, 0, 1) : 0);

    /// <summary>O vão livre mais perto do relógio onde a largura cabe.</summary>
    /// <param name="taken">Pedaços ocupados da barra, da esquerda para a direita ou não.</param>
    /// <returns>A borda esquerda, ou nulo quando não cabe em lugar nenhum.</returns>
    public static int? Spot(IEnumerable<(int L, int R)> taken, int left, int right, int width, int air)
    {
        var end = right;
        foreach (var (l, r) in taken.Where(t => t.L < right && t.R > left && t.R > t.L).OrderByDescending(t => t.R).ThenByDescending(t => t.L))
        {
            if (end - r >= width + 2 * air) return end - air - width;
            end = Math.Min(end, l);
        }
        return end - left >= width + 2 * air ? end - air - width : null;
    }
}
