using System.Text;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Janela, menu lateral e período. Só fala com o serviço pelo pipe, e mantém o que já mostrava se ele parar.</summary>
internal sealed class MainWindow : Window
{
    /// <summary>Os assuntos. Cada um guarda as telas que respondem à mesma pergunta.</summary>
    private static readonly (string Name, string[] Pages)[] Sections =
    [
        ("Painel", ["Visão geral"]), ("Refrigeração", ["Ventoinhas", "Temperaturas"]), ("Desempenho", ["Hardware", "Peças", "Energia", "Armazenamento"]), ("Luzes", ["Luzes"]), ("Rede", ["Rede", "Bloquear internet"]), ("Drivers", ["Drivers"]), ("Programas", ["Programas instalados", "Energia por programa"]), ("Otimizar", ["Otimizações", "Aplicativos do Windows", "Abrir com o Windows"]),
        ("Jogos", ["Painel de jogos", "Controle de videogame", "Partidas"]), ("Uso", ["Aplicativos", "Atividade", "Sessões"]), ("Histórico", ["Saúde do sistema", "Relatórios"]), ("Configurações", ["Configurações"]),
    ];
    private static readonly string[] Places = [.. Sections.SelectMany(s => s.Pages)];
    /// <summary>Menu do modo simples: uma tela por assunto, com nome que qualquer pessoa entende. As outras abrem pelos links e por Opções avançadas.</summary>
    private static readonly (string Name, string[] Pages)[] Short =
    [
        ("Início", ["Visão geral"]), ("Ventoinhas", ["Ventoinhas"]), ("Temperaturas", ["Temperaturas"]), ("Peças", ["Peças"]), ("Luzes", ["Luzes"]), ("Drivers", ["Drivers"]), ("Internet", ["Rede", "Bloquear internet"]), ("Programas", ["Programas instalados", "Aplicativos", "Energia por programa"]), ("Otimizar", ["Otimizações", "Aplicativos do Windows", "Abrir com o Windows"]), ("Jogos", ["Painel de jogos", "Controle de videogame"]), ("Histórico", ["Relatórios"]), ("Configurações", ["Configurações"]),
    ];
    private static (string Name, string[] Pages)[] Menu => Mode.Full ? Sections : Short;
    /// <summary>No modo simples, a tela completa está aberta por cima da simples.</summary>
    private bool _deep;
    public Page? Shown => _page;
    private bool Plain => !Mode.Full && !_deep;

    private readonly PipeClient _pipe, _livePipe;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, Page> _pages = [];
    private readonly Dictionary<string, RadioButton> _nav = [];
    /// <summary>Última tela vista de cada assunto: voltar a ele volta a ela.</summary>
    private readonly Dictionary<string, string> _last = [];
    private readonly StackPanel _subs = new() { Orientation = Orientation.Horizontal };
    private Gauges _gauges = null!;
    private ContentControl _tool = new();
    private long _coolAt = long.MinValue / 2;
    /// <summary>Temperaturas e ventoinhas de agora, lidas sem apressar o gravador.</summary>
    public ThermalLive? Cool { get; private set; }
    private Grid _root = new();
    private ScrollViewer _scroll = new();
    private Border _banner = new();
    private Button? _tray, _search;
    private TextBlock _bannerText = new(), _periodText = new(), _footLeft = new(), _footRight = new();
    private Button _next = new(), _compare = new(), _hold = new();
    private TextBlock _holdText = new(), _state = new();
    /// <summary>Instante em que a tela parou de andar. A gravação não para.</summary>
    private long? _held;
    private bool _heldBySelection;
    /// <summary>Período de antes de ampliar.</summary>
    private Period? _whole;
    private FrameworkElement _periodBox = new();

    private string _at = PageNames.Contains(UserPrefs.Now.StartPage) ? UserPrefs.Now.StartPage : UserPrefs.Now.StartPage == "Atualizar programas" ? "Programas instalados" : "Visão geral"; // o nome antigo, até a 2.8.4
    public static IEnumerable<string> PageNames => Places;
    private Page? _page;
    private View? _view;
    private LiveReply? _live;
    private Period _period = Period.Of(UserPrefs.Now.StartPeriod is var sp && Period.Names.Contains(sp) && sp != Period.Names[^1] ? sp : "Hoje");
    private bool _comparing = UserPrefs.Now.Compare, _ticking;
    private (long From, long To)? _sel;
    private DateTime _first = DateTime.Today;
    private int _seq;
    private long _loadedAt = long.MinValue / 2;
    private long? _openIncident;
    private bool _closing;

    public MainWindow(PipeClient pipe, string[] args)
    {
        (_pipe, _livePipe) = (pipe, PipeClient.FromArgs(args));
        (Title, MinWidth, MinHeight, Width, Height) = ("Lastro", Math.Min(750, SystemParameters.WorkArea.Width), Math.Min(500, SystemParameters.WorkArea.Height), Math.Min(1440, SystemParameters.WorkArea.Width * .9), Math.Min(920, SystemParameters.WorkArea.Height * .92));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // A janela entrega o próprio ícone: o Windows guarda o do programa e continuaria mostrando o antigo depois de atualizar
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Lastro;component/lastro.ico"));
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "Back");
        WindowChrome.SetWindowChrome(this, new() { CaptionHeight = 40, GlassFrameThickness = new(0, 0, 0, 1), ResizeBorderThickness = new(6), UseAeroCaptionButtons = false });
        if (Array.IndexOf(args, "--ocorrencia") is >= 0 and var i && i + 1 < args.Length && long.TryParse(args[i + 1], out var id)) { _openIncident = id; _at = "Saúde do sistema"; }
        if (Array.IndexOf(args, "--tela") is >= 0 and var t && t + 1 < args.Length && Places.Contains(args[t + 1])) _at = args[t + 1];
        else if (_openIncident is null && !Mode.Full && SectionOf(_at).Length == 0) _at = "Visão geral";
        if (UserPrefs.Now.Setup == false && _openIncident is null && !args.Contains("--tela") && !args.Contains("--captura")) _at = SetupHome.Name_;
        Build();
        _tick.Tick += (_, _) => Tick();
        SizeChanged += (_, _) => { Size(); _compact(); };
        Activated += (_, _) => { if (IsLoaded) Tick(); };
        StateChanged += (_, _) =>
        {
            _root.Margin = WindowState == WindowState.Maximized ? new(7) : default;
            if (WindowState == WindowState.Minimized) _tick.Stop();
            else if (IsLoaded) { _tick.Start(); Tick(); }
        };
        PreviewKeyDown += Keys_;
        Loaded += async (_, _) =>
        {
            if (WindowState != WindowState.Minimized) _tick.Start();
            Tick();
            _ = Lamps();
            SelfUpdate.Watch(this);
            if (Breaker.On) Breaker.Run(this);
            if (Array.IndexOf(args, "--captura") is >= 0 and var k) await Capture(args[k + 1]);
        };
        Closing += async (_, e) =>
        {
            if (_closing || _pages.Values.OfType<FansPage>().FirstOrDefault() is not { SetupOperation: true } fans) return;
            e.Cancel = true;
            _closing = true;
            await fans.StopSetup();
            await Dispatcher.InvokeAsync(Close);
        };
        Closed += (_, _) => { _tick.Stop(); _pipe.Dispose(); _livePipe.Dispose(); };
        var size = Array.IndexOf(args, "--tamanho") is >= 0 and var z && z + 1 < args.Length && args[z + 1].Split('x') is [var sw, var sh] ? (W: double.Parse(sw), H: double.Parse(sh)) : default; // --tamanho 1093x566: um notebook com o Windows em 125 %
        if (args.Contains("--captura")) (WindowStartupLocation, Left, Top, ShowInTaskbar, ShowActivated, Width, Height) = (WindowStartupLocation.Manual, args.Contains("--roteiro") && Film.Cloud ? 0 : -9000, 0, false, false, args.Contains("--grande") ? 2560 : args.Contains("--largo") ? 1920 : args.Contains("--minimo") ? 750 : args.Contains("--estreito") ? 980 : 1280, args.Contains("--grande") ? 1390 : args.Contains("--largo") ? 1032 : args.Contains("--minimo") ? 500 : args.Contains("--estreito") ? 640 : 820);
        if (size.W > 0 && args.Contains("--captura")) (MinWidth, MinHeight, Width, Height) = (Math.Min(MinWidth, size.W), Math.Min(MinHeight, size.H), size.W, size.H);
    }

    // Montagem ------------------------------------------------------------------------------
    /// <summary>Monta tudo de novo. Também é assim que o tema troca: as cores dos desenhos são lidas na montagem.</summary>
    private void Build()
    {
        _pages.Clear(); _nav.Clear(); _page = null;
        _root = new() { Margin = _root.Margin };
        Content = _root;

        var mark = new Emblem(18) { Margin = new(16, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text("Lastro", 16, margin: new(0, 0, 20, 0)); name.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Height = 40, LastChildFill = false };
        Button Caption(string glyph, string n, Action a)
        {
            var b = Ui.Button(Ui.Icon(glyph, 10, "Ink"), a, n, "Bare");
            (b.Width, b.Height, b.Padding, b.VerticalAlignment) = (46, 34, new(0), VerticalAlignment.Top);
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            DockPanel.SetDock(b, Dock.Right);
            return b;
        }
        bar.Children.Add(Caption("\uE8BB", "Fechar", Close));
        bar.Children.Add(Caption("\uE922", "Maximizar ou restaurar", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        bar.Children.Add(Caption("\uE921", "Minimizar", () => WindowState = WindowState.Minimized));
        var captions = bar.Children.OfType<Button>().ToArray();
        bar.Children.Add(mark); bar.Children.Add(name);
        foreach (var (section, _) in Menu)
        {
            var r = new RadioButton { Content = section };
            r.SetResourceReference(StyleProperty, "Nav");
            AutomationProperties.SetName(r, section);
            WindowChrome.SetIsHitTestVisibleInChrome(r, true);
            r.Checked += (_, _) => { if (SectionOf(_at) != section) Go(_last.GetValueOrDefault(section) ?? Menu.First(s => s.Name == section).Pages[0]); };
            r.Click += (_, _) => { if (!Mode.Full && _deep) Go(_at); }; // já no assunto: o menu volta à tela simples
            _nav[section] = r;
            bar.Children.Add(r);
        }
        // Quem não sabe em que aba está o que procura escreve com as próprias palavras
        var hint = Ui.Text("Buscar", ink: "Ink2", margin: new(8, 0, 0, 0)); _search = Ui.Button(Ui.Across(Ui.Icon("\uE721", 13), hint), () => Finder.Open(this, _search!), "Buscar uma tela ou ajuste (Ctrl+K)", "Bare");
        (_search.Height, _search.Padding, _search.VerticalAlignment, _search.Margin) = (32, new(12, 0, 12, 0), VerticalAlignment.Center, new(0, 0, 10, 0)); WindowChrome.SetIsHitTestVisibleInChrome(_search, true); DockPanel.SetDock(_search, Dock.Right); bar.Children.Insert(3, _search);
        Action resized = () => { }; var (update, fitUpdate) = SelfUpdate.Chip(() => resized());
        (update.Height, update.Padding, update.VerticalAlignment, update.Margin) = (28, new(10, 0, 10, 0), VerticalAlignment.Center, new(0, 0, 8, 0)); WindowChrome.SetIsHitTestVisibleInChrome(update, true); DockPanel.SetDock(update, Dock.Right); bar.Children.Insert(3, update);
        // Janela estreita: a barra mede o que cabe e aperta um passo de cada vez, até nada sair da tela
        var steps = new (int Update, bool Hint, bool Name, double Pad, double Font, double Side, double Caption)[]
        {
            (2, true, true, 13, 13, 12, 46), (2, false, true, 13, 13, 12, 46), (2, false, true, 9, 12.5, 10, 46), (1, false, true, 9, 12.5, 10, 46), (1, false, true, 7, 12, 8, 46), (1, false, false, 7, 12, 8, 46), (1, false, false, 5, 11.5, 7, 46),
            (0, false, false, 7, 12, 8, 46), (0, false, false, 5, 11.5, 7, 42), (0, false, false, 3, 11, 6, 40), (0, false, false, 2, 11, 5, 34)
        };
        // A letra muda no filho, e o pai só percebe na próxima volta da tela: aqui a medida é agora
        static void Stale(DependencyObject o) { (o as UIElement)?.InvalidateMeasure(); for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Stale(VisualTreeHelper.GetChild(o, i)); }
        var fitting = false;
        _compact = () =>
        {
            var room = (ActualWidth - _root.Margin.Left - _root.Margin.Right) / Grow.Now;
            if (room <= 0 || fitting) return;
            fitting = true;
            foreach (var k in steps)
            {
                fitUpdate(k.Update);
                (hint.Visibility, name.Visibility) = (k.Hint ? Visibility.Visible : Visibility.Collapsed, k.Name ? Visibility.Visible : Visibility.Collapsed);
                foreach (var r in _nav.Values) (r.Padding, r.FontSize) = (new(k.Pad, 0, k.Pad, 0), k.Font);
                foreach (var c in captions) c.Width = k.Caption;
                (_search.Padding, update.Padding, _search.Margin) = (new(k.Side, 0, k.Side, 0), new(k.Side, 0, k.Side, 0), new(0, 0, k.Side / 2, 0));
                var sum = 0.0; foreach (UIElement e in bar.Children) { Stale(e); e.Measure(new(double.PositiveInfinity, 40)); sum += e.DesiredSize.Width; }
                if (sum <= room - 8) break;
            }
            fitting = false;
        };
        resized = () => _compact();
        _compact();

        _gauges = new(this);
        var all = Ui.Rows((0, bar), (1, Main())); all.SetResourceReference(LayoutTransformProperty, "Zoom");
        _root.Children.Add(all);
        _gauges.Show(_live, Cool);
        Shape();
        Go(_at, null, _deep);
    }
    /// <summary>A leitura mais nova, para telas que acabaram de abrir.</summary>
    public LiveReply? Fresh => _live;
    private bool _dark;
    /// <summary>O menu só mostra o que este PC tem. A busca continua achando tudo, e a tela explica o que falta.</summary>
    private void Shape()
    {
        var moved = false;
        void Hide(string name, bool gone) { if (_nav.TryGetValue(name, out var r) && (gone && r.IsChecked != true ? Visibility.Collapsed : Visibility.Visible) is var v && r.Visibility != v) (r.Visibility, moved) = (v, true); }
        Hide("Luzes", _dark);
        Hide("Ventoinhas", _live?.Portable == true && Cool is { Controls.Length: 0 } h && !h.Sensors.Any(s => s is { Kind: Core.Thermal.SensorKind.Rpm, Present: true }));
        if (moved) _compact();
    }
    /// <summary>Procura as luzes algumas vezes: logo que o PC liga, a placa pode demorar a responder. Quem já usou esta tela não a perde por uma leitura que falhou.</summary>
    private async Task Lamps()
    {
        if (Machine.Sample) { _dark = Machine.Laptop; Shape(); return; }
        if (LightBook.Load() is { Now: not null } or { Before: not null }) return;
        for (var i = 0; i < 3; i++) { if (await Task.Run(BoardLights.Read) is not null) return; if (i < 2) await Task.Delay(4000); }
        _dark = true; Shape();
    }
    private static string SectionOf(string page) => Menu.FirstOrDefault(s => s.Pages.Contains(page)).Name ?? "";
    /// <summary>Troca entre o modo simples e o completo. A janela é montada de novo.</summary>
    public void SetFull(bool full)
    {
        if (full == Mode.Full) return;
        if (!Mode.Set(full)) { Banner("Não deu para guardar o modo no seu perfil."); return; }
        _last.Clear(); _deep = false; Build();
    }
    /// <summary>No modo simples, a linha de baixo só aparece quando há algo errado com a gravação.</summary>
    private void Foot() { foreach (var e in _foot) e.Visibility = Mode.Full || _footLeft.Text.Length > 0 && !_footLeft.Text.StartsWith("Gravando", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed; }
    private DockPanel _head = new(); private UIElement[] _foot = [];
    private Action _compact = () => { };
    /// <summary>Janela grande, letra e gráfico maiores. Sem isso, num monitor de 32 polegadas a tela fica pequena num canto.</summary>
    public void Size()
    {
        if (ActualWidth <= 0 || !Grow.Fit(ActualWidth, ActualHeight)) return;
        if (WindowChrome.GetWindowChrome(this) is { } c) c.CaptionHeight = 40 * Grow.Now;
        _compact();
    }

    private Grid Main()
    {
        _periodText = Ui.Text("", margin: new(0, 0, 8, 0)); _periodText.VerticalAlignment = VerticalAlignment.Center; _periodText.TextAlignment = TextAlignment.Center; _periodText.MinWidth = 64;
        Button Arrow(string glyph, string n, Action a) { var b = Ui.Button(Ui.Icon(glyph, 10), a, n, "Bare"); (b.Width, b.Height, b.Padding) = (28, 26, new(0)); return b; }
        _next = Arrow("\uE76C", "Período seguinte", () => Shift(-1));
        Button open = null!;
        open = Ui.Button(Ui.Across(_periodText, Ui.Icon("\uE70D", 10)), () => Ui.Menu(open, Period.Names, _period.Label(DateTime.Now, _first), n => { if (n == Period.Names[^1]) Choose(open); else Set(Period.Of(n)); }), "Escolher o período", "Bare");
        (open.Height, open.Padding) = (26, new(8, 0, 8, 0));
        var box = new Border { BorderThickness = new(1), CornerRadius = new(4), Height = 28, Child = Ui.Across(Arrow("\uE76B", "Período anterior", () => Shift(1)), open, _next) };
        box.SetResourceReference(Border.BorderBrushProperty, "Edge");
        _compare = Ui.Button("Comparar", () => { _comparing = !_comparing; UserPrefs.Save(UserPrefs.Now with { Compare = _comparing }); Load(); }, "Mostrar o período anterior junto");
        _compare.Margin = new(8, 0, 0, 0);
        _state = Ui.Text("", 12.5, ink: "Ink2", margin: new(0, 0, 14, 0)); _state.VerticalAlignment = VerticalAlignment.Center;
        _holdText = Ui.Text("Pausar");
        _hold = Ui.Button(_holdText, () => { if (_held is null) Hold(false); else Resume(); }, "Pausar a tela. A gravação continua");
        (_hold.Margin, _hold.MinWidth) = (new(8, 0, 0, 0), 84);
        _periodBox = Ui.Across(_state, box, _compare, _hold);
        _tool = new() { Focusable = false, Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

        var head = _head = new DockPanel { Height = 44 }; Panel.SetZIndex(head, 1);
        _periodBox.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_periodBox, Dock.Right); DockPanel.SetDock(_tool, Dock.Right);
        (_subs.Parent as Panel)?.Children.Remove(_subs);
        _subs.Children.Clear();
        head.Children.Add(_tool); head.Children.Add(_periodBox); head.Children.Add(_subs);

        _bannerText = Ui.Text("", wrap: true);
        _banner = new() { Padding = new(12, 7, 12, 7), CornerRadius = new(4), Margin = new(0, 8, 0, 0), BorderThickness = new(1), Child = _bannerText, Visibility = Visibility.Collapsed };
        _banner.SetResourceReference(Border.BorderBrushProperty, "Warn");

        _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new(0, 0, -16, 0), Padding = new(0, 0, 16, 0) };
        _scroll.SizeChanged += (_, _) => Fit();

        (_footLeft, _footRight) = (Ui.Text("", 12, ink: "Ink2"), Ui.Text("", 12, ink: "Ink2"));
        DockPanel.SetDock(_footRight, Dock.Right);
        var foot = new DockPanel { Margin = new(0, 5, 0, 6) };
        _tray = Ui.Link("Abrir o ícone", () => { Program.Icon(); _tray!.Visibility = Visibility.Collapsed; });
        (_tray.Margin, _tray.VerticalAlignment, _tray.Padding) = (new(12, 0, 0, 0), VerticalAlignment.Center, new(0)); _footLeft.VerticalAlignment = VerticalAlignment.Center; _tray.Visibility = Visibility.Collapsed;
        foot.Children.Add(_footRight); foot.Children.Add(Ui.Across(_footLeft, _tray));

        var line = Ui.Rule();
        _gauges.Visibility = line.Visibility = Mode.Full ? Visibility.Visible : Visibility.Collapsed; // no simples, os números moram no Início
        var under = Ui.Rule(); _foot = [under, foot]; Foot();
        var g = Ui.Rows((0, _gauges), (0, line), (0, head), (0, SelfUpdate.Strip()), (0, _banner), (1, _scroll), (0, under), (0, foot));
        g.Margin = new(16, 0, 16, 0);
        var outer = new Grid();
        outer.SetResourceReference(Panel.BackgroundProperty, "Plot");
        outer.Children.Add(g);
        return outer;
    }
    /// <summary>As telas do assunto, ao lado do período. Com uma só, ela é o título.</summary>
    private void Subs(string page)
    {
        if (!Mode.Full)
        {
            _subs.Children.Clear();
            if (_deep)
            {
                var back = Ui.Button(Ui.Across(Ui.Icon("\uE72B", 12), Ui.Text("Voltar", margin: new(8, 0, 0, 0))), Shallow, "Voltar à tela simples (Esc)");
                (back.Margin, back.VerticalAlignment) = (new(0, 0, 14, 0), VerticalAlignment.Center); _subs.Children.Add(back);
            }
            // A aba já diz onde a pessoa está: o título só aparece na tela aberta por cima dela
            var inner = !_deep && Menu.FirstOrDefault(s => s.Pages.Contains(page)).Pages is { } l && l[0] != page;
            if (inner) { var first = Menu.First(s => s.Pages.Contains(page)); var back = Ui.Button(Ui.Across(Ui.Icon("\uE72B", 12), Ui.Text(first.Name, margin: new(8, 0, 0, 0))), () => Go(first.Pages[0]), $"Voltar a {first.Name} (Esc)"); back.VerticalAlignment = VerticalAlignment.Center; _subs.Children.Add(back); }
            if (_deep) { var t = Ui.Text(page, 18); t.VerticalAlignment = VerticalAlignment.Center; _subs.Children.Add(t); }
            // Sem botão de voltar, o período fica na altura da primeira frase da tela, sem ocupar uma linha
            var over = !_deep && !inner; _head.Margin = new(0, over ? 20 : 0, over ? 28 : 0, over ? -64 : 0);
            // Dentro da faixa, que é escura nos dois temas
            _head.Resources.Clear(); if (over) Theme.OnlyDark(_head.Resources);
            return;
        }
        if (SectionOf(page).Length == 0) { _subs.Children.Clear(); return; } // a configuração inicial não está em assunto nenhum
        var pages = Sections.First(s => s.Pages.Contains(page)).Pages;
        if (!_subs.Children.OfType<RadioButton>().Select(r => (string)r.Content).SequenceEqual(pages))
        {
            _subs.Children.Clear();
            foreach (var n in pages)
            {
                var r = new RadioButton { Content = n, GroupName = "tela" }; r.SetResourceReference(StyleProperty, "Sub");
                AutomationProperties.SetName(r, n);
                r.Checked += (_, _) => { if (_at != n) Go(n); };
                _subs.Children.Add(r);
            }
        }
        foreach (var r in _subs.Children.OfType<RadioButton>()) r.IsChecked = page.Equals(r.Content);
    }

    /// <summary>A página ocupa a janela. Só rola quando a janela é menor que o mínimo dela.</summary>
    public void Refit() { if (_page is not null) Fit(); }
    /// <summary>A tela é montada de novo na próxima visita, com as preferências novas.</summary>
    public void Reset(string name) { _pages.Remove(name); _pages.Remove(name + "+"); }
    /// <summary>Da tela completa para a simples do mesmo assunto, ou para a última visitada.</summary>
    private void Shallow() => Go(SectionOf(_at).Length > 0 ? _at : _from);
    private string _from = "Visão geral";
    private void Fit() { if (_page is { } p && _scroll.ActualHeight > 0) (_scroll.Padding, p.Height) = (new(0, 0, p.Rolls ? 0 : 16, 0), Math.Max(p.Least, _scroll.ActualHeight)); }

    // Navegação -------------------------------------------------------------------------------
    /// <param name="tab">Parte da tela a mostrar, quando ela tem partes.</param>
    /// <param name="deep">No modo simples, abre a tela completa. Uma parte só existe na completa, e tela fora do menu também.</param>
    public void Go(string name, string? tab = null, bool deep = false)
    {
        deep = !Mode.Full && name != SetupHome.Name_ && (deep || tab is not null || SectionOf(name).Length == 0);
        if (_at != name || deep != _deep) _page?.Leaving();
        if (Plain && SectionOf(_at).Length > 0) _from = _at;
        (_at, _deep) = (name, deep);
        if (name != "Rede" && _held is not null) { if (_heldBySelection) _sel = null; (_held, _heldBySelection) = (null, false); _loadedAt = long.MinValue / 2; } // só a tela Rede pausa
        var key = deep ? name + "+" : name;
        if (!_pages.TryGetValue(key, out var p)) _pages[key] = p = Page.Make(name, this, Plain);
        _page = p;
        var section = SectionOf(name);
        _last[section] = name;
        Subs(name);
        if (_nav.TryGetValue(section, out var here)) here.IsChecked = true; else foreach (var r in _nav.Values) r.IsChecked = false;
        _periodBox.Visibility = name is "Configurações" or "Peças" or "Drivers" or "Programas instalados" or "Otimizações" or "Aplicativos do Windows" or "Abrir com o Windows" or "Configuração inicial" or "Painel de jogos" or "Controle de videogame" or "Energia por programa" or "Bloquear internet" or "Luzes" || Plain && name is ("Visão geral" or "Ventoinhas") ? Visibility.Collapsed : Visibility.Visible;
        _compare.Visibility = !Plain && name is "Visão geral" or "Energia" or "Temperaturas" ? Visibility.Visible : Visibility.Collapsed; // só onde há comparação
        if (tab is not null) p.Tab(tab);
        var other = !ReferenceEquals(_scroll.Content, p); _scroll.Content = p;
        // Troca de tela: aparece em um instante, sem corte seco. Nada se desloca, para não atrasar quem já sabe onde clicar
        if (other && IsLoaded && Moving.On) _scroll.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(130)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        _scroll.ScrollToTop();
        Fit();
        // O que esta tela precisa e ainda não veio é pedido agora. Nada aparece vazio por falta de pedido
        if (_view is { } v && (p.Needs & ~v.Has & ~(Comparable(v.Period, v.Sel) ? Need.None : Need.Before)) == 0) Put(v); else if (_view is not null) Load();
        if (_live is { } l) p.Live(l);
        p.Calm(Cool);
        _tool.Content = p.Tool;
        _tool.Visibility = p.Tool is null ? Visibility.Collapsed : Visibility.Visible;
        if (p.WantsHeat) Tick();
    }

    private bool Comparable(Period p, (long, long)? sel) => _comparing && p.Kind is not ("Todo o histórico" or "Ao vivo" or Period.Stretch) && sel is null;

    /// <summary>Dois dias digitados. Fica junto do seletor, sem janela nova.</summary>
    private void Choose(UIElement at)
    {
        var (a0, b0) = _period.Range(DateTime.Now, _first);
        if (_period.Short) (a0, b0) = (a0.Date, a0.Date.AddDays(1));
        TextBox Day(DateTime d, string name) { var t = new TextBox { Width = 110, Text = d.ToString(Time.F("dd/MM/yyyy")) }; AutomationProperties.SetName(t, name); return t; }
        var (a, b) = (Day(a0, "Primeiro dia"), Day(b0.AddDays(-1) > DateTime.Today ? DateTime.Today : b0.AddDays(-1), "Último dia"));
        var wrong = Ui.Text("", 12, ink: "Crit", margin: new(0, 8, 0, 0));
        wrong.Visibility = Visibility.Collapsed;
        var pop = new System.Windows.Controls.Primitives.Popup { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true };
        void Apply()
        {
            string[] f = ["d/M/yyyy", "d/M/yy", "d/M"];
            var ok = DateTime.TryParseExact(a.Text.Trim(), f, Time.Pt, System.Globalization.DateTimeStyles.None, out var x) & DateTime.TryParseExact(b.Text.Trim(), f, Time.Pt, System.Globalization.DateTimeStyles.None, out var y);
            wrong.Text = !ok ? "Use dia/mês/ano, como 05/12/2026" : y < x ? "O último dia vem antes do primeiro" : x > DateTime.Today ? "Esse período ainda não chegou" : (y - x).Days > 3660 ? "Escolha até 10 anos" : "";
            wrong.Visibility = wrong.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (wrong.Text.Length > 0) return;
            pop.IsOpen = false;
            Set(Period.Days(x, y > DateTime.Today ? DateTime.Today : y));
        }
        var go = Ui.Button("Mostrar", Apply); go.SetResourceReference(StyleProperty, "Main"); go.VerticalAlignment = VerticalAlignment.Bottom; go.Margin = new(10, 0, 0, 0);
        var until = Ui.Stack(Ui.Text("Até", 12, true, "Ink2", new(0, 0, 0, 4)), b); until.Margin = new(10, 0, 0, 0);
        var box = new Border { Padding = new(14), CornerRadius = new(6), BorderThickness = new(1), Child = Ui.Stack(Ui.Across(Ui.Stack(Ui.Text("De", 12, true, "Ink2", new(0, 0, 0, 4)), a), until, go), wrong) };
        box.SetResourceReference(Border.BackgroundProperty, "Plot"); box.SetResourceReference(Border.BorderBrushProperty, "Ctl");
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Apply(); } else if (e.Key == Key.Escape) { e.Handled = true; pop.IsOpen = false; at.Focus(); } };
        pop.Child = box;
        pop.Opened += (_, _) => { a.Focus(); a.SelectAll(); };
        pop.IsOpen = true;
    }

    /// <param name="whole">Período a que "Ver tudo" volta, quando este é um trecho ampliado.</param>
    public void Set(Period p, (long, long)? sel = null, Period? whole = null) { (_period, _sel, _whole, _held, _heldBySelection) = (p, sel, whole, null, false); Load(); }
    public void Select((long, long)? s)
    {
        _sel = s;
        // Numa janela que anda, o trecho sairia do lugar: ela para até a escolha ser desfeita
        if (s is not null && _held is null && _period is { Rolling: true, Back: 0 } && _at == "Rede") { Hold(true); return; }
        if (s is null && _heldBySelection) (_held, _heldBySelection) = (null, false);
        Load();
    }
    private void Hold(bool bySelection)
    {
        // A janela para exatamente onde está na tela
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _held = _view is { } v && v.Period == _period && _period.Rolling ? Math.Min(now, v.S.StepS > 2 ? v.To - 1 : v.To + 1999) : now;
        _heldBySelection = bySelection;
        Load();
    }
    public void Resume() { (_held, _heldBySelection, _sel) = (null, false, null); Load(); }
    /// <summary>O trecho escolhido vira o período inteiro, com mais detalhe. Pelo menos 1 minuto.</summary>
    public void Zoom()
    {
        if (_sel is not { } s) return;
        var whole = _whole ?? _period;
        var extra = Math.Max(0, 60_000 - (s.To - s.From)) / 2;
        static DateTime Second(long utc) => new(Time.Local(utc).Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
        Set(Period.Between(Second(s.From - extra), Second(s.To + extra + 999)), null, whole);
    }
    public void Whole() { if (_whole is { } p) Set(p); }
    public void ShowDay(long utc) => Set(new("Hoje", (int)(DateTime.Today - Time.Local(utc).Date).TotalDays));
    private void Shift(int d) { if (_period.Back + d >= 0 && _period.Kind != "Todo o histórico") Set(_period with { Back = _period.Back + d }, null, _whole); }
    public void Retheme() { Theme.Apply(); Build(); }
    public void RefreshTemperatures()
    {
        foreach (var name in new[] { "Visão geral", "Atividade", "Sessões", "Hardware", "Temperaturas", "Armazenamento", "Saúde do sistema", "Relatórios" })
            Reset(name);
        if (_pages.Values.OfType<FansPage>().FirstOrDefault() is { } fans) fans.RefreshUnits();
    }
    public long? TakeIncident() { var i = _openIncident; _openIncident = null; return i; }
    public void OpenIncident(long id) { _openIncident = id; Go("Saúde do sistema"); }

    private void Keys_(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && e.Key is >= Key.D1 and <= Key.D9 && e.Key - Key.D1 < Menu.Length) { var r = _nav[Menu[e.Key - Key.D1].Name]; if (r.IsChecked == true && _deep) Go(_at); r.IsChecked = true; e.Handled = true; }
        else if (ctrl && e.Key == Key.Tab) { var pages = Mode.Full ? Sections.First(x => x.Pages.Contains(_at)).Pages : [.. Short.Select(s => s.Pages[0])]; if (!pages.Contains(_at)) { Shallow(); e.Handled = true; return; } Go(pages[(Array.IndexOf(pages, _at) + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? pages.Length - 1 : 1)) % pages.Length]); e.Handled = true; }
        else if (e.Key == Key.Escape && Keyboard.FocusedElement is not TimeChart { Marking: true })
        {
            if (_sel is not null) Select(null); else if (_whole is not null) Whole(); else if (_page?.Back() != true) { if (Mode.Full) return; if (_deep) Shallow(); else if (Menu.FirstOrDefault(s => s.Pages.Contains(_at)).Pages is { } l && l[0] != _at) Go(l[0]); else return; }
            e.Handled = true;
        }
        else if (e.Key == Key.PageUp && ctrl) { Shift(1); e.Handled = true; }
        else if (e.Key == Key.PageDown && ctrl) { Shift(-1); e.Handled = true; }
        else if (ctrl && e.Key is Key.K or Key.F && ctrl) { Finder.Open(this, _search!); e.Handled = true; }
        else if (e.Key == Key.F5) { Load(); e.Handled = true; }
    }

    // Dados ---------------------------------------------------------------------------------
    public async Task<bool> Ask(Func<PipeClient, Task> f)
    {
        try { await f(_pipe); Banner(null); return true; }
        catch (ServiceError e) { Banner("O gravador respondeu: " + e.Message); }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Banner(_view is null && Environment.TickCount64 < 180_000 ? "O Lastro está ligando junto com o Windows. Os dados aparecem aqui em alguns segundos." : _view is null ? "O gravador não está respondendo. Esta tela volta sozinha quando ele responder." : "O gravador não está respondendo. O que já estava na tela continua aqui.");
        }
        return false;
    }
    private void Banner(string? s) { _bannerText.Text = s ?? ""; _banner.Visibility = s is null ? Visibility.Collapsed : Visibility.Visible; }

    /// <summary>Outra janela tapa a do Lastro inteira, como um jogo em tela cheia: desenhar para ninguém só gasta. Volta a andar em até meio segundo, ou na hora em que é ativada.</summary>
    private bool Covered()
    {
        if (IsActive || Left < -5000 || new System.Windows.Interop.WindowInteropHelper(this).Handle is var me && (me == 0 || !GetWindowRect(me, out var r))) return false;
        if (DwmGetWindowAttribute(me, 14, out var cloaked, 4) == 0 && cloaked != 0) return true; // em outra área de trabalho
        for (var i = 0; i < 49; i++)
        {
            var at = WindowFromPoint(new() { X = r.L + (r.R - r.L) * (2 * (i % 7) + 1) / 14, Y = r.T + (r.B - r.T) * (2 * (i / 7) + 1) / 14 });
            // Fora dos monitores não há janela. Janela translúcida, como um overlay, deixa ver o que está atrás
            if (at != 0 && (GetAncestor(at, 2) is var top && top == me || (GetWindowLongPtrW(top, -20) & 0x80000) != 0)) return false;
        }
        return true;
    }
    private struct Spot { public int X, Y; }
    private struct Box { public int L, T, R, B; }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint WindowFromPoint(Spot p);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint GetAncestor(nint h, int kind);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint GetWindowLongPtrW(nint h, int index);
    [System.Runtime.InteropServices.DllImport("user32")] [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] private static extern bool GetWindowRect(nint h, out Box r);
    [System.Runtime.InteropServices.DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint h, int what, out int value, int size);

    private async void Tick()
    {
        if (_ticking || WindowState == WindowState.Minimized) return;
        // Tapada, só confere se já voltou a aparecer, mais depressa que a leitura normal
        var covered = Covered(); Moving.Cover(covered); _tick.Interval = TimeSpan.FromMilliseconds(covered || _live is null && _view is null ? 500 : 2000);
        if (covered) return;
        _ticking = true;
        try
        {
            if (!await Ask(async _ => _live = await _livePipe.AskAsync<LiveReply>(Op.Live, _page?.WantsCores == true ? true : null))) { _live = null; Cool = null; _gauges.Show(null, null); _page?.Live(null); if (_page?.WantsHeat == true) _page.Heat(null); return; }
            if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _live!.UtcMs > 8000) _live = null; // leitura velha não é o agora
            // Régua de agora: a mesma leitura serve à tela aberta. Sem tela térmica, de 6 em 6 s e sem apressar o gravador
            if (_page?.WantsHeat != true && Environment.TickCount64 - _coolAt >= 6000)
            {
                _coolAt = Environment.TickCount64;
                ThermalLive? cool = null;
                await Ask(async _ => cool = await _livePipe.AskAsync<ThermalLive>(Op.ThermalLive, false));
                Cool = cool; Shape(); _page?.Calm(cool);
            }
            _gauges.Show(_live, Cool);
            if (!Mode.Full && _live is { } fresh)
            {
                // Primeira leitura, ou volta de uma pausa: o começo dos gráficos vem do histórico
                if (!Trails.Fresh(fresh.UtcMs)) await Ask(_ => Trails.Seed(_livePipe, Cool));
                Trails.Add(fresh); if (Cool is { } c) Trails.Add(c);
            }
            if (_held is not null) return; // pausada: a tela não anda, e o serviço continua gravando
            _page?.Live(_live);
            if (_page is { WantsNet: true } asks) { NetNowReply? now = null; if (await Ask(async _ => now = await _livePipe.AskAsync<NetNowReply>(Op.NetNow)) && _held is null) asks.Net(now); }
            if (_page is { WantsHeat: true } hot)
            {
                ThermalLive? heat = null;
                await Ask(async _ => heat = await _livePipe.AskAsync<ThermalLive>(Op.ThermalLive));
                Cool = heat; Shape(); _coolAt = Environment.TickCount64; _gauges.Show(_live, heat);
                if (!Mode.Full && heat is not null) Trails.Add(heat);
                if (hot == _page) hot.Heat(heat);
            }
            // Num período longo, um ponto novo demora: reler a cada 15 s só gastaria. Período que já acabou não muda
            var every = _period is { Rolling: true, Back: 0 } && _sel is null ? Math.Clamp((_view?.S.StepS ?? 2) * 1000, 2000, 30_000) : Math.Clamp((_view?.S.StepS ?? 0) * 100, 15_000, 120_000);
            // Pelo fim do período agora, e não pelo da última leitura: minimizada ou suspensa, ela fica velha e tem de ser refeita
            var over = _view is { } v && v.Period == _period && new DateTimeOffset(_period.Range(DateTime.Now, _first).To).ToUnixTimeMilliseconds() < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 300_000;
            if (Environment.TickCount64 - _loadedAt >= every && !over) Load();
        }
        finally { _ticking = false; }
    }

    /// <param name="rawSince">O detalhe abaixo de 1 min só existe daqui em diante.</param>
    private static async Task<SeriesReply> Curve(PipeClient p, long from, long to, long rawSince = 0)
    {
        var step = Period.Step((to - from) / 1000.0);
        if (step < 60 && from < rawSince) (step, from) = (60, from / 60_000 * 60_000);
        return await p.SeriesAsync(new(from, step, (int)Math.Clamp((to - from + step * 1000L - 1) / (step * 1000L), 1, 8000)));
    }
    public static Task<SeriesReply> CurveOf(PipeClient p, long from, long to) => Curve(p, from, to);

    public async void Load()
    {
        var seq = ++_seq;
        _loadedAt = Environment.TickCount64;
        var (period, sel, need, held, zoomed) = (_period, _sel, _page?.Needs ?? Need.All, _held, _whole is not null);
        View? v = null;
        var ok = await Ask(async p =>
        {
            var hello = await p.AskAsync<HelloReply>(Op.Hello);
            _first = Time.Local(hello.FirstUtcMs);
            var now = held ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var (a, b) = period.Range(Time.Local(now), _first);
            long from = Time.Utc(a), to = Math.Min(Time.Utc(b), now);
            if (to - from < 600_000 && !period.Short) to = from + 600_000; // logo depois da meia-noite
            var s = await Curve(p, from, to, hello.RawSinceUtcMs);
            from = s.FromUtcMs;
            to = from + (long)s.N * s.StepS * 1000;
            var q = new RangeRequest(sel?.From ?? from, sel?.To ?? Math.Min(to, now));
            v = new()
            {
                From = from, To = to, Period = period, Name = period.Label(DateTime.Now, _first), Sel = sel, S = s,
                Collecting = hello.CollectingSinceUtcMs, Has = need,
                Sum = await p.AskAsync<SummaryReply>(Op.Summary, q), Status = await p.AskAsync<StatusReply>(Op.Status),
                Apps = need.HasFlag(Need.Apps) ? await p.AskAsync<AppRow[]>(Op.Apps, q) : [], Events = need.HasFlag(Need.Events) ? await p.AskAsync<EventRow[]>(Op.Events, q) : [],
                Net = need.HasFlag(Need.Net) ? await p.AskAsync<NetAppsReply>(Op.NetApps, q) : null, Held = held, Zoomed = zoomed,
                Changes = need.HasFlag(Need.Changes) ? await p.AskAsync<ChangeRow[]>(Op.Changes, q) : [],
            };
            if (!need.HasFlag(Need.Before) || !Comparable(period, sel)) return;
            var old = Time.Utc((period with { Back = period.Back + 1 }).Range(DateTime.Now, _first).From);
            v.Before = await p.SeriesAsync(new(old, s.StepS, s.N));
            v.BeforeSum = await p.AskAsync<SummaryReply>(Op.Summary, new RangeRequest(old, old + (q.ToUtcMs - from)));
        });
        if (!ok || seq != _seq || v is null) return;
        v.Trim();
        _view = v;
        if (_page is { } p && (p.Needs & ~v.Has) != 0) { Load(); return; } // trocou de tela no meio do pedido
        Put(v);
    }

    private void Put(View v)
    {
        _periodText.Text = v.Name;
        _next.IsEnabled = v.Period.Back > 0;
        // O botão aparece onde há o que pausar: a tela Rede, num período que chega até agora
        var moving = _at == "Rede" && !Plain && v.Period.Back == 0 && v.Period.Kind != Period.Stretch && (v.Held is not null || v.To >= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 180_000);
        _hold.Visibility = _state.Visibility = moving ? Visibility.Visible : Visibility.Collapsed;
        _holdText.Text = v.Held is null ? "Pausar" : "Ao vivo";
        _state.Text = v.Held is { } h ? $"Pausado às {Time.Local(h):HH:mm:ss}" : "Ao vivo";
        _state.SetResourceReference(TextBlock.ForegroundProperty, v.Held is null ? "Acc" : "Warn");
        _hold.SetResourceReference(BackgroundProperty, v.Held is null ? "Plot" : "Sel");
        _hold.ToolTip = v.Held is null ? "Pausar a tela. A gravação continua" : "Voltar a acompanhar. Nada foi perdido";
        AutomationProperties.SetName(_hold, (string)_hold.ToolTip);
        AutomationProperties.SetItemStatus(_compare, _comparing ? "Ligado" : "Desligado");
        _compare.IsEnabled = v.Period.Kind is not ("Todo o histórico" or "Ao vivo" or Period.Stretch) && v.Sel is null;
        _compare.SetResourceReference(BackgroundProperty, _comparing ? "Sel" : "Plot");
        _page?.Show(v);
        _footLeft.Text = v.Status.Paused ? "Coleta pausada" : v.Status.Sources.FirstOrDefault(s => !s.Ok && !s.Detail.StartsWith("Desligada", StringComparison.Ordinal)) is { } bad ? bad.Name == "Uso" ? "Ícone da bandeja fechado: o uso não está sendo medido" : $"{bad.Name}: parado" : "Gravando a cada 2 s";
        _tray!.Visibility = _footLeft.Text.StartsWith("Ícone", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed; Foot();
        _footRight.Visibility = Plain ? Visibility.Collapsed : Visibility.Visible;
        _footRight.Text = (v.Sel is { } s ? $"{v.Clock(s.From)} a {v.Clock(s.To)}" : v.Name) + (v.Empty ? " · sem medidas" : $" · {v.Since}cobertura {Time.N((_page?.Cover(v) ?? v.Sum.Coverage) * 100)} %");
    }

    private async Task CaptureNetwork(Func<string, int, Task> shot)
    {
        Go("Rede");
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--parado") is > 0 and var k) { Set(Period.Of(Environment.GetCommandLineArgs()[k + 1])); await Task.Delay(100_000); return; } // para medir o custo da tela aberta
        foreach (var (file, name) in new[] { ("hoje", "Hoje"), ("5min", "Últimos 5 minutos"), ("15min", "Ao vivo"), ("1h", "Última hora"), ("24h", "Últimas 24 horas"), ("ontem", "Ontem"), ("30d", "Últimos 30 dias"), ("ano", "Este ano") }) { Set(Period.Of(name)); await shot("rede-" + file, 5000); }
        Set(new("Última hora")); await Task.Delay(1500);
        Select((_view!.To - 25 * 60_000, _view.To - 18 * 60_000)); await shot("rede-trecho", 1500);
        if (_page is NetworkPage n) { n.Pick(0); await shot("rede-trecho-app", 1500); }
        Zoom(); await shot("rede-ampliado", 1500);
        Whole(); await shot("rede-volta", 1500);
        (_page as NetworkPage)?.Pick(-1); (_page as NetworkPage)?.Find("rom"); await shot("rede-busca", 1500);
        (_page as NetworkPage)?.Find("");
        Hold(false); await shot("rede-pausada", 2500);
        Resume(); await Task.Delay(1500);
        // Escolha de trecho só pelo teclado, atravessando duas atualizações da tela
        if (Chart(_page!) is { } c)
        {
            async Task Press(Key k, int times = 1) { for (var i = 0; i < times; i++) c.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(c)!, 0, k) { RoutedEvent = Keyboard.KeyDownEvent }); await Task.Delay(50); }
            await Press(Key.Right, 10); await Press(Key.Enter); await Press(Key.Right, 60); await Task.Delay(11_000); await Press(Key.Enter); await shot("rede-teclado", 1500);
            Resume();
        }
        static TimeChart? Chart(DependencyObject o)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (VisualTreeHelper.GetChild(o, i) is var x && (x as TimeChart ?? Chart(x)) is { } g) return g;
            return null;
        }
        _page!.Tab("Maiores trechos"); await shot("rede-trechos", 1500);
        Go("Configurações", "Gravação"); await shot("rede-ajuste", 1500);
    }

    /// <summary>Todas as telas térmicas, com a placa simulada. Os perfis daqui existem só no banco de teste.</summary>
    private async Task CaptureHeat(Func<string, int, Task> shot)
    {
        var import = Environment.GetCommandLineArgs() is var all && Array.IndexOf(all, "--importar") is > 0 and var k ? all[k + 1] : null;
        Set(Period.Of("Última hora"));
        Go("Temperaturas"); await shot("t1-temperaturas", 6000);
        ((HeatPage)_page!).With("Potência"); await shot("t2-com-potencia", 3000);
        ((HeatPage)_page!).With("Ventoinhas"); await shot("t3-com-ventoinhas", 3000); ((HeatPage)_page!).With("Nada");
        Go("Temperaturas", "Alertas"); await shot("t4-alertas", 2500);
        Go("Temperaturas", "Acontecimentos"); await shot("t5-acontecimentos", 2000);
        Go("Ventoinhas", "Ventoinhas"); await Task.Delay(4000);
        var fans = (FansPage)_page!; var editor = fans.Edit;
        editor.Take(Draft.Blank(), null, "user"); await shot("v1-inicio", 1500);
        fans.Tab("Calibração"); await shot("v0-assistente", 1500);
        fans.Tab("Histórico"); await shot("v2-historico", 2500); fans.Tab("Ventoinhas");
        editor.Template(Lastro.Core.Thermal.StarterKind.Balanced); await shot("v2-modelo", 1500); editor.ScrollTo(double.MaxValue); await shot("v2-curvas", 1000); editor.ScrollTo(0);
        var inv = await _pipe.AskAsync<Lastro.Core.Thermal.Inventory>(Op.ThermalInventory);
        if (inv.Controls.Count > 1 && inv.Sensors.FirstOrDefault(s => s.Kind == Lastro.Core.Thermal.SensorKind.Temperature) is { } t)
        {
            editor.Take(new("captura", "Silencioso",
            [
                new Lastro.Core.Thermal.GraphCurve("g", "Processador", t.Key, [new(35, 25), new(50, 35), new(65, 60), new(80, 100)], new()), new Lastro.Core.Thermal.TriggerCurve("t", "Gabinete", t.Key, 45, 65, 30, 70), new Lastro.Core.Thermal.AutoCurve("a", "Automática", t.Key, 50, 70, 30, 100),
                new Lastro.Core.Thermal.MixCurve("m", "A maior das duas", ["g", "t"], Lastro.Core.Thermal.MixOp.Max), new Lastro.Core.Thermal.MixSensor("s", "Mais quente", [t.Key], Lastro.Core.Thermal.MixOp.Max),
            ], [new(inv.Controls[0].Key, Lastro.Core.Thermal.ChannelMode.Curve, "g"), new(inv.Controls[1].Key, Lastro.Core.Thermal.ChannelMode.Curve, "m", AllowZero: true, StopPct: 15)]), null, "user");
            editor.Pick("@" + inv.Controls[1].Key); await shot("v3-ventoinha-curva", 1500);
            foreach (var (id, n) in new[] { ("g", "v4-grafico"), ("t", "v5-gatilho"), ("a", "v6-automatica"), ("m", "v7-combina"), ("s", "v8-sensor") }) { editor.Pick(id); await shot(n, 1200); }
        }
        // Só na placa de mentira: ativa um perfil para conferir a tela com o Lastro no comando
        if (fans.Now is { Simulated: true, Control: null } && editor.Plain is { } plain)
        {
            var saved = await _pipe.AskAsync<ProfileCheck>(Op.ProfileSave, new ProfileSave(plain.ToJson(), "user"));
            if (saved.Revision is { } made && await _pipe.AskAsync<bool>(Op.ProfileActivate, new RevisionRequest(made)))
            {
                editor.Pick(null); fans.Tab("Histórico"); fans.Tab("Ventoinhas"); await shot("v11-comandando", 9000);
                editor.Pick("@" + inv.Controls[1].Key); await shot("v13-detalhe-comandando", 1500); editor.Pick(null);
                Go("Visão geral"); await shot("v12-painel-comandando", 2500); Go("Ventoinhas");
                await _pipe.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(null));
            }
        }
        fans.Tab("Perfis"); if (Find<Table>(fans, x => x.IsVisible && x.HasItems) is { } saves) saves.SelectedIndex = 0; await shot("v9-perfis", 2000);
        if (import is not null) { fans.Import(import); await shot("v10-importar", 2000);
            if (inv.Controls.Count > 0 && System.IO.File.ReadAllBytes(import) is var raw && Encoding.UTF8.GetString(raw).Contains("\"FanControl\"")) { editor.Take(Lastro.Core.Thermal.CurveImport.Read(raw, inv).Profile, null, "import"); fans.Tab("Ventoinhas"); await shot("v14-importado", 1500); editor.ScrollTo(double.MaxValue); await shot("v15-importado-curvas", 1000); } }
        Go("Configurações", "Espaço térmico"); await shot("c1-espaco", 3500);
        Go("Configurações", "Avisos"); await shot("c2-avisos", 1500);
    }

    private static T? Find<T>(DependencyObject o, Func<T, bool> ok) where T : class
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            if (VisualTreeHelper.GetChild(o, i) is var c && (c is T t && ok(t) ? t : Find(c, ok)) is { } g) return g;
        return null;
    }

    /// <summary>Telas das fases 3 a 6, para conferência.</summary>
    private async Task CaptureNew(Func<string, int, Task> shot)
    {
        Go("Visão geral"); await shot("n1-visao-aviso", 2500);
        Go("Partidas"); await shot("n2-jogos-partidas", 2000);
        Go("Partidas", "Medições"); await shot("n3-medicoes", 2000);
        if (Find<DataGrid>(_page!, g => g.HasItems) is { } g) g.SelectedIndex = 0;
        await shot("n4-medicao-escolhida", 1500);
        if (_page is SessionsPage sp) { sp.CompareWithNext(); await shot("n5-medicao-comparada", 1500); }
        Go("Rede", "Destinos"); await shot("n6-rede-destinos", 2500);
        if (Find<DataGrid>(_page!, g => g.HasItems) is { } d) d.SelectedIndex = 1;
        await shot("n7-destino-escolhido", 1000);
        Go("Saúde do sistema", "Todos os eventos"); await Task.Delay(1500);
        if (Find<DataGrid>(_page!, g => g.Items.Count > 1) is { } e) e.SelectedIndex = 1;
        await shot("n8-saude-instante", 2500);
        Go("Configurações", "Números no jogo"); await shot("n9-config-overlay", 1500);
        Go("Configurações", "Gravação"); await shot("n10-config-gravacao", 2000);
    }

    // Capturas para conferência, com a janela fora da tela
    private async Task Capture(string dir)
    {
        Directory.CreateDirectory(dir);
        async Task Shot(string n, int wait = 1500)
        {
            await Task.Delay(wait);
            UpdateLayout();
            if (Environment.GetCommandLineArgs().Contains("--auditar"))
            {
                // Só no modo de captura de desenvolvimento. Nunca grava nomes, textos ou valores.
                var rows = new List<string>();
                void Audit(DependencyObject element)
                {
                    if (element is UIElement { IsVisible: false }) return;
                    if (element is FrameworkElement { Focusable: true, IsEnabled: true } e &&
                        KeyboardNavigation.GetIsTabStop(e))
                    {
                        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(e);
                        var status = peer is null ? "sem-peer" : string.IsNullOrWhiteSpace(peer.GetName()) ? "sem-nome" : "ok";
                        if (e is Heat or Lanes)
                        {
                            string Read(Key key)
                            {
                                var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(e)!, 0, key)
                                    { RoutedEvent = Keyboard.KeyDownEvent };
                                e.RaiseEvent(press);
                                return press.Handled ? AutomationProperties.GetItemStatus(e) : "";
                            }
                            var first = Read(Key.Right);
                            var next = Read(e is Heat ? Key.Down : Key.Right);
                            if (first.Length == 0 || next.Length == 0 || first == next) status = "verificar-teclado";
                            Read(e is Heat ? Key.Up : Key.Left);
                            Read(Key.Left);
                        }
                        var p = e.TranslatePoint(default, _root);
                        rows.Add($"{n};{e.GetType().Name};{p.X:F0};{p.Y:F0};{status}");
                    }
                    for (int j = 0; j < VisualTreeHelper.GetChildrenCount(element); j++)
                        Audit(VisualTreeHelper.GetChild(element, j));
                }
                Audit(_root);
                File.WriteAllLines(Path.Combine(dir, n + ".csv"), rows);
            }
            if (Environment.GetCommandLineArgs().Contains("--fim") && Find<ScrollViewer>(_page!, x => x.ScrollableHeight > 0) is { } end) { end.ScrollToEnd(); await Task.Delay(400); }
            // --filme 90,80: noventa quadros, um a cada 80 ms, para as animações da página do projeto
            if (Environment.GetCommandLineArgs() is var film && Array.IndexOf(film, "--filme") is > 0 and var at && at + 1 < film.Length && film[at + 1].Split(',') is [var many, var every])
            {
                Directory.CreateDirectory(Path.Combine(dir, n)); var begin = Environment.TickCount64;
                for (var i = 0; i < int.Parse(many); i++) { await Picture(Path.Combine(dir, n, $"{i:000}.png")); await Task.Delay((int)Math.Max(1, begin + (i + 1L) * int.Parse(every) - Environment.TickCount64)); }
                File.WriteAllText(Path.Combine(dir, n, "ms.txt"), ((Environment.TickCount64 - begin) / int.Parse(many)).ToString());
                return;
            }
            Cuts(n); await Picture(Path.Combine(dir, n + ".png"));
        }
        // O que não coube e ficou escondido sem rolagem. Texto com reticências na largura é de propósito
        void Cuts(string n)
        {
            var l = new List<string>();
            void Walk(DependencyObject o)
            {
                if (o is UIElement { IsVisible: false }) return;
                if (o is FrameworkElement e && e is not (ScrollContentPresenter or Spark or TimeChart or System.Windows.Controls.Primitives.RepeatButton) && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(e) is { } clip && e.RenderSize.Height - clip.Bounds.Height > 3)
                    l.Add($"{n};{e.GetType().Name};{(e as TextBlock)?.Text.Split('\n')[0]};-{e.RenderSize.Height - clip.Bounds.Height:F0}");
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Walk(VisualTreeHelper.GetChild(o, i));
            }
            Walk(_root); if (l.Count > 0) File.AppendAllLines(Path.Combine(dir, "cortes.txt"), l.Distinct());
        }
        async Task Picture(string file, FrameworkElement? part = null)
        {
            FrameworkElement _root = part ?? this._root; var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)_root.ActualWidth, (int)_root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) { dc.DrawRectangle((Brush)Application.Current.Resources["Back"], null, new(0, 0, bmp.Width, bmp.Height)); dc.DrawRectangle(new VisualBrush(_root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, bmp.Width, bmp.Height), Stretch = Stretch.None }, null, new(0, 0, bmp.Width, bmp.Height)); if (part is null) Film.Draw(dc, _root); }
            bmp.Render(v);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            await using var f = File.Create(file);
            png.Save(f);
        }
        await Task.Delay(2500);
        if (Environment.GetCommandLineArgs().Contains("--rede")) { await CaptureNetwork(Shot); Close(); return; }
        if (Environment.GetCommandLineArgs().Contains("--termica")) { await CaptureHeat(Shot); Close(); return; }
        if (Environment.GetCommandLineArgs().Contains("--novas")) { await CaptureNew(Shot); Close(); return; }
        // --so "Ventoinhas,Rede": uma parte das telas, para conferir depressa
        var only = Environment.GetCommandLineArgs() is var given && Array.IndexOf(given, "--so") is > 0 and var o && o + 1 < given.Length ? given[o + 1].Split(',') : null;
        if (given!.Contains("--roteiro")) { await Film.Run(this, _root, f => Picture(f), dir, only); Close(); return; }
        if (!Mode.Full)
        {
            if (Array.IndexOf(given!, "--parado") is > 0 and var still && still + 1 < given!.Length) { Go(given[still + 1]); await Task.Delay(75_000); Close(); return; } // para medir o custo da tela aberta
            if (given!.Contains("--procurar")) { await Updates.LookForDrivers(); await Updates.Look(); }
            foreach (var (s, i) in Short.Select((s, i) => (s, i))) if (only is null || only.Contains(s.Name)) { Go(s.Pages[0]); await Shot($"s{i + 1}-{s.Name.ToLowerInvariant()}", s.Pages[0] is "Ventoinhas" or "Temperaturas" ? 6000 : 2500); }
            if (only?.Contains("Drivers") == true)
            {
                void Press(string t) => Find<Button>(_page!, b => b.IsVisible && b.IsEnabled && (b.Content as string == t || b.Content as string == Lang.Show(t)))?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Go("Drivers"); await Task.Delay(1500); Press("Procurar versões novas"); await Shot("s19-drivers-1-procurando", 900); await Task.Delay(2500); Press("Atualizar todos"); await Shot("s19-drivers-2-pergunta", 500);
                Press("Instalar agora"); await Shot("s19-drivers-3-instalando", 3600); await Shot("s19-drivers-4-pronto", 9000);
            }
            if (only?.Contains("Programas") == true)
            {
                void Press(string t) => Find<Button>(_page!, b => b.IsVisible && b.IsEnabled && (b.Content as string == t || b.Content as string == Lang.Show(t)))?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Go("Programas instalados"); await Task.Delay(1200); Press("Procurar versões novas"); await Shot("s12-programas-1-procurando", 500); await Task.Delay(1500); await Shot("s12-programas-2-lista", 500); Press("Desinstalar"); await Shot("s12-programas-2b-desinstalar", 600); Press("Desinstalar agora"); await Shot("s12-programas-2c-saindo", 500); await Shot("s12-programas-2d-saiu", 2500); Press("Atualizar todos"); await Shot("s12-programas-3-pergunta", 500);
                Press("Atualizar agora"); await Shot("s12-programas-4-instalando", 800); await Shot("s12-programas-5-pronto", 8000);
            }
            if (only?.Contains("Otimizar") == true)
            {
                void Press(string t) => Find<Button>(_page!, b => b.IsVisible && b.IsEnabled && (b.Content as string == t || b.Content as string == Lang.Show(t)))?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Go("Otimizações"); await Shot("s20-otimizar-1", 900); if (Find<ScrollViewer>(_page!, v => v.ScrollableHeight > 0) is { } half) { half.ScrollToEnd(); await Shot("s20-otimizar-1b", 400); half.ScrollToTop(); } Find<Button>(_page!, b => AutomationProperties.GetName(b) == "Escolher um por um")?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(400);
                if (Find<ScrollViewer>(_page!, v => v.ScrollableHeight > 0) is { } each) { foreach (var k in new[] { 1, 2, 3 }) { each.ScrollToVerticalOffset(k * each.ViewportHeight * .85); await Shot($"s20-otimizar-1c-{k}", 300); } each.ScrollToTop(); }
                Press("Otimizar o PC"); await Shot("s20-otimizar-2-pergunta", 700); Press("Otimizar agora"); await Shot("s20-otimizar-3-andamento", 350); await Shot("s20-otimizar-4-pronto", 1500);
                Press("Desfazer tudo"); await Task.Delay(400); Press("Desfazer agora"); await Shot("s20-otimizar-5-desfeito", 1800);
                Go("Aplicativos do Windows"); await Task.Delay(900); foreach (var k in new[] { 1, 3 }) { var c = new List<CheckBox>(); void Walk(DependencyObject o) { if (o is CheckBox x) c.Add(x); for (var n = 0; n < VisualTreeHelper.GetChildrenCount(o); n++) Walk(VisualTreeHelper.GetChild(o, n)); } Walk(_page!); if (c.Count > k) { c[k].IsChecked = true; c[k].RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); } }
                await Shot("s21-aplicativos-1", 500); Press("Remover os marcados"); await Shot("s21-aplicativos-2-pergunta", 500); Press("Remover agora"); await Shot("s21-aplicativos-3-pronto", 2500);
                Go("Abrir com o Windows"); await Shot("s22-inicio", 1500); SetupHome.Again(this); for (var k = 1; k < 6; k++) { await Shot($"s23-inicial-{k}", 900); Press("Continuar"); }
            }
            if (only?.Contains("Jogos") == true)
            {
                void Press(string t) => Find<Button>(_page!, b => b.IsVisible && b.IsEnabled && (b.Content as string == t || b.Content as string == Lang.Show(t)))?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Go("Painel de jogos"); await Shot("s24-jogos-1", 1800); Find<Button>(_page!, b => AutomationProperties.GetName(b) == "Avançado")?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(300); if (Find<ScrollViewer>(_page!, v => v.ScrollableHeight > 0) is { } sv) foreach (var k in new[] { 2, 3, 4 }) { sv.ScrollToVerticalOffset((k - 1) * sv.ViewportHeight * .9); await Shot($"s24-jogos-{k}", 400); }
                Go("Controle de videogame"); await Shot("s25-controle-1", 3500); Press("Medir a folga"); await Shot("s25-controle-2-folga", 4600);
            }
            if (only is null || only.Contains("Aplicativos")) { Go("Aplicativos"); await Shot("s12-aplicativos"); }
            if (only is null || only.Contains("Energia por programa")) { Go("Energia por programa"); await Shot("s13-energia-por-programa"); }
            foreach (var (page, file) in new[] { ("Bloquear internet", "s14-bloquear"), ("Luzes", "s15-luzes") }) if (only is null || only.Contains(page)) { Go(page); await Shot(file); }
            if (only?.Contains("Luzes") == true) { _page!.Tab("Avançado"); await Shot("s16-luzes-avancado"); _page!.Tab("Cor fixa"); await Shot("s16b-luzes-cor"); }
            if (only is null || only.Contains("Luzes")) { Go("Luzes"); _page!.Tab("Minhas ventoinhas"); await Shot("s17-luzes-lugares"); }
            if (only?.Contains("Busca") == true) foreach (var (typed, k) in new[] { ("", 1), ("barulho", 2), ("xyz", 3) }) { var box = Finder.Open(this, _search!, typed, false); await Picture(Path.Combine(dir, $"s18-busca-{k}.png"), box); }
            if (only?.Contains("Dica") == true) { Go("Visão geral"); await Task.Delay(2500); if (Find<Spark>(_page!, s => s.Ink2 is not null) is { } net) net.Peek(.4); if (Find<Spark>(_page!, _ => true) is { } heat) heat.Peek(.9); await Shot("s11-dica", 200); }
            if (only is null || only.Contains("Ventoinhas"))
            {
                Go("Ventoinhas"); await Task.Delay(3000);
                var fans = (FansHome)_page!; fans.Choose("silencioso"); await Shot("s8-modo-escolhido");
                // Só na placa de mentira: liga o modo para conferir a tela
                if (Cool is { Simulated: true, Control: null }) { await fans.Apply(); await Shot("s9-modo-ligado", 9000); await _pipe.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(null)); }
                Go("Ventoinhas", null, true); await Shot("s10-ventoinhas-avancado", 5000);
            }
            Close(); return;
        }
        for (var i = 0; i < Places.Length; i++) if (only is null || only.Contains(Places[i])) { Go(Places[i]); await Shot($"{i + 1:00}-{Places[i].Split(' ')[0].ToLowerInvariant()}"); }
        if (Environment.GetCommandLineArgs().Contains("--principais")) { Close(); return; }
        foreach (var (page, tabs) in new[] { ("Hardware", new[] { "Processador", "Placa de vídeo", "Memória", "Discos", "Este PC" }), ("Relatórios", ["Dia a dia"]), ("Configurações", ["Energia e custo", "Gravação", "Avisos", "Números no jogo", "Dados e cópias", "Espaço térmico", "Sobre"]) })
            foreach (var t in tabs) { Go(page, t); await Shot($"{page.Split(' ')[0].ToLowerInvariant()}-{t.Split(' ')[0].ToLowerInvariant()}"); }
        Go("Saúde do sistema", "Mudanças no sistema"); await Shot("saude-mudancas"); Go("Saúde do sistema", "Só avisos");
        Go("Rede");
        Select((_view!.To - 40 * 60_000, _view.To - 10 * 60_000)); await Shot("12-rede-trecho");
        Set(new("Últimos 30 dias")); Go("Saúde do sistema"); await Shot("13-saude-30-dias", 3000);
        Set(new("Ao vivo")); Go("Visão geral"); await Shot("14-ao-vivo", 3000);
        static T? Find<T>(DependencyObject o, Func<T, bool> ok) where T : class
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (VisualTreeHelper.GetChild(o, i) is var c && (c is T t && ok(t) ? t : Find(c, ok)) is { } g) return g;
            return null;
        }
        Set(new(UserPrefs.Now.StartPeriod));
        foreach (var n in new[] { "Aplicativos", "Sessões" })
        {
            Go(n, "Partidas"); await Task.Delay(1500);
            if (Find<DataGrid>(_page!, g => g.HasItems) is { } g) g.SelectedIndex = 0;
            await Shot("15-escolhido-" + n.ToLowerInvariant());
            if (Find<Button>(_page!, b => b.Content is "Editar") is { } e) { e.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Shot("15-editar"); }
        }
        Set(new("Hoje"));
        foreach (var n in new[] { "Aplicativos", "Sessões", "Saúde do sistema" })
        {
            Go(n); await Task.Delay(1500);
            if (n.StartsWith("Saúde")) _page!.Tab("Todos os eventos");
            if (Find<DataGrid>(_page!, g => g.Items.Count > 1) is { } g) g.SelectedIndex = 1;
            await Shot("15-detalhe-" + n.Split(' ')[0].ToLowerInvariant());
        }
        Set(new("Últimos 30 dias")); await Task.Delay(1500);
        if (_view.Events.FirstOrDefault(e => e.IncidentId is not null) is { } inc) { OpenIncident(inc.IncidentId!.Value); if (_view is not null) _page!.Show(_view); await Shot("16-ocorrencia", 3500); }
        Theme.Apply(Application.Current, !Theme.Dark); Build(); await Shot("17-troca-de-tema");
        Close();
    }
}
