using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>A bateria do notebook em palavras. Quem lê é o gravador, e nada disto fica guardado.</summary>
internal static class BatteryText
{
    public static string Pct(BatteryState b) => b.Pct is { } p ? $"{p:0} %" : "–";
    /// <summary>O que está acontecendo com ela agora.</summary>
    public static string Now(BatteryState b) =>
        b.Charging ? "Na tomada, carregando" : b.Plugged ? b.Pct is > 97 ? "Na tomada, carregada" : "Na tomada, sem carregar agora" : b.MinutesLeft is { } m ? $"Dura cerca de {Time.Ms(m * 60_000L)}" : "Usando a bateria";
    public static string Ink(BatteryState b) => !b.Plugged && b.Pct is < 10 ? "Crit" : !b.Plugged && b.Pct is < 20 ? "Warn" : "Ink2";
    public static (string, string?)[] Facts(BatteryState b) =>
    [
        ("Carga", $"{Pct(b)}. {Now(b)}{(!b.Plugged && b.MinutesLeft is not null ? ", segundo o Windows" : "")}"),
        (b.Charging ? "Recebendo" : "Gastando", b.RateW is { } w && Math.Abs(w) >= .1 ? $"{Time.N(Math.Abs(w), 1)} W" : null),
        ("Saúde", b.HealthPct is { } h ? $"Guarda {h:0} % do que guardava nova" : "O notebook não informa"),
        ("Capacidade", b.FullWh is { } f ? $"{Time.N(f, 1)} Wh hoje{(b.DesignWh is { } d ? $", {Time.N(d, 1)} Wh de fábrica" : "")}" : null),
        ("Cargas completas", b.Cycles is { } c ? Time.N(c) : null),
    ];
}
