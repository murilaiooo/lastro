using System.Globalization;

namespace Lastro.Contracts;

/// <summary>Conversões de apresentação. A coleta, o histórico e o controle usam Celsius.</summary>
public static class TemperatureDisplay
{
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    public static string Unit(bool fahrenheit) => fahrenheit ? "°F" : "°C";
    public static string Name(bool fahrenheit) => fahrenheit ? "Graus Fahrenheit" : "Graus Celsius";
    public static double ToDisplay(double celsius, bool fahrenheit, bool difference = false) =>
        fahrenheit ? celsius * 9 / 5 + (difference ? 0 : 32) : celsius;
    public static double ToCelsius(double display, bool fahrenheit, bool difference = false) =>
        fahrenheit ? (display - (difference ? 0 : 32)) * 5 / 9 : display;

    public static string Format(double? celsius, bool fahrenheit, int digits = 0) =>
        celsius is { } c && double.IsFinite(c)
            ? ToDisplay(c, fahrenheit).ToString("N" + digits, Pt) + " " + Unit(fahrenheit)
            : "–";
}
