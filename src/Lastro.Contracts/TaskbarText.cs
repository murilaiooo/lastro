using Lastro.Core.Thermal;

namespace Lastro.Contracts;

/// <param name="Kind">cpu, gpu, baixa, envia, mouse, teclado, fone, controle ou outro.</param>
/// <param name="Level">Quanto do anel acende, de 0 a 1: a carga da bateria, a temperatura entre 20 e 100 °C, ou a velocidade da internet.</param>
/// <param name="Unit">Escrita menor, embaixo do número: a unidade da velocidade, ou de quem é o número.</param>
/// <param name="Old">O aparelho está dormindo: o número é de minutos atrás.</param>
public sealed record BarItem(string Kind, string Text, double Level, bool Charging = false, bool Old = false, string Unit = "");

/// <summary>O que aparece na barra de tarefas, e onde cabe. Conta pura: o desenho e as janelas ficam no ícone da bandeja.</summary>
public static class TaskbarText
{
    /// <summary>Peça que o PC não mede não aparece. Peça medida sem leitura agora aparece com um traço.</summary>
    public static BarItem[] Items(UserPrefs p, LiveReply? live, ThermalLive? heat, IEnumerable<WirelessBattery> batteries)
    {
        var l = new List<BarItem>();
        // A internet vem primeiro. Todos têm o mesmo formato: o número em cima e a palavra embaixo
        if (p.BarNet && live is not null) { l.Add(Net("baixa", live.RxMbit)); l.Add(Net("envia", live.TxMbit)); }
        if (p.BarCpu && OverlayText.HasCpu(heat)) l.Add(Heat("cpu", OverlayText.CpuC(heat), p.Fahrenheit));
        if (p.BarGpu && live is { GpuC: not null } or { GpuAsleep: true }) l.Add(Heat("gpu", live!.GpuAsleep ? null : live.GpuC, p.Fahrenheit));
        if (p.BarBatteries) foreach (var b in batteries.Take(4)) l.Add(new(b.Kind, b.Percent is null && b.Word is null ? "–" : b.Text.Replace(" %", "%"), b.Percent is { } pct ? pct / 100.0 : b.Word switch { "vazia" => .05, "baixa" => .2, "média" => .6, "cheia" => 1, _ => 0 }, b.Charging, b.AgeMin >= 5, Word(b.Kind)));
        return [.. l];
    }
    /// <summary>A palavra embaixo do número.</summary>
    public static string Word(string kind) => Lang.Show(kind switch { "baixa" or "envia" => "Mbps", "cpu" => "CPU", "gpu" => "GPU", "mouse" => "Mouse", "teclado" => "Teclado", "fone" => "Fone", "controle" => "Controle", _ => "Aparelho" });
    private static BarItem Heat(string kind, double? c, bool f) =>
        new(kind, c is { } v ? $"{Math.Round(TemperatureDisplay.ToDisplay(v, f)):0}°" : "–", c is { } t ? Math.Clamp((t - 20) / 80, 0, 1) : 0, Unit: Word(kind));

    private static BarItem Net(string kind, double? mbps) => new(kind, mbps is { } v ? Speed(v) : "–", mbps is { } m ? Fill(m) : 0, Unit: "Mbps");
    /// <summary>Uma casa até 100, nenhuma depois: o número nunca passa de quatro sinais, e a barra não muda de largura.</summary>
    public static string Speed(double mbps) => Math.Round(mbps, 1) < 100 ? Math.Max(0, mbps).ToString("0.0", Lang.Culture) : Math.Min(9999, mbps).ToString("0", Lang.Culture);
    /// <summary>Quanto do anel acende. Cada vez que a velocidade dobra ele anda quase o mesmo tanto, para dar para ver tanto uma página quanto um jogo baixando. Cheio em 1000 Mbps.</summary>
    public static double Fill(double mbps) => Math.Clamp(Math.Log10(1 + Math.Max(0, mbps)) / 3, 0, 1);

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
