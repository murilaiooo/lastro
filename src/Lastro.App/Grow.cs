using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Quanto a tela cresce. No automático segue o tamanho da janela; a pessoa pode fixar outro valor.</summary>
internal static class Grow
{
    private static readonly int[] Fixed = [100, 125, 150, 175];
    public static double Now { get; private set; } = 1;

    /// <summary>A folha de referência tem 1700 por 930. Nunca encolhe, e para em 1,6 para a letra não ficar exagerada.</summary>
    public static double For(double width, double height, int chosen)
    {
        var most = Math.Max(1, Math.Min(width / 750, height / 500)); // a tela nunca fica menor que o mínimo dela
        var z = chosen > 0 ? chosen / 100.0 : Math.Clamp(Math.Min(width / 1700, height / 930), 1, 1.6);
        return Math.Floor(Math.Min(z, most) * 20 + 1e-9) / 20;
    }
    /// <summary>Devolve se mudou.</summary>
    public static bool Fit(double width, double height)
    {
        var z = For(width, height, UserPrefs.Now.Zoom);
        if (z == Now) return false;
        Now = z;
        var t = new ScaleTransform(z, z); t.Freeze();
        Application.Current.Resources["Zoom"] = t;
        return true;
    }
    public static Button Picker() => Ui.Picker("Tamanho da tela", ["Automático", .. Fixed.Select(f => $"{f} %")],
        () => UserPrefs.Now.Zoom is > 0 and var z ? $"{z} %" : "Automático",
        x => { UserPrefs.Save(UserPrefs.Now with { Zoom = x == "Automático" ? 0 : int.Parse(x[..^2]) }); (Application.Current.MainWindow as MainWindow)?.Size(); });
}
