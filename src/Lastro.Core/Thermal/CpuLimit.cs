using System.Text.RegularExpressions;

namespace Lastro.Core.Thermal;

/// <summary>
/// Até que temperatura o fabricante deixa o processador trabalhar. O Intel diz o próprio número pelo chip. O AMD não diz: vale a página de especificações
/// da AMD (amd.com/en/products/specifications/processors.html, conferida em 28/12/2026). É o ponto em que ele começa a se segurar, não o ideal do dia a dia.
/// </summary>
public static partial class CpuLimit
{
    /// <summary>Modelo que não está na página: um valor que serve a todos os da lista.</summary>
    public const double Unknown = 90;
    private static readonly string[] Ninety = ["5950X", "5900XT", "5900X", "5800X3D", "5800XT", "5800X", "5700X3D", "5700X", "5600X3D", "5600", "5500X3D", "5500", "3995WX", "3975WX", "3955WX", "3945WX"];

    /// <summary>Na escala do sensor que o Lastro lê. Em Ryzen e Threadripper antigos essa escala soma de 10 a 27 °C ao valor da página, e os dois caem em 95.</summary>
    public static double Amd(string? name)
    {
        if (name is null || !name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) || Model().Match(name) is not { Success: true } m) return Unknown;
        var model = m.Value.ToUpperInvariant();
        if (Ninety.Contains(model)) return 90;
        return model[0] == '7' && model.EndsWith("X3D", StringComparison.Ordinal) ? 89 : 95;
    }
    [GeneratedRegex(@"\b[1-9]\d{3}(X3D|XT|WX|HX3D|HX|HS|GE|GT|X|G|F|H|U|E)?\b", RegexOptions.IgnoreCase)] private static partial Regex Model();
}
