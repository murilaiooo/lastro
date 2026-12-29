using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>Os programas instalados: a versão de cada um, se há mais nova no catálogo do winget, e a atualização por aqui mesmo.</summary>
internal sealed class ProgramsHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("Lendo os programas", 26), _sub = Soft("", 3), _hint = Ui.Text("Buscar programa", ink: "Ink2"), _note = Soft("", 14);
    private readonly Button _look, _every, _stop, _more; private readonly StackPanel _list = new(), _done = new(), _ask = new();
    private readonly Flow _flow = new() { Margin = new(0, 12, 0, 0), Visibility = Visibility.Collapsed }; private readonly TextBox _find = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Dictionary<string, (TextBlock State, Flow Bar)> _live = [];
    private static readonly Dictionary<string, ImageSource?> Icons = [];
    private static List<InstalledProgram>? _have; private IReadOnlyList<ProgramRow> _rows = [];
    private const string ByName = "Por nome", ByDate = "Instalados por último", BySize = "Maiores primeiro"; private string _sort = ByName; private string? _asking; private bool _parts;

    public ProgramsHome(MainWindow w) : base(w)
    {
        _look = Ui.Button("Procurar versões novas", () => _ = Updates.Look(), "Procurar versões novas dos seus programas", "Main"); (_look.Height, _look.Padding) = (38, new(18, 0, 18, 0));
        _every = Ui.Button("Atualizar todos", Every, "Atualizar todos os programas que têm versão nova", "Main"); (_every.Height, _every.Padding, _every.Margin) = (38, new(18, 0, 18, 0), new(10, 0, 0, 0));
        _stop = Ui.Button("Parar depois deste", () => Updates.Unqueue(), "Terminar o programa de agora e não atualizar os outros"); (_stop.Height, _stop.Padding, _stop.Margin) = (38, new(18, 0, 18, 0), new(10, 0, 0, 0));
        var both = Ui.Across(_look, _every, _stop); (both.VerticalAlignment, both.Margin) = (VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(both, Dock.Right);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite); AutomationProperties.SetName(_flow, "Andamento dos programas"); AutomationProperties.SetName(_find, "Buscar programa");
        _find.TextChanged += (_, _) => { _hint.Visibility = _find.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; Draw(); };
        (_hint.IsHitTestVisible, _hint.VerticalAlignment, _hint.Margin) = (false, VerticalAlignment.Center, new(11, 0, 0, 0));
        var sort = Ui.Picker("Ordem", [ByName, BySize, ByDate], () => _sort, x => { _sort = x; Draw(); }); sort.Margin = new(10, 0, 0, 0);
        var tools = new WrapPanel { Margin = new(0, 18, 0, 0), Children = { new Grid { Children = { _find, _hint } }, sort } };
        _more = Ui.Button("", () => { _parts = !_parts; Draw(); }); (_more.HorizontalAlignment, _more.Margin) = (HorizontalAlignment.Left, new(0, 14, 0, 0));
        var use = Ui.Button("Quanto cada um usou", () => W.Go("Aplicativos")); var plan = Ui.Button("Regras por programa", () => W.Go("Energia por programa")); plan.Margin = new(10, 0, 0, 0); var links = Ui.Across(use, plan); links.Margin = new(0, 22, 0, 0);
        foreach (var x in new UIElement[] { Band(59, ["ACpu", "ATime"], new DockPanel { Children = { both, Ui.Stack(_title, _sub, _flow) } }), _ask, tools, _list, _more, _note, _done, links }) Body.Children.Add(x);
        Loaded += (_, _) => { Updates.Changed -= Changed; Updates.Changed += Changed; Updates.Moved -= Moved; Updates.Moved += Moved; Uninstaller.Changed -= Out; Uninstaller.Changed += Out; Uninstaller.Gone.Clear(); Load(); }; Unloaded += (_, _) => { Updates.Changed -= Changed; Updates.Moved -= Moved; Uninstaller.Changed -= Out; };
    }
    public override void Show(View v) { }

    private int _reading;
    private async void Load() { Draw(); await Read(); await Updates.Recall(); }
    /// <summary>Lê a lista e depois os desenhos, para os nomes aparecerem na hora.</summary>
    private async Task Read()
    {
        var turn = ++_reading; var l = await Task.Run(InstalledPrograms.List); if (turn != _reading) return;
        _have = l; Draw();
        var need = l.Select(p => p.Icon).OfType<string>().Distinct().Where(i => !Icons.ContainsKey(i)).ToArray();
        var got = await Task.Run(() => need.Select(i => (i, InstalledPrograms.Icon(i))).ToArray()); foreach (var (i, pic) in got) Icons[i] = pic;
        if (turn == _reading) Draw();
        if (l.All(p => p.Size is not null)) return;
        // Quem não informa o tamanho é medido por último, sem segurar a lista
        _weighing = true; Draw(); var full = await Task.Run(() => InstalledPrograms.Measure(l)); if (turn != _reading) return; (_have, _weighing) = (full, false); Draw();
    }
    private bool _weighing;
    private void Out() => Dispatcher.BeginInvoke(() => { if (Uninstaller.Busy is null) _ = Read(); else Draw(); });
    // Depois de instalar, a versão muda: a lista é lida de novo quando a fila termina
    private void Changed() => Dispatcher.BeginInvoke(() => { if (Updates.ProgramsRunning || Updates.Looking) Draw(); else _ = Read(); });
    private void Moved() => Dispatcher.BeginInvoke(() =>
    {
        foreach (var (k, (text, bar)) in _live) { if (Updates.State.TryGetValue(k, out var s)) { text.Text = s.Text; text.SetResourceReference(TextBlock.ForegroundProperty, s.Ink); } Bar(k, bar); }
        Head();
    });
    private static void Bar(string k, Flow bar) { var on = Updates.Percent.TryGetValue(k, out var p); bar.Visibility = on ? Visibility.Visible : Visibility.Collapsed; bar.Value = on ? p : 0; }

    private bool Left(InstalledProgram p) => Uninstaller.Gone.Any(g => g.Key == p.Key) && _have?.Any(h => h.Key == p.Key) != true;
    private static bool Good(ProgramRow r) => r.Update is { } u && Updates.State.TryGetValue(u.Id, out var s) && s.Ink == "Acc";
    private static bool Waits(ProgramRow r) => r.Update is { } u && (Updates.Queued(u.Id) || Updates.Installing == u.Id);
    /// <summary>O que "Atualizar todos" leva: fica de fora o que mexe no próprio Lastro ou nas ventoinhas, e o que tem versão desconhecida.</summary>
    private ProgramUpdate[] Todo => [.. _rows.Where(r => r.State == Fresh.New && !Good(r) && !Waits(r) && !Left(r.Program)).Select(r => r.Update!).Where(u => Winget.Care(u.Id) is null && u.Installed is not null).OrderBy(u => Lang.Show(u.Name), StringComparer.CurrentCultureIgnoreCase)];
    private void Every()
    {
        _ask.Children.Clear(); var go = Todo; if (go.Length == 0) return;
        var yes = Ui.Button("Atualizar agora", () => { _ask.Children.Clear(); Updates.Enqueue(go); }, style: "Main"); var no = Ui.Button("Cancelar", () => { _ask.Children.Clear(); _every.Focus(); }); no.Margin = new(10, 0, 0, 0);
        var line = Ui.Across(yes, no); line.Margin = new(0, 12, 0, 0);
        _ask.Children.Add(Box(Ui.Stack(Ui.Text(go.Length == 1 ? "Atualizar 1 programa?" : $"Atualizar {go.Length} programas, um depois do outro?", 14.5, wrap: true),
            Soft("Salve o seu trabalho e feche esses programas antes. O Windows pode pedir o seu Sim em alguns. Depois, não dá para voltar à versão anterior por aqui.", 4), line), new(0, 14, 0, 0)));
        yes.Focus();
    }

    /// <summary>Título, frase e barra do topo: o que está acontecendo agora.</summary>
    private void Head()
    {
        var fresh = _rows.Count(r => r.State == Fresh.New && !Good(r) && !Left(r.Program)); var (total, over, good) = Updates.ProgramRound; var all = _rows.Count(r => !Left(r.Program)); var run = Updates.ProgramsRunning;
        _title.Text = Updates.Looking ? "Procurando versões novas"
            : run ? total <= 1 ? "Atualizando o programa" : $"Atualizando {Math.Min(over + 1, total)} de {total} programas"
            : Updates.NeedsTerms ? "Falta você aceitar os termos da Microsoft" : Updates.ProgramsWhy is not null ? "Não deu para procurar"
            : total > 0 ? good == total ? total == 1 ? "Programa atualizado" : $"{total} programas atualizados" : good == 0 ? total == 1 ? "O programa não foi atualizado" : "Nenhum programa foi atualizado" : $"{good} de {total} programas atualizados"
            : _have is null ? "Lendo os programas" : Updates.Programs is null ? all == 1 ? "1 programa instalado" : $"{all} programas instalados" : fresh == 0 ? "Nenhum programa para atualizar" : fresh == 1 ? "1 programa tem versão nova" : $"{fresh} programas têm versão nova";
        _sub.Text = Updates.Looking ? "Costuma levar menos de 1 minuto." : run ? "Pode usar o PC e trocar de tela, mas não feche o Lastro nem desligue agora."
            : Updates.NeedsTerms ? "A lista de programas é da Microsoft. Os termos estão em aka.ms/microsoft-store-terms-of-transaction." : Updates.ProgramsWhy is { } w ? w + "."
            : total > 0 ? good == total ? "Pronto." : "O motivo está ao lado de cada um."
            : Updates.When is { } t ? $"{Lang.Show(Updates.At(t))}. {Lang.Show("O Lastro olha a lista oficial da Microsoft.")}{(Updates.Unread > 0 ? $" {Updates.Unread} não deram para ler." : "")}" : "O Lastro só instala quando você clica.";
        var on = Updates.Looking || run; _flow.Visibility = on ? Visibility.Visible : Visibility.Collapsed; _flow.Value = run && total > 1 ? over * 100 / total : null;
        _look.Content = Updates.Looking ? "Procurando" : Updates.NeedsTerms ? "Aceitar os termos e procurar" : "Procurar versões novas"; _look.IsEnabled = !on && Updates.Installing is null && !Updates.Running && !Updates.LookingDrivers && Uninstaller.Busy is null;
        _look.Visibility = run ? Visibility.Collapsed : Visibility.Visible;
        var todo = Todo.Length; _every.Visibility = todo > 1 && !on ? Visibility.Visible : Visibility.Collapsed; _every.IsEnabled = _look.IsEnabled; _stop.Visibility = run && total - over > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (todo > 1) _look.SetResourceReference(StyleProperty, typeof(System.Windows.Controls.Button)); else _look.SetResourceReference(StyleProperty, "Main");
    }

    private void Draw()
    {
        _live.Clear(); _list.Children.Clear(); if (Updates.Looking || Updates.ProgramsRunning) _ask.Children.Clear();
        _rows = _have is null ? [] : Programs.Merge([.. _have, .. Uninstaller.Gone.Where(g => _have.All(h => h.Key != g.Key))], Updates.Programs, Updates.Catalog, Updates.Memory.Ignored, Updates.Programs is not null); Head();
        if (_have is null) return;
        var find = Finder.Flat(_find.Text.Trim());
        var seen = _rows.Where(r => find.Length == 0 || Finder.Flat(Lang.Show(r.Program.Name) + " " + r.Program.Publisher).Contains(find, StringComparison.Ordinal)).ToArray();
        bool Hide(ProgramRow r) => !_parts && find.Length == 0 && r.State is not Fresh.New && Programs.Component(r.Program.Name);
        var hidden = seen.Count(Hide); var parts = _rows.Count(r => r.State is not Fresh.New && Programs.Component(r.Program.Name));
        foreach (var g in seen.Where(r => !Hide(r)).GroupBy(r => Good(r) ? 1 : r.State == Fresh.New ? 0 : 2).OrderBy(g => g.Key))
        {
            var head = DriversHome.Row(Ui.Text(g.Key == 0 ? "Têm versão nova" : g.Key == 1 ? "Atualizados agora" : seen.Any(r => r.State == Fresh.New) ? "Os outros" : "Programa", 15.5), Ui.Text("Situação", 12.5, ink: "Ink2"), Ui.Text("Versão", 12.5, ink: "Ink2"), Ui.Text("Tamanho", 12.5, ink: "Ink2"), null); head.Margin = new(0, 18, 0, 8);
            foreach (FrameworkElement e in head.Children) e.VerticalAlignment = VerticalAlignment.Bottom;
            _list.Children.Add(head); _list.Children.Add(Ui.Rule());
            var order = g.OrderBy(r => Lang.Show(r.Program.Name), StringComparer.CurrentCultureIgnoreCase); if (_sort == BySize) order = g.OrderByDescending(r => r.Program.Size ?? -1).ThenBy(r => Lang.Show(r.Program.Name), StringComparer.CurrentCultureIgnoreCase); else if (_sort == ByDate) order = g.OrderByDescending(r => r.Program.Date ?? DateOnly.MinValue).ThenBy(r => r.Program.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var r in order) { _list.Children.Add(Line(r)); _list.Children.Add(Ui.Rule()); }
        }
        if (seen.Length == 0) _list.Children.Add(Soft(_rows.Count == 0 ? "O Windows não informou nenhum programa." : "Nenhum programa com esse nome.", 18));
        _more.Visibility = parts > 0 && find.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _more.Content = _parts ? "Esconder os componentes" : hidden == 1 ? "Mostrar mais 1 componente" : $"Mostrar mais {hidden} componentes"; AutomationProperties.SetHelpText(_more, "Partes que outros programas instalam, como o Visual C++ e o .NET");
        _note.Text = "Programa fora da lista da Microsoft se atualiza sozinho ou pelo site de quem fez. Os da Microsoft Store se atualizam por ela.";
        _done.Children.Clear(); if (Updates.Memory.Done.Length == 0) return;
        _done.Children.Add(Title("O que já foi atualizado"));
        foreach (var n in Updates.Memory.Done.Take(12)) _done.Children.Add(PartsHome.Line(n.Name, $"{n.At.ToString(Time.F("d MMM, HH:mm"), Time.Pt)}. De {n.From ?? "versão desconhecida"} para {n.To}", (n.Text, n.Ok ? "Acc" : "Warn")));
    }

    private FrameworkElement Line(ProgramRow r)
    {
        var (p, u) = (r.Program, r.Update); var busy = Updates.Looking || Updates.LookingDrivers || Updates.Running || Updates.Installing is not null && !Updates.ProgramsRunning || Uninstaller.Busy is not null; var left = Left(p);
        var (state, ink, latest) = r.State switch
        {
            Fresh.New => ("Tem versão nova", "Warn", u!.Available), Fresh.Current => ("Em dia", "Acc", "É a mais nova"), Fresh.Ignored => ("Ignorado", "Ink2", u!.Available),
            Fresh.Store => ("Instalado", "Ink2", "Pela Microsoft Store"), Fresh.Outside => ("Instalado", "Ink2", "Fora da lista da Microsoft"), Fresh.Self => ("Instalado", "Ink2", "Pelo botão no topo do Lastro"),
            Fresh.Unsure => ("Instalado", "Ink2", r.Why ?? "Não deu para conferir"), _ => ("Instalado", "Ink2", "Ainda não procurei"),
        };
        if (left) u = null;
        var says = Ui.Text(state, 14, ink: ink, wrap: true); if (r.State != Fresh.Unasked) says.ToolTip = null; var where = Soft(latest, 1); StackPanel? act = null;
        // Um elemento só pode estar num lugar: cada situação monta a sua célula uma vez
        UIElement cell = u is not null ? new StackPanel() : r.State == Fresh.Unasked || left ? says : Ui.Stack(says, where);
        void Act(FrameworkElement b) { b.HorizontalAlignment = HorizontalAlignment.Right; (act ??= new()).Children.Add(b); }
        if (u is not null)
        {
            var now = Updates.State.GetValueOrDefault(u.Id); var terms = now.Text == Updates.Terms; var care = Winget.Care(u.Id);
            if (now.Text is not null) { says.Text = now.Text; says.SetResourceReference(TextBlock.ForegroundProperty, now.Ink); }
            var bar = new Flow { Margin = new(0, 6, 0, 0) }; Bar(u.Id, bar); AutomationProperties.SetName(bar, p.Name); AutomationProperties.SetLiveSetting(says, AutomationLiveSetting.Polite); _live[u.Id] = (says, bar); if (now.Text is not null) where.Visibility = Visibility.Collapsed; var c = Ui.Stack(says, where, bar); if (care is not null && now.Text is null && r.State == Fresh.New) c.Children.Add(Soft(care + ".", 2)); cell = c;
            var fans = u.Id.Equals("namazso.PawnIO", StringComparison.OrdinalIgnoreCase) && W.Cool is { } h && FansHome.Ours(h) > 0;
            if (r.State == Fresh.Ignored) Act(Ui.Button("Voltar a avisar", () => Updates.Ignore(u.Id, false), "Voltar a avisar sobre " + p.Name));
            else if (Updates.Queued(u.Id)) Act(Ui.Button("Tirar da fila", () => Updates.Unqueue(u.Id), "Tirar da fila: " + p.Name));
            else if (Updates.Installing != u.Id && !Good(r))
            {
                var word = terms ? "Aceitar e atualizar" : now.Ink == "Warn" ? "Tentar de novo" : "Atualizar"; var go = Ui.Button(word, () => Updates.Enqueue([u], terms), $"{word}: {p.Name}", Todo.Length < 2 ? "Main" : null); go.IsEnabled = !busy && !fans; Act(go);
                var skip = Ui.Button("Ignorar", () => Updates.Ignore(u.Id, true), "Não avisar mais sobre " + p.Name, "Link"); Act(skip);
            }
        }
        if (p.Key is { } key && Uninstaller.State.GetValueOrDefault(key) is { Text: not null } un && (left || !Uninstaller.Gone.Any(g => g.Key == key))) { var t = Ui.Text(un.Text, 14, ink: un.Ink, wrap: true); AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite); cell = t; }
        // O próprio Lastro sai pelo Windows: ele não pode tirar a si mesmo enquanto cuida das ventoinhas
        if (!left && r.State != Fresh.Self && Uninstaller.Can(p) && Uninstaller.Busy != p.Key && (u is null || Updates.Installing != u.Id && !Updates.Queued(u.Id)))
        {
            var bye = Ui.Button("Desinstalar", () => { _asking = p.Key; Draw(); }, "Desinstalar: " + p.Name, "Link"); bye.IsEnabled = !busy && !Updates.ProgramsRunning; Act(bye);
        }
        // Quem não tem desenho ganha a inicial, para os nomes ficarem alinhados
        FrameworkElement icon;
        if (p.Icon is { } at && Icons.GetValueOrDefault(at) is { } pic) icon = new Image { Source = pic, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        else { var first = Ui.Text(Lang.Show(p.Name)[..1].ToUpper(Time.Pt), 14, ink: "Ink2"); (first.HorizontalAlignment, first.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center); var b = new Border { Width = 28, Height = 28, CornerRadius = new(6), Child = first, VerticalAlignment = VerticalAlignment.Center }; b.SetResourceReference(Border.BackgroundProperty, "Rule"); icon = b; }
        icon.Margin = new(0, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left);
        var name = Ui.Stack(Ui.Text(p.Name, 14.5, wrap: true)); if (p.Publisher.Length > 0) name.Children.Add(Soft(p.Publisher)); name.VerticalAlignment = VerticalAlignment.Center;
        var have = Good(r) ? u!.Available : u?.Installed ?? p.Version ?? "Versão desconhecida";
        var row = DriversHome.Row(new DockPanel { Children = { icon, name } }, cell, DriversHome.Two(p.Date is { } d && !Good(r) ? $"{have}\n{d.ToString(Time.F("dd/MM/yyyy"), Time.Pt)}" : have), Weight(p), act); row.Margin = new(0, 9, 0, 9);
        return _asking is not null && _asking == p.Key && !left ? Ui.Stack(row, Sure(p)) : row;
    }
    private TextBlock Weight(InstalledProgram p)
    {
        var t = p.Size is { } b ? Ui.Text(Time.Bytes(b), 13.5) : Ui.Text(_weighing ? "Medindo" : "Não informado", 13.5, ink: "Ink2", wrap: true);
        if (p.Size is null && !_weighing) t.ToolTip = "O programa não disse o tamanho ao Windows, e a pasta dele não dá para medir"; return t;
    }
    /// <summary>A pergunta aparece embaixo do próprio programa, com o que acontece depois do Sim.</summary>
    private Border Sure(InstalledProgram p)
    {
        var msi = !p.Store && Programs.Remover(p.Uninstall)?.Msi == true; var pawn = p.Name.StartsWith("PawnIO", StringComparison.OrdinalIgnoreCase); var fans = pawn && W.Cool is { } h && FansHome.Ours(h) > 0;
        var s = Ui.Stack(Ui.Text($"Desinstalar {p.Name}?", 14.5, wrap: true), Soft(p.Store ? "Ele sai do PC na hora. O que estiver guardado dentro dele é apagado e não volta." : msi ? "Ele sai do PC em seguida. Se o Windows pedir, clique em Sim." : "O desinstalador dele abre em outra janela. Siga os passos por lá.", 4));
        var care = pawn ? fans ? "O controle das ventoinhas usa este programa. Antes, volte as ventoinhas ao automático" : "O controle das ventoinhas do Lastro para de funcionar sem ele"
            : Programs.Component(p.Name) ? "Outros programas podem precisar deste componente para abrir" : p.Name.Contains("driver", StringComparison.OrdinalIgnoreCase) ? "Sem o driver, uma peça do PC pode parar de funcionar direito" : null;
        if (care is not null) s.Children.Add(Ui.Text(care + ".", 13, ink: "Warn", margin: new(0, 6, 0, 0), wrap: true));
        var yes = Ui.Button("Desinstalar agora", () => { _asking = null; _ = Uninstaller.Run(p); }, "Desinstalar agora: " + p.Name, "Main"); yes.IsEnabled = !fans && Uninstaller.Busy is null && !Updates.ProgramsRunning && !Updates.Running; var no = Ui.Button("Cancelar", () => { _asking = null; Draw(); }); no.Margin = new(10, 0, 0, 0);
        var line = Ui.Across(yes, no); line.Margin = new(0, 12, 0, 0); s.Children.Add(line); var b = Box(s, new(0, 2, 0, 12)); b.Loaded += (_, _) => b.BringIntoView(); return b;
    }
}
