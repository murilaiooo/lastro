using System.Diagnostics;
using System.IO;

namespace Lastro.App;

internal sealed record PowerState(int Index, string Name, double NowW, double FactoryW, int LeastW, int MostW, int MostMhz = 0);

/// <summary>
/// Limite de potência da placa GeForce. Quem muda é a ferramenta da NVIDIA que vem com o driver, em System32, com o Sim de administrador a cada vez.
/// A própria placa recusa valor fora da faixa dela, e o ajuste some ao reiniciar: nada é aplicado de novo sozinho.
/// </summary>
internal static class GpuPower
{
    private static readonly string Tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
    private static readonly string[] Others = ["MSIAfterburner", "EVGA Precision X1", "PrecisionX_x64", "GPUTweakIII", "FireStorm", "Thunder Master"];
    public static string? Rival() => Others.Any(n => { var l = Process.GetProcessesByName(n); foreach (var p in l) p.Dispose(); return l.Length > 0; }) ? "outro programa de ajuste da placa de vídeo" : null;
    public static PowerState? Read() => Machine.Sample ? new(0, "Placa de Vídeo Exemplo", _sample, 200, 100, 220, 2600) : File.Exists(Tool) ? Machine.GpuLimit() : null;
    private static double _sample = 200;

    /// <summary>Teto de velocidade do processador da placa. Nulo devolve à placa. Ela não informa o teto de volta, então a prova é a resposta da ferramenta.</summary>
    public static async Task<string?> Cap(PowerState s, int? mhz)
    {
        if (mhz is { } m && (m < Least(s) || m > s.MostMhz)) return "Fora da faixa que a placa aceita";
        if (Rival() is { } r) return $"O {r} está aberto e também manda na velocidade. Feche-o antes";
        if (Machine.Sample) { await Task.Delay(300); return null; }
        var (code, bad) = await Run(mhz is { } x ? $"-i {s.Index} -lgc 210,{x}" : $"-i {s.Index} -rgc");
        return bad ?? (code == 0 ? null : $"A placa não aceitou. Código {code}");
    }
    /// <summary>Abaixo da metade a placa fica lenta demais até para a área de trabalho.</summary>
    public static int Least(PowerState s) => (int)Math.Ceiling(s.MostMhz * .5 / 15) * 15;
    private static async Task<(int Code, string? Bad)> Run(string arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Tool, arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory });
            await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2)); return (p.ExitCode, null);
        }
        catch (System.ComponentModel.Win32Exception) { return (-1, "Cancelado. Nada mudou"); }
        catch (TimeoutException) { return (-1, "A ferramenta da NVIDIA não respondeu"); }
    }

    /// <returns>Nulo quando deu certo e a placa confirmou; senão, o motivo.</returns>
    public static async Task<string?> Set(PowerState s, int watts)
    {
        if (watts < s.LeastW || watts > s.MostW) return "Fora da faixa que a placa aceita";
        if (Rival() is { } r) return $"O {r} está aberto e também manda no limite. Feche-o antes";
        if (Machine.Sample) { await Task.Delay(300); _sample = watts; return null; }
        if ((await Run($"-i {s.Index} -pl {watts}")).Bad is { } bad) return bad;
        return await Task.Run(Read) is { } now && Math.Abs(now.NowW - watts) < 1 ? null : "A placa não aceitou o novo limite";
    }
}
