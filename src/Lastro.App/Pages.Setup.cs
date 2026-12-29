using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Configuração inicial: poucos passos, tudo com uma escolha pronta. Cada mudança vale na hora, e dá para sair em qualquer passo.</summary>
internal sealed class SetupHome : SimplePage
{
    public const string Name_ = "Configuração inicial";
    private static int _step; // trocar o tema ou o idioma monta a tela de novo, no mesmo passo
    private readonly bool _fans;
    public SetupHome(MainWindow w) : base(w, false) { _fans = w.Cool?.Controls.Any(c => c.Rpm is not null) == true; Build(); }
    public static void Again(MainWindow w) { _step = 0; w.Go(Name_); }

    private void Build()
    {
        Body.Children.Clear(); var steps = new List<Func<(string Title, string Sub, UIElement What)>> { Look, Money, Show }; if (_fans) steps.Add(Fans); steps.Add(Tune); _step = Math.Clamp(_step, 0, steps.Count - 1); var last = _step == steps.Count - 1;
        var (title, sub, what) = steps[_step]();
        var at = Ui.Text($"Passo {_step + 1} de {steps.Count}", 13, ink: "Ink2"); AutomationProperties.SetLiveSetting(at, AutomationLiveSetting.Polite);
        var bar = new Flow { Margin = new(0, 14, 0, 0), Value = (_step + 1) * 100 / steps.Count }; AutomationProperties.SetName(bar, "Andamento da configuração inicial");
        var band = Band(101, ["Acc", "ACpu", "ANet"], at, Ui.Text(title, 26, margin: new(0, 4, 0, 0)), Soft(sub, 3), bar); band.Margin = new(0, 0, 0, 20); Body.Children.Add(band); Body.Children.Add(what); Wide(what);
        var next = Ui.Button(last ? "Concluir" : "Continuar", () => { if (last) End(); else { _step++; Build(); } }, style: "Main"); (next.Height, next.Padding) = (38, new(22, 0, 22, 0));
        var line = new DockPanel { Margin = new(0, 26, 0, 0), LastChildFill = false }; DockPanel.SetDock(next, Dock.Right); line.Children.Add(next);
        if (_step > 0) { var back = Ui.Button("Voltar", () => { _step--; Build(); }, "Voltar ao passo anterior"); (back.Height, back.Padding, back.Margin) = (38, new(18, 0, 18, 0), new(0, 0, 10, 0)); DockPanel.SetDock(back, Dock.Right); line.Children.Add(back); }
        if (!last) { var skip = Ui.Button("Pular a configuração", End, "Pular. Tudo pode ser mudado depois em Configurações", "Link"); skip.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(skip); }
        Body.Children.Add(line); if (IsLoaded) { next.Focus(); Dispatcher.BeginInvoke(_view.ScrollToTop, System.Windows.Threading.DispatcherPriority.Loaded); }
    }
    /// <summary>As linhas vão até o fim da faixa: são poucas, e o botão fica alinhado com elas.</summary>
    private static void Wide(DependencyObject o) { if (o is FrameworkElement { MaxWidth: > 500 and < 2000 } f) f.MaxWidth = double.PositiveInfinity; if (o is Panel p) { if (p is Grid g) foreach (var c in g.ColumnDefinitions) if (c.MaxWidth is > 500 and < 2000) c.MaxWidth = double.PositiveInfinity; foreach (UIElement c in p.Children) Wide(c); } }
    private void End() { UserPrefs.Save(UserPrefs.Now with { Setup = true }); _step = 0; W.Go("Visão geral"); }
    private static void Save(UserPrefs p) => UserPrefs.Save(p);

    private (string, string, UIElement) Look() => ("Boas-vindas ao Lastro", "Escolhas rápidas para começar. Tudo pode ser mudado depois em Configurações.", SettingsPage.Group("Aparência",
        Speech.Line(W),
        SettingsPage.Line("Tema", "Sistema acompanha o Windows", Ui.Picker("Tema", ["Sistema", "Claro", "Escuro"], () => char.ToUpper(UserPrefs.Now.Theme[0]) + UserPrefs.Now.Theme[1..], t => { Save(UserPrefs.Now with { Theme = t.ToLowerInvariant() }); W.Dispatcher.BeginInvoke(W.Retheme); })),
        SettingsPage.Line("Temperatura em", "", Ui.Picker("Unidade de temperatura", ["Celsius (°C)", "Fahrenheit (°F)"], () => UserPrefs.Now.Fahrenheit ? "Fahrenheit (°F)" : "Celsius (°C)", x => { Save(UserPrefs.Now with { Fahrenheit = x == "Fahrenheit (°F)" }); W.RefreshTemperatures(); }))));

    private (string, string, UIElement) Money() => ("Quanto custa a sua energia", "Serve para mostrar quanto o PC gasta. O preço está na conta de luz.", SettingsPage.Group("Conta de luz",
        SettingsPage.Line("Moeda", "", Ui.Picker("Moeda", ["US$", "R$", "€", "£"], () => UserPrefs.Now.Currency, c => { Save(UserPrefs.Now with { Currency = c }); Build(); })),
        SettingsPage.Line("Preço do kWh", $"Em {UserPrefs.Now.Currency}. Se não souber, deixe como está", Parts.Number("Preço do kWh", UserPrefs.Now.Tariff, 0, 99, "", v => Save(UserPrefs.Now with { Tariff = v }), 4, 90))));

    private (string, string, UIElement) Show()
    {
        var p = UserPrefs.Now;
        return ("O que o Lastro mostra e avisa", "Os avisos aparecem como notificação do Windows.", Ui.Stack(SettingsPage.Group("Sempre à vista",
            SettingsPage.Line("Números na barra de tarefas", "Temperaturas, internet e bateria dos aparelhos sem fio, ao lado do relógio", Ui.Switch("Números na barra de tarefas", p.Bar, x => Save(UserPrefs.Now with { Bar = x }))),
            SettingsPage.Line("Números por cima do jogo", $"Mostra quadros por segundo e temperaturas. Liga e desliga com {OverlayPrefs.Hotkey}", Ui.Switch("Números por cima do jogo", p.OverlayNow.On, x => Save(UserPrefs.Now with { Overlay = UserPrefs.Now.OverlayNow with { On = x } })))),
            Pad(SettingsPage.Group("Avisar quando",
                SettingsPage.Line("Uma ventoinha ou temperatura sair do normal", "", Ui.Switch("Avisar de ventoinha e temperatura", p.HeatNotice, x => Save(UserPrefs.Now with { HeatNotice = x }))),
                SettingsPage.Line("Um disco piorar", "Quando a saúde dele passa a atenção ou ruim", Ui.Switch("Avisar quando um disco piorar", p.DiskHealthNotice, x => Save(UserPrefs.Now with { DiskHealthNotice = x }))),
                SettingsPage.Line("O PC desligar sem aviso", "Pergunta o que você viu quando ele volta", Ui.Switch("Avisar de desligamento inesperado", p.CrashNotice, x => Save(UserPrefs.Now with { CrashNotice = x })))), 0, 26, 0, 0),
            Pad(SettingsPage.Group("Procurar versões novas", SettingsPage.LookLine(Save)), 0, 26, 0, 0)));
    }

    private (string, string, UIElement) Fans()
    {
        var go = Ui.Button("Escolher um modo", () => { UserPrefs.Save(UserPrefs.Now with { Setup = true }); W.Go("Ventoinhas"); });
        return ("As ventoinhas do seu PC", W.Cool is { Control: null, Controls: var all } && all.Any(c => c.Rpm is not null && SensorGroup.Of(c.Key) != "gpu") ? "O Lastro cuida delas no modo Padrão, que acompanha o calor do processador e da placa de vídeo. Dá para trocar ou desligar com um clique." : "Aqui quem manda nelas é o próprio PC, e assim está seguro. O Lastro mostra os números que conseguir ler.", SettingsPage.Group("Ventoinhas",
            SettingsPage.Line("Quer outro jeito?", "Um clique escolhe entre menos barulho e mais frio, ou devolve tudo ao automático do PC. Isto encerra a configuração inicial e abre a tela das ventoinhas", go)));
    }

    private (string, string, UIElement) Tune()
    {
        var note = Soft("", 10); AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite); var left = Tweaker.Left(); Button go = null!;
        go = Ui.Button("Otimizar agora", async () =>
        {
            go.IsEnabled = false; note.Text = left.Any(t => t.Admin) ? "Ajustando. Se o Windows pedir, clique em Sim." : "Ajustando."; var r = await Tweaker.TurnOn(left);
            note.Text = r.Failed.Length == 0 ? "Pronto. Tudo pode ser desfeito na aba Otimizar." : $"{r.Done} de {left.Length} feitos. {r.Why ?? "O resto está na aba Otimizar"}."; go.Visibility = Visibility.Collapsed;
        }, style: "Main");
        var names = new StackPanel(); foreach (var g in left.GroupBy(t => t.Group)) { names.Children.Add(Ui.Text(g.Key, 13.5, true, margin: new(0, 12, 0, 2))); var wrap = new WrapPanel(); names.Children.Add(wrap); foreach (var t in g) { var one = Soft(t.Name, 3); one.Width = 330; wrap.Children.Add(one); } }
        return left.Length == 0 ? ("O Windows já está otimizado", "Os ajustes recomendados estão todos ligados. Pode concluir.", new StackPanel())
            : ("Deixar o Windows mais limpo", "Tira propaganda, coleta de dados e trabalho à toa. É opcional, e volta ao que era com um clique.", Ui.Stack(SettingsPage.Group(null, SettingsPage.Line(left.Length == 1 ? "1 ajuste recomendado" : $"{left.Length} ajustes recomendados", "Antivírus, firewall e atualizações ficam como estão", go)), note, names));
    }
}
