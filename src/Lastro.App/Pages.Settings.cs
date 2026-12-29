using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Configurações em partes. As da pessoa valem na hora. As do gravador são validadas e guardadas por ele.</summary>
internal sealed class SettingsPage : Page
{
    private static readonly string[] Parts = ["Geral", "Energia e custo", "Gravação", "Avisos", "Números no jogo", "Dados e cópias", "Espaço térmico", "Sobre"];
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly TextBlock _saved = Ui.Text("", ink: "Acc");
    private readonly StackPanel _sources = new(), _self = new(), _tabs, _skipped = new();
    private readonly TextBlock _pausedNote = Note(""), _copyNote = Note(""), _size = Ui.Text("", ink: "Ink2");
    private readonly Button _pause, _copy;
    private SpacePart? _space;
    private string _part = "Geral";
    private StatusReply? _s;
    private ServiceSettings? _service;
    private int _told;
    public override double Least => _part == "Espaço térmico" ? _space?.Stacked == true ? 1250 : 760 : 300;
    public override Need Needs => Need.None;

    public SettingsPage(MainWindow w) : base(w)
    {
        _pause = Ui.Button("Pausar", () =>
        {
            if (_s?.Paused == true) Pause(0);
            else Ui.Menu(_pause!, ["Por 15 minutos", "Por 1 hora", "Por 4 horas", "Por 24 horas"], "", o => Pause(o switch { "Por 15 minutos" => 15, "Por 1 hora" => 60, "Por 4 horas" => 240, _ => 1440 }));
        });
        _copy = Ui.Button("Fazer cópia agora", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.BackupNow))) { await Task.Delay(1500); W.Load(); } });
        _tabs = Ui.Tabs("Configurações", Parts, _part, t => { _part = t; Build(); });
        var bar = new DockPanel { Margin = new(0, 16, 0, 16) };
        _saved.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(_saved, Dock.Right);
        AutomationProperties.SetLiveSetting(_saved, AutomationLiveSetting.Polite);
        bar.Children.Add(_saved); bar.Children.Add(_tabs);
        Fill(Ui.Rows((0, bar), (0, Ui.Rule()), (1, _body)));
        Build();
    }
    public override void Tab(string t) => Ui.Pick(_tabs, t);

    // Peças -------------------------------------------------------------------------------
    internal static TextBlock Note(string s) => Ui.Text(s, 12, ink: "Ink2", margin: new(0, 2, 16, 0), wrap: true);
    internal static StackPanel Line(string name, TextBlock note, params UIElement[] e)
    {
        var d = new DockPanel { Margin = new(0, 11, 0, 11) };
        var a = Ui.Across(e); a.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(a, Dock.Right);
        d.Children.Add(a);
        var words = Ui.Stack(Ui.Text(name), note); words.VerticalAlignment = VerticalAlignment.Center;
        if (note.Text.Length == 0) note.Visibility = Visibility.Collapsed;
        d.Children.Add(words);
        return Ui.Stack(d, Ui.Rule());
    }
    internal static StackPanel Line(string name, string note, params UIElement[] e) => Line(name, Note(note), e);
    internal static FrameworkElement Group(string? title, params UIElement[] lines)
    {
        var s = new StackPanel();
        if (title is not null) s.Children.Add(Pad(Ui.Head(title), 0, 0, 0, 4));
        foreach (var l in lines) s.Children.Add(l);
        // Largura máxima na coluna, e não no conteúdo, que ficaria centralizado
        var g = new Grid { Children = { s } };
        g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MaxWidth = 720 });
        return g;
    }
    /// <summary>Lista de números com nome. O valor atual aparece mesmo que não seja um dos oferecidos.</summary>
    internal static Button Choice<T>(string label, (T Value, string Text)[] o, Func<T> now, Func<T, string> other, Action<T> set) where T : notnull =>
        Ui.Picker(label, [.. o.Select(x => x.Text)], () => o.FirstOrDefault(x => x.Value.Equals(now())) is { Text: { } t } ? t : other(now()), t => set(o.First(x => x.Text == t).Value));

    private TextBox Number(string label, double value, double min, double max, string format, Func<UserPrefs, double, UserPrefs> set, double width = 90)
    {
        var t = new TextBox { Width = width, Text = value.ToString(format, Time.Pt), TextAlignment = TextAlignment.Right };
        AutomationProperties.SetName(t, label);
        void Read(bool leaving)
        {
            var ok = Time.Read(t.Text, out var v) && v >= min && v <= max;
            if (ok) Save(set(UserPrefs.Now, v)); else Tell($"Use um número de {Time.N(min, min % 1 == 0 ? 0 : 1)} a {Time.N(max)}", "Crit", true);
            if (leaving && !ok) { t.Text = value.ToString(format, Time.Pt); Tell(""); } else if (ok) value = v;
        }
        t.TextChanged += (_, _) => { if (t.IsKeyboardFocusWithin) Read(false); };
        t.LostKeyboardFocus += (_, _) => Read(true);
        return t;
    }

    private async void Tell(string s, string ink = "Acc", bool stay = false)
    {
        var turn = ++_told;
        _saved.Text = s;
        _saved.SetResourceReference(TextBlock.ForegroundProperty, ink);
        if (stay || s.Length == 0) return;
        await Task.Delay(2500);
        if (turn == _told) _saved.Text = "";
    }
    private void Save(UserPrefs p)
    {
        if (p == UserPrefs.Now) { Tell(""); return; }
        if (UserPrefs.Save(p)) Tell("Salvo"); else Tell("Não deu para gravar a preferência no seu perfil", "Crit", true);
    }
    private async void Save(Func<ServiceSettings, ServiceSettings> f)
    {
        if (_service is not { } old) return;
        var s = f(old);
        _service = s;
        if (await W.Ask(p => p.AskAsync<bool>(Op.SaveSettings, s))) Tell("Salvo no gravador"); else { _service = old; Tell("Não foi salvo", "Crit", true); }
        Build();
    }
    private async void Pause(int minutes) { if (await W.Ask(p => p.AskAsync<bool>(Op.Pause, new PauseRequest(minutes)))) { Tell(minutes == 0 ? "Gravando de novo" : "Pausado"); W.Load(); } }

    // Partes ------------------------------------------------------------------------------
    /// <summary>Quem respondeu agora. Os demorados entram alguns segundos depois. A procura só acontece com esta parte aberta.</summary>
    private TextBlock Devices()
    {
        const string which = "Mouse, teclado, fone e controle sem fio. O Lastro avisa com 15 % e quando a bateria enche";
        var t = Note(which);
        _ = Task.Run(() =>
        {
            void Tell(WirelessBattery[] l, string none) => Dispatcher.BeginInvoke(() => t.Text = l.Length == 0 ? none : string.Join(". ", l.Select(b => $"{b.Name}: {b.Full}")));
            Tell(Wireless.Now(out _), which + ". Procurando…"); Tell(Wireless.Read(), which + ". Nenhum respondeu agora. Mexa no aparelho e abra esta tela de novo");
        });
        return t;
    }
    /// <summary>A procura sozinha por versões novas. A mesma linha nas Configurações e na configuração inicial.</summary>
    internal static FrameworkElement LookLine(Action<UserPrefs> save) => Line("Programas e drivers", "O Lastro procura versões novas sozinho e avisa. Ele só instala quando você clicar",
        Choice("Procurar versões novas de programas e drivers", Lookup.Choices, () => UserPrefs.Now.LookEvery, x => x == 1 ? "Todo dia" : $"A cada {x} dias", x => save(UserPrefs.Now with { LookEvery = x })));
    private static FrameworkElement Pads(FrameworkElement e) { e.Margin = new(e.Margin.Left, e.Margin.Top, e.Margin.Right, e.Margin.Bottom + 20); return e; }

    private void Build()
    {
        // As peças que sobrevivem à troca saem da parte antiga antes de entrar na nova
        foreach (var e in new FrameworkElement[] { _pause, _copy, _sources, _self, _pausedNote, _copyNote, _size, _skipped }) (e.Parent as Panel)?.Children.Remove(e);
        var p = UserPrefs.Now;
        static string Cap(string s) => char.ToUpper(s[0]) + s[1..];
        FrameworkElement body;
        switch (_part)
        {
            case "Energia e custo":
                body = Two(Group("Tarifa",
                        Line("Moeda", "Só muda o símbolo. Os valores não são convertidos", Ui.Picker("Moeda", ["US$", "R$", "€", "£"], () => UserPrefs.Now.Currency, c => { Save(UserPrefs.Now with { Currency = c }); Build(); })),
                        Line("Preço do kWh", $"Em {p.Currency}. Troque pelo valor da sua conta de luz", Number("Preço do kWh", p.Tariff, 0, 99, "0.00##", (x, v) => x with { Tariff = v }))),
                    Group("PC inteiro, estimado",
                        Line("Consumo do resto do PC", "Watts de placa-mãe, memória, discos e ventoinhas. Use 0 para não estimar. O valor certo só um medidor de tomada diz", Number("Consumo do resto do PC, em watts", p.RestW, 0, 500, "0", (x, v) => x with { RestW = v }), Unit("W")),
                        Line("Eficiência da fonte", "Uma fonte 80 Plus Gold fica perto de 90", Number("Eficiência da fonte, por cento", p.Efficiency * 100, 50, 100, "0", (x, v) => x with { Efficiency = v / 100 }), Unit("%")),
                        Note("A estimativa aparece em Energia e nos Relatórios, sempre com a palavra estimado. Monitor e acessórios ficam de fora.")));
                break;
            case "Gravação":
                body = Two(Group("O que o Lastro grava", _service is null ? Note("O gravador ainda não respondeu.") : Ui.Stack(
                        Line("Sem mouse nem teclado", "Depois deste tempo, conta como ninguém usando. Vale daqui em diante", Choice("Tempo sem mouse nem teclado", [(1, "1 min"), (2, "2 min"), (3, "3 min"), (5, "5 min"), (10, "10 min"), (15, "15 min"), (30, "30 min")], () => _service.IdleMinutes, x => $"{x} min", x => Save(s => s with { IdleMinutes = x }))),
                        Line("Placa de vídeo por programa", "Quanto cada programa usa dela. É o que mais pesa no Lastro", Ui.Switch("Placa de vídeo por programa", _service.GpuByApp, x => Save(s => s with { GpuByApp = x }))),
                        Line("Rede por aplicativo", "Quanto cada programa baixa e envia. O Lastro nunca vê o conteúdo", Ui.Switch("Rede por aplicativo", _service.NetByApp, x => Save(s => s with { NetByApp = x }))),
                        Line("Gravação", _pausedNote, _pause))),
                    Ui.Stack(Group("Destinos da rede",
                        Line("Histórico de destinos", "Com quais sites cada programa falou, hora a hora. Fica só neste PC, sem página, conteúdo ou senha. Liga também a rede por aplicativo", Ui.Switch("Histórico de destinos", _service is { Destinations: true, NetByApp: true }, x => Save(s => s with { Destinations = x, NetByApp = s.NetByApp || x }))),
                        Line("Guardar por", "Depois disso, o mais antigo sai sozinho. Há também um teto de espaço, cerca de 10 MB", Choice("Prazo do histórico de destinos", [(7, "7 dias"), (30, "30 dias"), (90, "90 dias"), (180, "180 dias")], () => _service?.DestDays ?? 30, x => $"{x} dias", x => Save(s => s with { DestDays = x }))),
                        Line("Apagar histórico", "Apaga todos os destinos já guardados. Não tem volta", Ui.Button("Apagar", EraseDest)),
                        _skipped),
                    Pad(Group("Sensores", _sources), 0, 24, 0, 0)));
                _ = Skipped();
                break;
            case "Números no jogo":
                var o = p.OverlayNow;
                void SaveO(Func<OverlayPrefs, OverlayPrefs> f) => Save(UserPrefs.Now with { Overlay = f(UserPrefs.Now.OverlayNow).Valid() });
                (string Key, string Name, string Hint)[] items = [
                    ("fps", "FPS", "Último segundo"), ("baixo", "1 % baixo", "O FPS nos piores momentos"),
                    ("tempo", "Tempo de quadro", "Quanto cada imagem demora"), ("grafico", "Gráfico do ritmo", "Um pico é um engasgo"),
                    ("gputemp", "Temperatura da placa de vídeo", ""), ("gpuuse", "Uso da placa de vídeo", "Quanto ela está trabalhando"),
                    ("cputemp", "Temperatura do processador", ""), ("cpuuse", "Uso do processador", "Quanto ele está trabalhando"),
                    ("ram", "Memória do PC", "Quanto está em uso"), ("vram", "Memória de vídeo", "Quanto está em uso"),
                    ("gpuclock", "Velocidade da placa de vídeo", "Em MHz"), ("cpuclock", "Velocidade do processador", "Em GHz"),
                    ("gpuw", "Energia da placa de vídeo", "Em watts"), ("cpuw", "Energia do processador", "Em watts"),
                    ("memtemp", "Temperatura da memória de vídeo", ""), ("fan1", "Ventoinha 1 da placa de vídeo", "Em RPM"), ("fan2", "Ventoinha 2 da placa de vídeo", "Em RPM"),
                    ("download", "Download", "Mbps"), ("upload", "Upload", "Mbps"), ("energia", "Energia dos dois somada", "Processador e placa de vídeo, em watts"),
                    ("modo", "Como o jogo chega à tela", "Direta é a mais rápida"), ("medindo", "Aviso de medição", "Só enquanto mede"), ("status", "Aviso de falha", "Só quando não dá para medir")];
                void SetItems(string[] keys) { SaveO(x => x with { Items = keys }); Build(); }
                var ordered = o.Shown.Concat(OverlayPrefs.AllItems.Except(o.Shown)).ToArray();
                FrameworkElement Item((string Key, string Name, string Hint) it)
                {
                    var i = Array.IndexOf(o.Shown, it.Key);
                    var up = Ui.Button("↑", () => SetItems(UserPrefs.Now.OverlayNow.MoveItem(it.Key, -1).Shown), "Mover " + it.Name + " para cima");
                    var down = Ui.Button("↓", () => SetItems(UserPrefs.Now.OverlayNow.MoveItem(it.Key, 1).Shown), "Mover " + it.Name + " para baixo");
                    up.IsEnabled = i > 0; down.IsEnabled = i >= 0 && i < o.Shown.Length - 1;
                    return Line(it.Name, it.Hint, up, down, Ui.Switch(it.Name, i >= 0, on =>
                    {
                        var current = UserPrefs.Now.OverlayNow.Shown;
                        SetItems(on ? [.. current, it.Key] : [.. current.Where(k => k != it.Key)]);
                    }));
                }
                var selection = Ui.Stack(Note("Ligue só o que você quer ver. As setas mudam a ordem."),
                    Ui.Across(Ui.Button("Todos", () => SetItems([.. OverlayPrefs.AllItems])), Ui.Button("Nenhum", () => SetItems([])), Ui.Button("Padrão", () => SetItems([.. OverlayPrefs.DefaultItems]))),
                    Group(null, [.. ordered.Select(key => Item(items.First(x => x.Key == key)))]));
                body = Two(Group("Números por cima do jogo",
                        Line("Mostrar no jogo", $"Aparece sozinho quando um jogo abre. {OverlayPrefs.Hotkey} liga e desliga, também no meio da partida", Ui.Switch("Mostrar no jogo", o.On, x => SaveO(y => y with { On = x }))),
                        Line("Canto", "Da tela onde o jogo está", Ui.Picker("Canto dos números", OverlayPrefs.Corners, () => UserPrefs.Now.OverlayNow.Corner, x => SaveO(y => y with { Corner = x }))),
                        Line("Distância da borda", "Espaço até a beirada da tela", Choice("Distância da borda", [(0, "Colado"), (8, "8 px"), (16, "16 px"), (32, "32 px"), (64, "64 px")], () => UserPrefs.Now.OverlayNow.OffsetX, x => $"{x} px", x => SaveO(y => y with { OffsetX = x, OffsetY = x }))),
                        Line("Tamanho", "Das letras e do quadro", Choice("Tamanho dos números", [(80, "80 %"), (100, "100 %"), (125, "125 %"), (150, "150 %"), (200, "200 %")], () => UserPrefs.Now.OverlayNow.Size, x => $"{x} %", x => SaveO(y => y with { Size = x }))),
                        Line("Fundo", "O texto fica sempre opaco", Choice("Fundo dos números", [(0, "Sem fundo"), (45, "Leve"), (75, "Médio"), (100, "Sólido")], () => UserPrefs.Now.OverlayNow.Opacity, x => $"{x} %", x => SaveO(y => y with { Opacity = x }))),
                        Line("Letra", "O desenho das letras", Ui.Picker("Letra dos números", OverlayPrefs.Fonts, () => UserPrefs.Now.OverlayNow.Font, x => SaveO(y => y with { Font = x }))),
                        Line("Cor de destaque", "Do FPS e do gráfico", Ui.Picker("Cor de destaque", OverlayPrefs.Palettes, () => UserPrefs.Now.OverlayNow.Palette, x => SaveO(y => y with { Palette = x }))),
                        Line("Formato", "Compacto ocupa menos espaço na tela", Ui.Picker("Formato dos números", OverlayPrefs.Layouts, () => UserPrefs.Now.OverlayNow.Layout, x => SaveO(y => y with { Layout = x }))),
                        Line("Medir o desempenho", $"Aperte {OverlayPrefs.BenchHotkey} com o jogo aberto. O resultado fica em Jogos, Medições", Choice("Duração da medição", [.. OverlayPrefs.BenchChoices.Select(x => (x, x == 0 ? "Até apertar de novo" : x < 60 ? $"{x} s" : $"{x / 60} min"))], () => UserPrefs.Now.OverlayNow.BenchSeconds, x => x == 0 ? "Até apertar de novo" : $"{x} s", x => SaveO(y => y with { BenchSeconds = x }))),
                        Line("Esconder de gravações", "Some de gravações, transmissões e capturas de tela. Continua na sua tela", Ui.Switch("Esconder de gravações", o.HideFromCapture, x => SaveO(y => y with { HideFromCapture = x }))),
                        Note("Em alguns PCs, mostrar números por cima do jogo custa um pouco de desempenho. Na dúvida, desligue e compare.")),
                    Ui.Stack(Group("O que mostrar", selection),
                    Pad(Group("Se os números não aparecem no jogo",
                        Line("Mandar os números a outro programa", "Alguns jogos tomam a tela inteira e escondem os números. Se você já usa um programa que desenha dentro do jogo, o Lastro pode mandar os números para ele", Ui.Switch("Mandar os números a outro programa", o.Rtss, x => SaveO(y => y with { Rtss = x })))), 0, 24, 0, 0)));
                break;
            case "Avisos":
                (int, string)[] heat = [.. new[] { 0, 70, 75, 80, 83, 85, 90 }.Select(c => (c, c == 0 ? "Desligado" : Say.C(c)))], room = [(0, "Desligado"), (5, "5 % livres"), (10, "10 % livres"), (15, "15 % livres"), (20, "20 % livres")];
                body = Two(Ui.Stack(Pads(Group("Notificações do Windows",
                        Line("Desligamento inesperado", "Pergunta o que você viu quando o PC volta", Ui.Switch("Avisar de desligamento inesperado", p.CrashNotice, x => Save(UserPrefs.Now with { CrashNotice = x }))),
                        Line("Gravador parado", "Depois de 30 minutos sem gravar", Ui.Switch("Avisar de gravador parado", p.StoppedNotice, x => Save(UserPrefs.Now with { StoppedNotice = x }))),
                        Line("Placa de vídeo quente", "Quando passa 1 minuto nesta temperatura ou acima. No máximo um aviso a cada 30 minutos", Choice("Temperatura para avisar", heat, () => UserPrefs.Now.GpuAlertC, x => Say.C(x), x => Save(UserPrefs.Now with { GpuAlertC = x }))),
                        Line("Temperaturas e ventoinhas", "Os alertas de Temperaturas, na aba Alertas. Um aviso por acontecimento", Ui.Switch("Avisar dos alertas de temperatura e ventoinha", p.HeatNotice, x => Save(UserPrefs.Now with { HeatNotice = x }))),
                        Line("Um disco piorar", "Quando a saúde dele passa a atenção ou ruim", Ui.Switch("Avisar quando um disco piorar", p.DiskHealthNotice, x => Save(UserPrefs.Now with { DiskHealthNotice = x }))),
                        Line("Pouco espaço em disco", "Um aviso por dia para cada disco", Choice("Espaço para avisar", room, () => UserPrefs.Now.DiskAlertPct, x => $"{x} % livres", x => Save(UserPrefs.Now with { DiskAlertPct = x }))))),
                    Group("Procurar versões novas", LookLine(Save))),
                    Ui.Stack(Pads(Group("Barra de tarefas",
                        Line("Mostrar na barra de tarefas", "Ao lado do relógio, sempre à vista. Some com tela cheia e quando não há espaço", Ui.Switch("Mostrar na barra de tarefas", p.Bar, x => { Save(UserPrefs.Now with { Bar = x }); Build(); })),
                        Line("Temperatura do processador", "", Ui.Switch("Processador na barra de tarefas", p.BarCpu, x => Save(UserPrefs.Now with { BarCpu = x }))),
                        Line("Temperatura da placa de vídeo", "", Ui.Switch("Placa de vídeo na barra de tarefas", p.BarGpu, x => Save(UserPrefs.Now with { BarGpu = x }))),
                        Line("Download e upload", "A velocidade da internet agora", Ui.Switch("Download e upload na barra de tarefas", p.BarNet, x => Save(UserPrefs.Now with { BarNet = x }))),
                        Line("Bateria dos aparelhos sem fio", Devices(), Ui.Switch("Baterias na barra de tarefas", p.BarBatteries, x => Save(UserPrefs.Now with { BarBatteries = x }))))),
                    Group("Ícone da bandeja",
                        Line("Texto ao passar o mouse", "O que o ícone mostra ao lado do relógio", Ui.Picker("Texto do ícone", ["Energia e GPU", "Uso do PC", "Rede"], () => UserPrefs.Now.Tray, x => Save(UserPrefs.Now with { Tray = x }))),
                        Line("Ícones de temperatura", $"{p.TrayTemperatures?.Length ?? 0} sensores fixados. O Windows escolhe quais ficam visíveis ao lado do relógio.", Ui.Button("Escolher sensores", () => W.Go("Temperaturas", "Sensores"))),
                        (p.TrayTemperatures?.Length ?? 0) > 0
                            ? Line("Limpar ícones de temperatura", "Inclui sensores que estão fora do PC", Ui.Button("Remover todos os ícones", () => { Save(UserPrefs.Now with { TrayTemperatures = [] }); Build(); }))
                            : Ui.Rule(),
                        Note("O ícone é quem mede se há alguém usando e manda os avisos. Com ele fechado, nenhum aviso aparece."))));
                break;
            case "Dados e cópias":
                body = Two(Group("Quanto guardar", _service is null ? Note("O gravador ainda não respondeu.") : Ui.Stack(
                        Line("Detalhe de 2 em 2 segundos", "Os minutos, as horas e os dias ficam para sempre. Diminuir apaga o detalhe mais antigo, aos poucos", Choice("Guardar o detalhe por", [(3, "3 dias"), (7, "7 dias"), (14, "14 dias"), (30, "30 dias"), (60, "60 dias")], () => _service.RawDays, x => $"{x} dias", x => Shrink(x < _service!.RawDays, $"O detalhe de 2 em 2 segundos com mais de {x} dias será apagado.", s => s with { RawDays = x }))),
                        Line("Minutos de cada aplicativo", "Depois disso ficam as horas e os dias. A lista de partidas de jogo usa estes minutos", Choice("Guardar os minutos por aplicativo por", [(30, "30 dias"), (90, "90 dias"), (180, "6 meses"), (365, "1 ano"), (730, "2 anos")], () => _service.AppDays, x => $"{x} dias", x => Shrink(x < _service!.AppDays, $"Os minutos por aplicativo com mais de {x} dias serão apagados, e as partidas de jogo dessa época saem da lista.", s => s with { AppDays = x }))),
                        Line("Histórico em disco", "Cresce até os prazos acima e depois quase para", _size))),
                    Group("Cópia de segurança", _service is null ? Note("") : Ui.Stack(
                        Line("Cópia automática", "Conferida antes de substituir a antiga", Choice("Cópia automática", [(0, "Desligada"), (1, "Todo dia"), (7, "Toda semana"), (15, "A cada 15 dias"), (30, "Todo mês")], () => _service.BackupDays, x => $"A cada {x} dias", x => Save(s => s with { BackupDays = x }))),
                        Line("Cópias recentes", "Além delas, fica uma por mês, dos últimos 6 meses", Choice("Cópias recentes", [(2, "2"), (4, "4"), (8, "8"), (12, "12")], () => _service.BackupKeep, x => x.ToString(), x => Save(s => s with { BackupKeep = x }))),
                        Line("Última cópia", _copyNote, _copy))));
                break;
            case "Espaço térmico":
                _space ??= new(W, (s, ink) => Tell(s, ink, ink == "Crit"));
                (_space.Parent as Panel)?.Children.Remove(_space);
                body = new Grid { Children = { _space } };
                _space.Load();
                break;
            case "Sobre":
                body = Two(Ui.Stack(SelfUpdate.Part(Save), Pad(Group("Custo do próprio Lastro", _self), 0, 24, 0, 0), Pad(Group("Funcionou no seu PC?", Compat.Part(W)), 0, 24, 0, 0)), Group("Como ele funciona",
                    Para("Seus dados ficam neste PC. O Lastro não tem conta e não envia o que mede. Ao abrir e de hora em hora ele pergunta à página dele no GitHub se saiu versão nova, e você pode desligar isso ao lado. Uma vez por semana, ou no intervalo que você escolher em Configurações, ele pergunta à Microsoft e à NVIDIA se há versão nova dos seus programas e drivers. Só baixa e instala quando você clica."),
                    Para("Ele não lê o título das janelas, o que você digita, endereços da internet nem nomes de arquivos. De cada programa, guarda o nome e quanto ele usou. O domínio de destino (exemplo.com.br, nunca a página) só é guardado se você ligar o histórico de destinos em Gravação."),
                    Para("Energia vem dos contadores do processador e da placa NVIDIA. A tomada não é medida: pediria um medidor externo. A temperatura do processador e as ventoinhas da placa-mãe vêm do componente de sensores, o único que roda como administrador. A rede de cada programa só é lida se você ligar em Gravação."),
                    Para("Ferramentas de IA no próprio PC podem ler os dados, nunca mudar: configure o programa (qualquer um com MCP) para abrir \"C:\\Program Files\\Lastro\\Lastro.exe\" --mcp. Ficam expostos só estes assuntos, os mesmos de Lastro.exe --consulta: " + string.Join(", ", Consulta.Topics.Select(t => t.Name)) + ". Nada sai do PC por aí; quem lê é o programa que você configurar."),
                    Para("Créditos. Os nomes dos sensores e a leitura do chip da placa-mãe tiveram o LibreHardwareMonitor (MPL 2.0) como referência."),
                    Para("Vêm com o Lastro: módulos do PawnIO (LGPL 2.1), PresentMon da Intel (MIT) e SQLite (domínio público), com Microsoft.Data.Sqlite (MIT) e SQLitePCLRaw (Apache 2.0). As licenças ficam em C:\\Program Files\\Lastro\\licencas."),
                    Para($"Versão {typeof(SettingsPage).Assembly.GetName().Version?.ToString(3)}{(Newer.Is ? ", telas atualizadas na sua pasta" : "")} · banco 6")));
                break;
            default:
                string[] cards = [.. OverviewPage.CardNames];
                UIElement Card(int i) => Line($"{i + 1}º número", i == 0 ? "Os quatro números do Resumo, no Painel" : "", Ui.Picker($"{i + 1}º número do Resumo", cards, () => UserPrefs.Now.ShownCards[i], c =>
                {
                    // Escolher um que já está em outro lugar troca os dois
                    var l = (string[])UserPrefs.Now.ShownCards.Clone();
                    var j = Array.IndexOf(l, c);
                    if (j >= 0) l[j] = l[i];
                    l[i] = c;
                    Save(UserPrefs.Now with { Cards = l });
                    W.Reset("Visão geral");
                    Build();
                }));
                body = Two(Group("Aparência e abertura",
                        Line("Mostrar tudo sempre", Mode.Full ? "Desligado, o Lastro volta ao modo simples, com o essencial na frente e o avançado à parte" : "Troca o modo simples pelo menu completo, com todas as telas", Ui.Switch("Mostrar tudo sempre", Mode.Full, x => W.Dispatcher.BeginInvoke(() => W.SetFull(x)))),
                        Speech.Line(W),
                        Line("Configuração inicial", "Os passos da primeira vez, com as escolhas de agora", Ui.Button("Abrir", () => SetupHome.Again(W), "Abrir a configuração inicial")),
                        Line("Tema", "Sistema acompanha o Windows", Ui.Picker("Tema", ["Sistema", "Claro", "Escuro"], () => Cap(UserPrefs.Now.Theme), t => { Save(UserPrefs.Now with { Theme = t.ToLowerInvariant() }); W.Dispatcher.BeginInvoke(W.Retheme); })),
                        Line("Tamanho da tela", "Automático cresce junto com a janela", Grow.Picker()),
                        Line("Unidade de temperatura", "Na tela, nas notificações de GPU e nos ícones dos sensores",
                            Ui.Picker("Unidade de temperatura", ["Celsius (°C)", "Fahrenheit (°F)"], () => UserPrefs.Now.Fahrenheit ? "Fahrenheit (°F)" : "Celsius (°C)",
                                x => { Save(UserPrefs.Now with { Fahrenheit = x == "Fahrenheit (°F)" }); W.RefreshTemperatures(); Build(); })),
                        Line("Abrir em", "A primeira tela ao abrir o aplicativo", Ui.Picker("Tela ao abrir", [.. MainWindow.PageNames.Where(n => n != "Configurações")], () => UserPrefs.Now.StartPage, x => Save(UserPrefs.Now with { StartPage = x }))),
                        Line("Período ao abrir", "Vale na próxima vez que abrir", Ui.Picker("Período ao abrir", Period.Names[..^1], () => UserPrefs.Now.StartPeriod, x => Save(UserPrefs.Now with { StartPeriod = x })))),
                    Group("Resumo do Painel", Card(0), Card(1), Card(2), Card(3)));
                break;
        }
        // Cada parte rola pelo tamanho que tem de verdade. O Espaço térmico é um desenho: ocupa a altura toda
        _body.Content = _part == "Espaço térmico" ? Pad(body, 0, 20, 0, 12) : new ScrollViewer { Content = Pad(body, 0, 20, 0, 24), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new(0, 0, 8, 0) };
        W.Refit();
        Status();
    }
    internal static FrameworkElement Two(FrameworkElement a, FrameworkElement b) => Ui.Columns((1, a), (0, Ui.VRule(32, 32)), (1, b));
    internal static TextBlock Para(string s) => Ui.Text(s, ink: "Ink2", margin: new(0, 6, 0, 8), wrap: true);
    internal static TextBlock Unit(string s) { var t = Ui.Text(s, ink: "Ink2", margin: new(8, 0, 0, 0)); (t.VerticalAlignment, t.Width) = (VerticalAlignment.Center, 16); return t; }

    private void Shrink(bool less, string what, Func<ServiceSettings, ServiceSettings> f)
    {
        if (!less || MessageBox.Show(W, what + "\n\nO que for apagado não volta, a não ser por uma cópia de segurança.", "Guardar menos", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK) Save(f);
        else Build();
    }

    // Estado --------------------------------------------------------------------------------
    public override async void Show(View v)
    {
        _s = v.Status;
        if (_part == "Espaço térmico") _space?.Load();
        Status();
        if (_service is null && await W.Ask(async p => _service = await p.AskAsync<ServiceSettings>(Op.Settings))) Build();
    }
    private void Status()
    {
        if (_s is not { } s) return;
        _pause.Content = s.Paused ? "Voltar a gravar" : "Pausar";
        _pausedNote.Visibility = _copyNote.Visibility = Visibility.Visible;
        _pausedNote.Text = s.Paused && s.PausedUntilUtcMs is { } u ? $"Pausada até {Time.Local(u):HH:mm}" : "Pausar deixa uma lacuna marcada no histórico";
        _copyNote.Text = s.BackupNote ?? (s.LastBackupUtcMs is { } b ? Time.Local(b).ToString(Time.F("d 'de' MMMM, HH:mm"), Time.Pt) : "Nenhuma cópia ainda");
        _size.Text = Time.Bytes(s.DbBytes);
        _sources.Children.Clear(); _self.Children.Clear();
        foreach (var x in s.Sources) _sources.Children.Add(Ui.Fact(x.Name, x.Detail, x.Ok ? x.Detail == "Lendo" ? "Acc" : "Ink2" : x.Detail.StartsWith("Desligada", StringComparison.Ordinal) ? "Ink2" : "Warn"));
        _self.Children.Add(Ui.Fact("Processador, último minuto", Time.N(s.CpuPercent, 2) + " % de um núcleo"));
        _self.Children.Add(Ui.Fact("Memória do gravador", Time.N(s.PrivateMib) + " MB"));
        _self.Children.Add(Ui.Fact("E/S de escrita do serviço por dia (inclui IPC)", s.WrittenMbDay is { } m ? Time.N(m) + " MiB" : "medindo"));
        _self.Children.Add(Ui.Fact("Tempo para gravar, pior do minuto", Time.N(s.CommitMsMax, 1) + " ms"));
        _self.Children.Add(Ui.Fact("Histórico em disco", Time.Bytes(s.DbBytes)));
    }

    private async void EraseDest()
    {
        if (MessageBox.Show(W, "Apagar todo o histórico de destinos? Não tem volta. As exclusões por aplicativo continuam.", "Apagar histórico de destinos", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (await W.Ask(p => p.AskAsync<bool>(Op.DestErase))) MessageBox.Show(W, "Histórico de destinos apagado.", "Lastro");
    }

    /// <summary>Aplicativos tirados do histórico de destinos, cada um com o botão de voltar.</summary>
    private async Task Skipped()
    {
        DestReply? d = null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!await W.Ask(async p => d = await p.AskAsync<DestReply>(Op.Destinations, new RangeRequest(now, now + 1)))) return;
        _skipped.Children.Clear();
        foreach (var a in d!.Skipped)
            _skipped.Children.Add(Line(a.Name, "Fora do histórico de destinos", Ui.Button("Voltar a registrar", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.DestSkip, new DestSkipRequest(a.Id, false)))) await Skipped(); }, style: "Bare")));
    }
}
