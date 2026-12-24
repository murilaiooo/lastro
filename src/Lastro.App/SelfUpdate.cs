using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Versão nova do Lastro: a faixa no topo, a parte de Sobre e a troca. Quem confere a assinatura é <see cref="AppUpdate"/>.</summary>
internal static class SelfUpdate
{
    private static AppRelease? _new; private static bool _later, _looking, _working; private static string? _text;
    private static event Action? Changed;
    public static string Installed { get; } = AppUpdate.Installed.ToString(3);

    private static async Task Look()
    {
        if (_looking) return;
        (_looking, _text) = (true, null); Changed?.Invoke();
        var ok = Machine.Sample || await AppUpdate.Look();
        _new = Machine.Sample ? Example : AppUpdate.Pending();
        (_looking, _text) = (false, ok ? _new is null ? "Você já tem a versão mais nova." : null : "Não deu para perguntar agora. Confira a internet e tente de novo."); Changed?.Invoke();
    }
    private static AppRelease? Example => Environment.GetEnvironmentVariable("LASTRO_VERSAO_NOVA") is { } v ? new(Version.Parse(v), "", 1, "", ["Exemplo do que mudou nesta versão"]) : null;

    /// <summary>Procura ao abrir e de hora em hora. O ícone faz o mesmo com a janela fechada.</summary>
    public static void Watch(Window w)
    {
        void Check(bool opening)
        {
            if (_working || _looking) return;
            var found = Machine.Sample ? Example : AppUpdate.Pending();
            if (found?.Version != _new?.Version) { (_new, _later) = (found, false); Changed?.Invoke(); }
            if (!Machine.Sample && AppUpdate.Due(UserPrefs.Now.LookForUpdate, AppUpdate.LookedUtc, DateTime.UtcNow, opening)) _ = Quiet();
        }
        async Task Quiet() { await AppUpdate.Look(); if (!_working && AppUpdate.Pending() is { } r && r.Version != _new?.Version) { (_new, _later) = (r, false); Changed?.Invoke(); } }
        var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) }; t.Tick += (_, _) => Check(false); t.Start();
        w.Closed += (_, _) => t.Stop();
        w.Dispatcher.BeginInvoke(() => Check(true), DispatcherPriority.ApplicationIdle);
    }

    public static async Task Install()
    {
        if (_working || _new is not { } r || Machine.Sample) return;
        void Tell(string? s) { _text = s; Changed?.Invoke(); }
        _working = true; Tell("Baixando");
        var ui = Dispatcher.CurrentDispatcher;
        try
        {
            using var held = await Task.Run(() => AppUpdate.Download(r, p => ui.BeginInvoke(() => { if (_working) Tell(p < 100 ? $"Baixando, {p} %" : "Conferindo a assinatura"); })));
            Tell("Abrindo a instalação");
            // O instalador prende o próprio arquivo assim que abre. Até lá, quem prende é esta janela
            using var p = Open(held);
            if (!await Opened(p)) { Tell("A instalação não abriu. Nada mudou."); return; }
            Application.Current.Shutdown();
        }
        catch (InvalidDataException e) { Tell(e.Message + " Nada mudou."); }
        catch (System.ComponentModel.Win32Exception) { Tell("O Windows não deixou abrir a instalação. Nada mudou."); }
        catch (IOException e) when (e.Message.StartsWith("Falta espaço", StringComparison.Ordinal)) { Tell(e.Message); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { Tell("O download não terminou. Nada mudou."); }
        finally { _working = false; Changed?.Invoke(); }
    }
    /// <summary>Sem elevação: é o instalador que mostra o pedido do Windows, uma vez.</summary>
    public static Process Open(FileStream held) =>
        Process.Start(new ProcessStartInfo(held.Name, "--atualizar") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(held.Name)! })!;

    /// <summary>A janela da instalação está de pé, e ela mesma já prende o arquivo.</summary>
    public static async Task<bool> Opened(Process p)
    {
        await Task.Run(() => { try { p.WaitForInputIdle(15_000); } catch (InvalidOperationException) { } });
        await Task.Delay(500);
        return !p.HasExited;
    }

    /// <summary>Na barra de cima, em todas as telas: a versão e a procura no mesmo botão. Com versão nova, ele acende e atualiza.</summary>
    /// <returns>O botão e o ajuste à largura da janela: 0 aperta até o número da versão, 1 deixa uma palavra, 2 mostra a frase.</returns>
    public static (Button Chip, Action<int> Fit) Chip(Action resized)
    {
        var turn = new RotateTransform(); var icon = Ui.Icon("\uE72C", 13); (icon.RenderTransform, icon.RenderTransformOrigin) = (turn, new(.5, .5));
        TextBlock number = Ui.Text(Installed, margin: new(8, 0, 0, 0)), word = Ui.Text("", ink: "Ink2", margin: new(8, 0, 0, 0)); var room = 2;
        var said = Ui.Text("", 13); said.Margin = new(14, 10, 14, 10); AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        var card = new Border { BorderThickness = new(1), CornerRadius = new(8), Child = said }; card.SetResourceReference(Border.BackgroundProperty, "Plot"); card.SetResourceReference(Border.BorderBrushProperty, "Edge");
        Button b = null!; var pop = new Popup { Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true, Child = card };
        var hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; hide.Tick += (_, _) => { hide.Stop(); pop.IsOpen = false; };
        async void Press()
        {
            if (_working || _looking) return;
            if (_new is not null) { _later = false; await Install(); return; }
            pop.IsOpen = false; await Look();
            // A resposta aparece embaixo do botão, sem empurrar o resto da barra
            if (_new is null && _text is { } t && b.IsVisible) { said.Text = t; pop.IsOpen = true; hide.Stop(); hide.Start(); }
        }
        b = Ui.Button(Ui.Across(icon, number, word), Press, "Procurar atualização", "Bare"); pop.PlacementTarget = b;
        var spinning = false;
        void Show()
        {
            var fresh = _new is not null; b.SetResourceReference(FrameworkElement.StyleProperty, fresh ? "Main" : "Bare");
            foreach (var t in new[] { icon, number, word }) if (fresh) t.SetResourceReference(TextBlock.ForegroundProperty, "OnPri"); else t.SetResourceReference(TextBlock.ForegroundProperty, t == number ? "Ink" : "Ink2");
            icon.Text = fresh ? "\uE896" : "\uE72C"; number.Text = !fresh ? Installed : room == 0 ? _new!.Version.ToString() : "Atualizar";
            word.Text = fresh ? "para " + _new!.Version : _looking ? "Procurando" : room == 2 ? "Procurar atualização" : "Procurar";
            word.MinWidth = fresh ? 0 : room == 2 ? 122 : 70; // "Procurando" ocupa o mesmo lugar, e a barra não se mexe
            word.Visibility = room == 0 ? Visibility.Collapsed : Visibility.Visible;
            var tip = fresh ? $"Atualizar o Lastro para {_new!.Version}. A sua versão é a {Installed}" : $"Versão {Installed}. Procurar atualização"; b.ToolTip = tip; AutomationProperties.SetName(b, tip);
            b.IsEnabled = !_working; resized();
            if (_looking == spinning) return;
            spinning = _looking;
            turn.BeginAnimation(RotateTransform.AngleProperty, spinning && SystemParameters.ClientAreaAnimation ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }
        Follow(b, Show);
        return (b, r => { if (r != room) { room = r; Show(); } });
    }

    /// <summary>Faixa no topo, em todas as telas, só quando há versão nova.</summary>
    public static FrameworkElement Strip()
    {
        var icon = Ui.Icon("\uE896", 18, "Acc"); (icon.VerticalAlignment, icon.Margin) = (VerticalAlignment.Center, new(2, 0, 14, 0));
        TextBlock head = Ui.Text("", 14, true), note = Ui.Text("", 12.5, ink: "Ink2", margin: new(0, 1, 0, 0), wrap: true);
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        Button go = Ui.Button("Atualizar", () => _ = Install(), style: "Main"), later = Ui.Button("Depois", () => { _later = true; Changed?.Invoke(); }, "Esconder até o Lastro abrir de novo");
        go.VerticalAlignment = later.VerticalAlignment = VerticalAlignment.Center; later.Margin = new(8, 0, 0, 0);
        var right = Ui.Across(go, later); right.Margin = new(16, 0, 0, 0);
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(right, Dock.Right);
        var box = new Border { Padding = new(12, 9, 10, 9), CornerRadius = new(8), Margin = new(0, 8, 0, 0), BorderThickness = new(1), Child = new DockPanel { Children = { icon, right, Ui.Stack(head, note) } } };
        box.SetResourceReference(Border.BorderBrushProperty, "Acc"); box.SetResourceReference(Border.BackgroundProperty, "Hover");
        Follow(box, () =>
        {
            box.Visibility = _new is null || _later && !_working ? Visibility.Collapsed : Visibility.Visible;
            if (_new is not { } r) return;
            head.Text = $"Lastro {r.Version} disponível";
            note.Text = _text ?? (r.News.Length > 0 ? string.Join(". ", r.News.Take(2)) + "." : "Leva cerca de um minuto, e seu histórico continua.");
            go.IsEnabled = later.IsEnabled = !_working;
        });
        return box;
    }

    /// <summary>Em Configurações, Sobre.</summary>
    public static FrameworkElement Part(Action<UserPrefs> save)
    {
        var state = SettingsPage.Note(" "); AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        var act = Ui.Button("Procurar agora", () => _ = _new is null ? Look() : Install());
        var box = SettingsPage.Group("Versão do Lastro", SettingsPage.Line($"Versão {Installed}", state, act),
            SettingsPage.Line("Procurar versão nova sozinho", "Ao abrir e de hora em hora. Pergunta à página do Lastro no GitHub e não envia nada do PC. Instalar é sempre você quem decide",
                Ui.Switch("Procurar versão nova sozinho", UserPrefs.Now.LookForUpdate, x => save(UserPrefs.Now with { LookForUpdate = x }))));
        Follow(box, () =>
        {
            act.Content = _new is null ? "Procurar agora" : "Atualizar"; act.IsEnabled = !_working && !_looking;
            state.Text = _looking ? "Procurando" : _text ?? (_new is { } r ? $"A versão {r.Version} está disponível. Se algo der errado, a de agora volta sozinha."
                : AppUpdate.LookedUtc is { } at && !Machine.Sample ? $"Procurou em {at.ToLocalTime():dd/MM 'às' HH:mm}" : "Ainda não procurou");
        });
        return box;
    }
    private static void Follow(FrameworkElement e, Action show)
    {
        void Now() => show();
        e.Loaded += (_, _) => { Changed -= Now; Changed += Now; show(); }; e.Unloaded += (_, _) => Changed -= Now; show();
    }
}
