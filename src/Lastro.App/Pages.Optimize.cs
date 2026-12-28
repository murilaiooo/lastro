using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>Ajustes do Windows: um botão para os seguros e um interruptor para cada um. Tudo volta ao que era.</summary>
internal sealed class OptimizeHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3); private readonly Button _go, _back; private readonly StackPanel _ask = new(), _list = new(), _what = new();
    private readonly Flow _flow = new() { Margin = new(0, 12, 0, 0), Visibility = Visibility.Collapsed }; private static (string Title, string Sub)? _said;
    public OptimizeHome(MainWindow w) : base(w)
    {
        _go = Ui.Button("Otimizar o PC", Ask, "Liga de uma vez tudo o que está na lista abaixo", "Main"); (_go.Height, _go.Padding) = (38, new(18, 0, 18, 0));
        _back = Ui.Button("Desfazer tudo", Undo, "Volta o Windows ao que era antes de o Lastro mexer"); (_back.Height, _back.Padding, _back.Margin) = (38, new(18, 0, 18, 0), new(10, 0, 0, 0));
        var both = Ui.Across(_go, _back); (both.VerticalAlignment, both.Margin) = (VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(both, Dock.Right);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite); AutomationProperties.SetName(_flow, "Andamento dos ajustes");
        foreach (var x in new UIElement[] { Band(83, ["Acc", "ANet"], new DockPanel { Children = { both, Ui.Stack(_title, _sub, _flow) } }), _ask, _what, Ways(), Fold("Escolher um por um", "Uma chave para cada ajuste, com o que acontece ligado e desligado", _list) }) Body.Children.Add(x);
        Loaded += (_, _) => { Tweaker.Changed -= Changed; Tweaker.Changed += Changed; Draw(); }; Unloaded += (_, _) => { Tweaker.Changed -= Changed; _said = null; };
    }
    private void Changed() => Dispatcher.BeginInvoke(Draw);
    private FrameworkElement Ways()
    {
        var c = new Cards(330, true) { Margin = new(0, 0, -12, 0) };
        c.Children.Add(Way("\uE74D", "Remover aplicativos do Windows", "Você marca os que vieram com o PC e nunca usou, e o Lastro remove", () => W.Go("Aplicativos do Windows")));
        c.Children.Add(Way("\uE7E8", "O que abre com o Windows e limpeza", "Menos programas abrindo sozinhos, e espaço de volta no disco", () => W.Go("Abrir com o Windows")));
        return Ui.Stack(Title("Outras formas de melhorar o PC"), c);
    }

    private static (string Icon, string Name, string Text) About(string group) => group switch
    {
        Tweaks.Games => ("\uE7FC", "Jogos com mais força", "O PC se dedica ao jogo aberto"),
        Tweaks.Quiet => ("\uE74F", "Menos propaganda", "O Windows para de oferecer coisas e interromper você"),
        Tweaks.Private => ("\uE72E", "Mais privacidade", "Menos dados seus saem do PC"),
        _ => ("\uE70F", group, ""),
    };
    /// <summary>O que o botão faz, escrito antes do clique: cada ajuste pelo nome, e o que não é tocado.</summary>
    private void What()
    {
        _what.Children.Clear(); var c = new Cards(300, true) { Margin = new(0, 0, -28, 0) };
        foreach (var g in Tweaks.Groups)
        {
            var all = Tweaks.All.Where(t => t.Group == g && t.Easy).OrderBy(Tweaker.On).ToArray(); if (all.Length == 0) continue;
            var (icon, name, text) = About(g); var i = Ui.Icon(icon, 22, "Acc"); (i.Margin, i.VerticalAlignment) = (new(0, 3, 14, 0), VerticalAlignment.Top); DockPanel.SetDock(i, Dock.Left);
            var s = Ui.Stack(new DockPanel { Children = { i, Ui.Stack(Ui.Text(name, 16, wrap: true), Soft(text, 2)) } }); s.Margin = new(0, 0, 28, 10); ((FrameworkElement)s.Children[0]).Margin = new(0, 0, 0, 8);
            foreach (var t in all)
            {
                var on = Tweaker.On(t); var mark = Ui.Text(on ? "Ligado" : "Vai ligar", 12.5, ink: on ? "Acc" : "Ink2", margin: new(12, 1, 0, 0)); mark.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(mark, Dock.Right);
                var line = new DockPanel { Margin = new(0, 4, 0, 4), ToolTip = t.Text, Children = { mark, Ui.Text(t.Name, 13.5, wrap: true) } }; AutomationProperties.SetItemStatus(line, on ? "Ligado" : "Falta ligar"); s.Children.Add(line);
            }
            c.Children.Add(s);
        }
        var left = Tweaker.Left().Length; _what.Children.Add(Title(left == 0 ? "O que já está ligado" : "O que o botão Otimizar liga")); _what.Children.Add(c);
        var safe = Ui.Icon("\uEA18", 18, "Acc"); (safe.Margin, safe.VerticalAlignment) = (new(0, 0, 14, 0), VerticalAlignment.Center); DockPanel.SetDock(safe, Dock.Left);
        _what.Children.Add(new DockPanel { Margin = new(0, 8, 0, 0), Children = { safe, Soft("Seus arquivos, seus programas, o antivírus e as atualizações do Windows ficam como estão. Se não gostar, o botão Desfazer tudo volta ao que era.") } });
    }

    private void Ask()
    {
        var left = Tweaker.Left(); if (left.Length == 0) return;
        Question(left.Length == 1 ? "Fazer 1 ajuste?" : $"Fazer {left.Length} ajustes?",
            "Leva alguns segundos e não precisa reiniciar. O Lastro guarda como está agora, para poder voltar." + (left.Any(t => t.Admin) ? " O Windows vai pedir o seu Sim uma vez." : ""), left, "Otimizar agora", () => Run(left, true));
    }
    private void Undo()
    {
        var mine = Tweaker.Mine(); if (mine.Length == 0) return;
        Question(mine.Length == 1 ? "Desfazer 1 ajuste?" : $"Desfazer {mine.Length} ajustes?", "Cada um volta ao que era antes de o Lastro mudar." + (mine.Any(t => t.Admin) ? " O Windows vai pedir o seu Sim uma vez." : ""), mine, "Desfazer agora", () => Run(mine, false));
    }
    private void Question(string title, string text, Tweak[] which, string word, Action go)
    {
        _ask.Children.Clear(); var names = new WrapPanel { Margin = new(0, 10, 0, 0) };
        foreach (var t in which) { var one = Ui.Across(Ui.Icon("\uE73E", 11, "Acc"), Ui.Text(t.Name, 13.5, margin: new(8, 0, 0, 0), wrap: true)); (one.Width, one.Margin) = (340, new(0, 3, 12, 3)); names.Children.Add(one); }
        var yes = Ui.Button(word, () => { _ask.Children.Clear(); go(); }, style: "Main"); var no = Ui.Button("Cancelar", () => { _ask.Children.Clear(); _go.Focus(); }); no.Margin = new(10, 0, 0, 0); var line = Ui.Across(yes, no); line.Margin = new(0, 14, 0, 0);
        _ask.Children.Add(Box(Ui.Stack(Ui.Text(title, 14.5), Soft(text, 4), names, line), new(0, 14, 0, 0))); yes.Focus();
    }
    private async void Run(Tweak[] which, bool on)
    {
        _said = null; var r = on ? await Tweaker.TurnOn(which) : await Tweaker.Undo(); var n = r.Done;
        var title = r.Failed.Length == 0 ? on ? n == 1 ? "1 ajuste feito" : $"{n} ajustes feitos" : n == 1 ? "1 ajuste desfeito" : $"{n} ajustes desfeitos" : n == 0 ? "Nada mudou" : on ? $"{n} de {which.Length} ajustes feitos" : $"{n} de {which.Length} ajustes desfeitos";
        var sub = r.Failed.Length == 0 ? on ? "Pronto, conferi um por um. Alguns só aparecem quando você ligar o PC de novo." : "Pronto. O Windows voltou ao que era." : (r.Why is { } y ? y + ". " : "") + (r.Failed.Length == 1 ? "Não deu para mudar 1. Ele está na lista abaixo." : $"Não deu para mudar {r.Failed.Length}. Eles estão na lista abaixo.");
        _said = (title, sub); Draw();
    }
    private async void One(Tweak t, bool on)
    {
        _said = null; var r = on ? await Tweaker.TurnOn([t]) : await Tweaker.TurnOff([t]);
        if (r.Failed.Length == 0 && t.Later) _said = (on ? "Ajuste feito" : "Ajuste desfeito", "Vale quando você ligar o PC de novo."); Draw();
    }

    private void Draw()
    {
        var left = Tweaker.Left().Length; var mine = Tweaker.Mine().Length; var busy = Tweaker.Working;
        (_title.Text, _sub.Text) = busy ? ("Ajustando o Windows", "Leva alguns segundos. Se o Windows pedir, clique em Sim.") : _said ?? (left == 0 ? ("O PC já está otimizado", "Tudo o que o Lastro recomenda já está ligado.")
            : ("Deixe o Windows mais leve e sem propaganda", left == 1 ? "O botão liga 1 ajuste. A lista está logo abaixo." : $"O botão liga {left} ajustes de uma vez. A lista está logo abaixo."));
        _flow.Visibility = busy ? Visibility.Visible : Visibility.Collapsed; _flow.Value = null; if (busy) _ask.Children.Clear();
        (_go.Visibility, _go.IsEnabled) = (left > 0 ? Visibility.Visible : Visibility.Collapsed, !busy); (_back.Visibility, _back.IsEnabled) = (mine > 0 ? Visibility.Visible : Visibility.Collapsed, !busy);
        What(); _list.Children.Clear();
        foreach (var g in Tweaks.Groups)
        {
            _list.Children.Add(Title(g)); _list.Children.Add(Ui.Rule());
            foreach (var t in Tweaks.All.Where(t => t.Group == g))
            {
                _list.Children.Add(Row(t, busy, One));
            }
        }
        _list.Children.Add(Soft("Em alguns, o Windows pode escrever que a opção é gerenciada pela organização. É só o Lastro, e desligar a chave aqui tira o aviso.", 16));
    }
    /// <summary>Todo ajuste no mesmo formato: o nome, o que acontece ligado, o que acontece desligado, e a chave dizendo como está agora.</summary>
    internal static FrameworkElement Row(Tweak t, bool busy, Action<Tweak, bool> set)
    {
        var on = Tweaker.On(t); var s = Ui.Switch(t.Name, on, x => set(t, x)); s.IsEnabled = !busy; s.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(s, Dock.Right);
        AutomationProperties.SetHelpText(s, on ? t.Text : t.Off);
        var name = Ui.Text(t.Name, 14.5, wrap: true); var words = Ui.Stack(name); words.Margin = new(0, 0, 24, 0);
        foreach (var (state, text) in new[] { (true, t.Text), (false, t.Off) })
        {
            var now = state == on; var label = Ui.Text(state ? "Ligado" : "Desligado", 12.5, ink: now ? state ? "Acc" : "Ink" : "Ink2"); (label.Width, label.VerticalAlignment) = (74, VerticalAlignment.Top); DockPanel.SetDock(label, Dock.Left);
            var says = Ui.Text(text, 12.5, ink: now ? "Ink" : "Ink2", wrap: true); var line = new DockPanel { Margin = new(0, 3, 0, 0), Children = { label } };
            if (state == t.Usual) { says.Margin = new(0, 0, 10, 0); line.Children.Add(new WrapPanel { Children = { says, Ui.Text("Padrão do Windows", 12, ink: "Ink2", margin: new(0, .5, 0, 0)) } }); } else line.Children.Add(says);
            words.Children.Add(line);
        }
        if (t.Cost is { } c) words.Children.Add(Ui.Text(c, 12.5, ink: "Warn", margin: new(74, 3, 0, 0), wrap: true));
        if (Tweaker.Refused.GetValueOrDefault(t.Id) is { } why) { var no = Ui.Text("Não mudou: " + why + ".", 12.5, ink: "Crit", margin: new(0, 6, 0, 0), wrap: true); AutomationProperties.SetLiveSetting(no, AutomationLiveSetting.Assertive); words.Children.Add(no); }
        return Ui.Stack(new DockPanel { Margin = new(0, 13, 0, 13), Children = { s, words } }, Ui.Rule());
    }
}

/// <summary>Aplicativos que vêm com o Windows: a pessoa marca os que não usa.</summary>
internal sealed class BundledHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("Lendo os aplicativos", 26), _sub = Soft("", 3); private readonly Button _go; private readonly StackPanel _ask = new(), _list = new(), _gone = new(); private readonly Flow _flow = new() { Margin = new(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly HashSet<string> _marked = []; private Dictionary<string, string>? _have; private bool _busy; private (string, string)? _said;
    public BundledHome(MainWindow w) : base(w)
    {
        _go = Ui.Button("Remover os marcados", Ask, style: "Main"); (_go.Height, _go.Padding, _go.VerticalAlignment, _go.Margin) = (38, new(18, 0, 18, 0), VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(_go, Dock.Right);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite); AutomationProperties.SetName(_flow, "Andamento da remoção");
        foreach (var x in new UIElement[] { Band(89, ["ATime", "Acc"], new DockPanel { Children = { _go, Ui.Stack(_title, _sub, _flow) } }), _ask, _list, _gone }) Body.Children.Add(x);
        Loaded += async (_, _) => { if (_busy) return; _have = await Task.Run(Bundled.List); Draw(); };
    }
    private BuiltIn[] Shown => [.. BuiltIns.All.Where(b => _have?.ContainsKey(b.Package) == true).OrderBy(b => Lang.Show(b.Name), StringComparer.CurrentCultureIgnoreCase)];
    private void Ask()
    {
        _ask.Children.Clear(); var l = Shown.Where(b => _marked.Contains(b.Package)).ToArray(); if (l.Length == 0) return;
        var yes = Ui.Button("Remover agora", () => { _ask.Children.Clear(); Run(l); }, style: "Main"); var no = Ui.Button("Cancelar", () => { _ask.Children.Clear(); _go.Focus(); }); no.Margin = new(10, 0, 0, 0); var line = Ui.Across(yes, no); line.Margin = new(0, 14, 0, 0);
        var s = Ui.Stack(Ui.Text(l.Length == 1 ? "Remover 1 aplicativo?" : $"Remover {l.Length} aplicativos?", 14.5), Soft("O que estiver guardado dentro deles é apagado e não volta. O aplicativo em si pode ser instalado de novo pela Microsoft Store.", 4));
        foreach (var b in l) { s.Children.Add(Ui.Text(b.Name, 13.5, margin: new(0, 8, 0, 0))); if (b.Cost is { } c) s.Children.Add(Ui.Text(c, 12.5, ink: "Warn", wrap: true)); } s.Children.Add(line);
        _ask.Children.Add(Box(s, new(0, 14, 0, 0))); yes.Focus();
    }
    private async void Run(BuiltIn[] l)
    {
        (_busy, _said) = (true, null); Draw(); var bad = await Bundled.Remove(l, i => { _title.Text = l.Length == 1 ? "Removendo o aplicativo" : $"Removendo {i + 1} de {l.Length} aplicativos"; _flow.Value = l.Length > 1 ? i * 100 / l.Length : null; });
        _have = await Task.Run(Bundled.List); foreach (var b in l) _marked.Remove(b.Package); _busy = false; var n = l.Length - bad.Length;
        _said = (n == 0 ? "Nada foi removido" : n == 1 ? "1 aplicativo removido" : $"{n} aplicativos removidos", bad.Length == 0 ? "Pronto." : "O Windows não deixou remover: " + string.Join(", ", bad.Select(Lang.Show)) + "."); Draw();
    }
    private void Draw()
    {
        var l = Shown; var n = l.Count(b => _marked.Contains(b.Package)); (_go.IsEnabled, _go.Visibility) = (n > 0 && !_busy, l.Length > 0 ? Visibility.Visible : Visibility.Collapsed); _flow.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        if (_busy) _sub.Text = "Não feche o Lastro nem desligue agora."; else (_title.Text, _sub.Text) = _said ?? (l.Length == 0 ? ("Nenhum aplicativo sobrando", "Os que vêm com o Windows e podem sair já não estão aqui.") : (l.Length == 1 ? "1 aplicativo veio com o Windows" : $"{l.Length} aplicativos vieram com o Windows", "Marque os que você não usa. Loja, fotos, calculadora e segurança não aparecem, porque fazem falta."));
        _list.Children.Clear(); if (l.Length > 0) { _list.Children.Add(Title("Instalados nesta conta")); _list.Children.Add(Ui.Rule()); }
        foreach (var b in l)
        {
            var box = new CheckBox { IsChecked = _marked.Contains(b.Package), VerticalAlignment = VerticalAlignment.Center, IsEnabled = !_busy }; AutomationProperties.SetName(box, "Marcar " + Lang.Show(b.Name)); box.Click += (_, _) => { if (box.IsChecked == true) _marked.Add(b.Package); else _marked.Remove(b.Package); _ask.Children.Clear(); _said = null; Draw(); };
            _list.Children.Add(SettingsPage.Line(b.Name, b.Text, box));
        }
        _gone.Children.Clear(); if (Bundled.Gone.Count == 0) return; _gone.Children.Add(Title("Removidos agora")); _gone.Children.Add(Ui.Rule());
        foreach (var (p, f) in Bundled.Gone) if (BuiltIns.Find(p) is { } b) _gone.Children.Add(SettingsPage.Line(b.Name, b.Text, Ui.Button("Instalar de novo", () => { if (!Machine.Sample) Bundled.Store(f); }, "Abrir na Microsoft Store: " + Lang.Show(b.Name))));
    }
}

/// <summary>Programas que abrem junto com o Windows, e a limpeza de arquivos que sobram.</summary>
internal sealed class StartupHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("Lendo os programas", 26), _sub = Soft("", 3), _note = Soft("", 10); private readonly StackPanel _list = new(), _room = new(); private List<StartupItem>? _all;
    public StartupHome(MainWindow w) : base(w)
    {
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite); var more = Ui.Button("Ver no Windows", () => Open("ms-settings:startupapps"), "Abrir os aplicativos de inicialização do Windows"); more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new(0, 14, 0, 0);
        foreach (var x in new UIElement[] { Band(97, ["ACpu", "Acc"], _title, _sub), _note, _list, Soft("Os da Microsoft Store ficam só na lista do próprio Windows.", 14), more, _room }) Body.Children.Add(x);
        _note.Visibility = Visibility.Collapsed; Loaded += (_, _) => { Load(); Room(); };
    }
    internal static void Open(string uri) { if (Machine.Sample) return; try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }
    private async void Load() { _all = await Task.Run(Startup.List); Draw(); }
    private void Draw()
    {
        if (_all is null) return; var n = _all.Count(x => x.On); _title.Text = n == 0 ? "Nenhum programa abre com o Windows" : n == 1 ? "1 programa abre com o Windows" : $"{n} programas abrem com o Windows"; _sub.Text = "Quanto menos, mais rápido o PC fica pronto. Desligar não remove o programa: ele só deixa de abrir sozinho.";
        _list.Children.Clear(); if (_all.Count > 0) { _list.Children.Add(Title("Abrem sozinhos")); _list.Children.Add(Ui.Rule()); }
        foreach (var i in _all)
        {
            var s = Ui.Switch("Abrir com o Windows: " + i.Name, i.On, async on => { _list.IsEnabled = false; var why = await Startup.Set(i, on); _list.IsEnabled = true; _note.Text = why is null ? "" : why + "."; _note.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible; Load(); });
            _list.Children.Add(SettingsPage.Line(i.Name, (i.Maker is { Length: > 0 } m ? m + ". " : "") + (i.All ? "Vale para todas as contas, e o Windows pede o seu Sim" : "Só nesta conta"), s));
        }
    }
    private async void Room(string? said = null)
    {
        var (temp, bin) = await Task.Run(() => (Cleaner.Temp(), Cleaner.Bin())); _room.Children.Clear(); _room.Children.Add(Title("Liberar espaço")); if (said is not null) _room.Children.Add(Ui.Text(said, 13.5, ink: "Acc", margin: new(0, 0, 0, 8))); _room.Children.Add(Ui.Rule());
        Row("Arquivos temporários", "Sobras de instalações e programas, paradas há mais de um dia", temp, "Apagar", Cleaner.ClearTemp); Row("Lixeira", "O que você já apagou, em todos os discos", bin, "Esvaziar", Cleaner.ClearBin);
        var more = Ui.Button("Mais limpeza no Windows", () => Open("ms-settings:storagesense"), "Abrir o Armazenamento do Windows"); (more.HorizontalAlignment, more.Margin) = (HorizontalAlignment.Left, new(0, 14, 0, 0)); _room.Children.Add(more);
        void Row(string name, string text, (long Bytes, int Files) s, string word, Func<long> clear)
        {
            Button b = null!; var sure = false; b = Ui.Button(word, async () => { if (!sure) { sure = true; b.Content = "Apagar de vez"; b.SetResourceReference(StyleProperty, "Main"); return; } _room.IsEnabled = false; var got = await Task.Run(clear); _room.IsEnabled = true; Room(got > 0 ? $"{Time.Bytes(got)} liberados" : "Nada foi apagado"); }, $"{word}: {Lang.Show(name)}"); b.IsEnabled = s.Files > 0;
            var size = Ui.Text(s.Files == 0 ? "Vazio" : Time.Bytes(s.Bytes), 14, margin: new(0, 0, 14, 0)); size.VerticalAlignment = VerticalAlignment.Center; _room.Children.Add(SettingsPage.Line(name, text, size, b));
        }
    }
}
