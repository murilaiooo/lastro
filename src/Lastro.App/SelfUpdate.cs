using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
