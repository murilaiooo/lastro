using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Régua de agora, igual em todas as telas. Cada medidor leva à tela que o explica.</summary>
internal sealed class Gauges : Grid
{
    private sealed record Gauge(Button Box, TextBlock Main, TextBlock Rest, double Star, double From);
    private readonly List<Gauge> _all = [];
    private readonly Gauge _cpu, _gpu, _ram, _fan, _net, _app;

    public Gauges(MainWindow w)
    {
        Height = 50;
        // O último número é a largura de conteúdo a partir da qual o medidor cabe
        _cpu = Add("Processador", () => w.Go("Hardware", "Processador"), 1.15, 0);
        _gpu = Add("Placa de vídeo", () => w.Go("Hardware", "Placa de vídeo"), 1.15, 0);
        _fan = Add("Ventoinhas", () => w.Go("Ventoinhas"), 1.25, 0);
        _ram = Add("Memória", () => w.Go("Hardware", "Memória"), .8, 860);
        _net = Add("Rede", () => w.Go("Rede"), 1.05, 700);
        _app = Add("Na frente", () => w.Go("Aplicativos"), 1.1, 1180);
        SizeChanged += (_, e) =>
        {
            foreach (var (g, i) in _all.Select((g, i) => (g, i)))
            {
                var on = e.NewSize.Width >= g.From;
                g.Box.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                ColumnDefinitions[i].Width = on ? new(g.Star, GridUnitType.Star) : new(0);
            }
        };
    }

    private Gauge Add(string name, Action go, double star, double from)
    {
        TextBlock main = Ui.Text("–", 18), rest = Ui.Text("", 12.5, ink: "Ink2", margin: new(8, 0, 0, 2));
        var line = new Trio(main, rest) { ClipToBounds = true };
        var b = Ui.Button(Ui.Stack(Ui.Text(name, 12, ink: "Ink2"), line), go, style: "Bare");
        (b.Height, b.Padding, b.HorizontalContentAlignment, b.Margin) = (46, new(8, 0, 8, 0), HorizontalAlignment.Stretch, new(_all.Count == 0 ? -9 : 0, 2, 0, 2));
        AutomationProperties.SetName(b, name);
        ColumnDefinitions.Add(new() { Width = new(star, GridUnitType.Star) });
        SetColumn(b, _all.Count); Children.Add(b);
        var g = new Gauge(b, main, rest, star, from);
        _all.Add(g);
        return g;
    }

    private static void Put(Gauge g, string main, string rest, string ink = "Ink2")
    {
        (g.Main.Text, g.Rest.Text) = (main, rest);
        g.Rest.SetResourceReference(TextBlock.ForegroundProperty, ink);
        AutomationProperties.SetHelpText(g.Box, $"{main} {rest}");
    }

    public void Show(LiveReply? l, ThermalLive? h)
    {
        static string W(double? v) => v is { } x ? $"{x:0} W" : "– W";
        static string P(double? v) => v is { } x ? $"{x:0} %" : "– %";
        var cpu = h?.Sensors.Where(s => s is { Kind: SensorKind.Temperature, Present: true, Value: not null } && SensorGroup.Of(s.Key) == "cpu").MaxBy(s => s.Value)?.Value;
        Put(_cpu, cpu is null ? P(l?.CpuPct) : Say.C(cpu), cpu is null ? W(l?.CpuW) : $"{W(l?.CpuW)}  ·  {P(l?.CpuPct)}");
        Put(_gpu, Say.C(l?.GpuC), $"{W(l?.GpuW)}  ·  {P(l?.GpuPct)}");
        Put(_ram, l?.RamMib is { } r ? Time.N(r / 1024.0, 1) + " GB" : "–", l?.VramMib is { } v ? $"vídeo {Time.N(v / 1024.0, 1)}" : "");
        Put(_net, l is null ? "–" : $"↓ {View.Speed(l.RxMbit)}  ↑ {View.Speed(l.TxMbit)}", l is null ? "" : "Mbps");
        Put(_app, l?.App is { Length: > 0 } a ? a : "–", "");
        _app.Main.FontSize = 14;
        if (h is null) { Put(_fan, "–", "sem leitura"); return; }
        var fastest = h.Sensors.Where(s => s is { Kind: SensorKind.Rpm, Present: true, Hidden: false, Value: not null }).MaxBy(s => s.Value);
        var fault = h.Controls.FirstOrDefault(c => c.Mode == ChannelState.Fault);
        var ours = h.Controls.Count(c => c.Mode is ChannelState.Curve or ChannelState.Manual);
        var (who, ink) = fault is not null ? ("atenção", "Crit") : ours > 0 ? ("pelo Lastro", "Acc") : h.Controls.Any(c => c.Owner == ControlOwner.Other) ? ("outro programa", "Ink2") : ("pelo firmware", "Ink2");
        Put(_fan, fastest?.Value is { } rpm ? rpm == 0 ? "Paradas" : Time.N(rpm) + " RPM" : "–", who, ink);
    }
}
