using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>Peças do PC: o que é cada uma e como estão os discos.</summary>
internal sealed class PartsHome : SimplePage
{
    private readonly TextBlock _tuneName = Title("Ajustes e medidas"); private readonly Cards _cards = new(400, true); private readonly StackPanel _disks = new(), _power = new(), _tune = new(); private readonly TextBlock _title = Ui.Text("As peças do seu PC", 26), _sub = Soft("Lendo as peças e a saúde dos discos.", 3); private FrameworkElement? _voltBox, _powerBox;
    private bool _read;
    public PartsHome(MainWindow w) : base(w)
    {
        foreach (var x in new UIElement[] { Band(43, ["AGpu", "ACpu"], _title, _sub), _cards, Pair(Ui.Stack(Title("Saúde dos discos"), _disks), _tune), More("Uso, velocidade, temperatura e histórico de cada peça.", "Hardware") }) Body.Children.Add(x);
        _cards.Margin = new(0, 20, -12, 0);
        // Ajuste e leitura técnica não ficam no meio da ficha: abrem quando a pessoa pede
        void Fold(string name, string what, StackPanel body)
        {
            body.Visibility = Visibility.Collapsed; var arrow = Ui.Icon("\uE70D", 11); arrow.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(arrow, Dock.Right);
            var b = Ui.Button(new DockPanel { Children = { arrow, Ui.Stack(Ui.Text(name, 14.5), Soft(what, 2)) } }, () => { var open = body.Visibility != Visibility.Visible; body.Visibility = open ? Visibility.Visible : Visibility.Collapsed; arrow.Text = open ? "\uE70E" : "\uE70D"; }, style: "Bare");
            (b.Height, b.Padding, b.HorizontalContentAlignment) = (64, new(8, 0, 8, 0), HorizontalAlignment.Stretch); AutomationProperties.SetName(b, $"{name}. {what}"); body.Margin = new(8, 0, 0, 14);
            var all = Ui.Stack(b, body, Ui.Rule()); _tune.Children.Add(all); if (body == _volts) _voltBox = all; else _powerBox = all; all.Visibility = Visibility.Collapsed; all.IsVisibleChanged += (_, _) => Folds();
        }
        _tune.Children.Add(_tuneName); _tuneName.Visibility = Visibility.Collapsed;
        void Folds() => _tuneName.Visibility = _voltBox?.Visibility == Visibility.Visible || _powerBox?.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        Fold("Potência e velocidade da placa de vídeo", "Para deixar mais fria e silenciosa", _power); Fold("Tensões da placa-mãe", "O que a fonte entrega agora", _volts);
        _disks.Children.Add(Soft("Lendo os discos"));
        Loaded += (_, _) => { Load(); Power(); };
    }

    private async void Power(string? said = null)
    {
        var s = Machine.Laptop ? null : await Task.Run(GpuPower.Read); _power.Children.Clear();
        _powerBox!.Visibility = s is null ? Visibility.Collapsed : Visibility.Visible; if (s is null) return;
        var rival = GpuPower.Rival(); var factory = (int)Math.Round(s.FactoryW);
        _power.Children.Add(Title("Limite de potência da placa de vídeo"));
        var value = Ui.Text($"{s.NowW:0} W", 22); value.Width = 90; value.VerticalAlignment = VerticalAlignment.Center;
        var slide = new Slider { Minimum = s.LeastW, Maximum = s.MostW, SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true, Value = Math.Clamp(Math.Round(s.NowW), s.LeastW, s.MostW), Width = 280, VerticalAlignment = VerticalAlignment.Center, IsEnabled = rival is null };
        AutomationProperties.SetName(slide, "Limite de potência em watts");
        var go = Ui.Button("Aplicar", () => { }, style: "Main"); var back = Ui.Button($"Voltar ao padrão ({factory} W)", () => { });
        (go.Margin, back.Margin) = (new(18, 0, 0, 0), new(10, 0, 0, 0)); go.IsEnabled = false; back.IsEnabled = rival is null && Math.Abs(s.NowW - s.FactoryW) >= 1;
        slide.ValueChanged += (_, _) => { value.Text = $"{slide.Value:0} W"; go.IsEnabled = Math.Abs(slide.Value - s.NowW) >= 1; };
        async void Do(int w) { go.IsEnabled = back.IsEnabled = slide.IsEnabled = false; var bad = await GpuPower.Set(s, w); Power(bad is null ? $"Pronto. A placa confirmou {w} W." : bad + "."); }
        go.Click += (_, _) => Do((int)slide.Value); back.Click += (_, _) => Do(factory);
        var line = new WrapPanel { Children = { value, slide, go, back }, Margin = new(0, 4, 0, 4) }; _power.Children.Add(line);
        if (said is not null) _power.Children.Add(Ui.Text(said, 13.5, ink: said.StartsWith("Pronto", StringComparison.Ordinal) ? "Acc" : "Warn", margin: new(0, 2, 0, 4)));
        _power.Children.Add(Soft(rival is not null ? $"O {rival} está aberto e já cuida disto. Para ajustar aqui, feche-o antes." : $"Menos watts: menos calor e barulho, e um pouco menos de desempenho. Mais watts: o contrário. A placa aceita de {s.LeastW} a {s.MostW} W. O Windows pede o seu Sim, e o ajuste some ao reiniciar o PC."));
        if (s.MostMhz > 0) Clock(s, rival is null);
    }
    private static (string Text, bool Ok)? _clock;
    private void Clock(PowerState s, bool free)
    {
        _power.Children.Add(Title("Velocidade máxima da placa de vídeo")); var least = GpuPower.Least(s);
        var value = Ui.Text($"{Time.N(s.MostMhz)} MHz", 22); (value.Width, value.VerticalAlignment) = (120, VerticalAlignment.Center);
        var slide = new Slider { Minimum = least, Maximum = s.MostMhz, SmallChange = 15, LargeChange = 105, TickFrequency = 15, IsSnapToTickEnabled = true, Value = s.MostMhz, Width = 250, VerticalAlignment = VerticalAlignment.Center, IsEnabled = free }; AutomationProperties.SetName(slide, "Velocidade máxima em megahertz");
        var go = Ui.Button("Aplicar", () => { }, style: "Main"); var back = Ui.Button("Voltar ao padrão", () => { }); (go.Margin, back.Margin, go.IsEnabled, back.IsEnabled) = (new(18, 0, 0, 0), new(10, 0, 0, 0), false, free);
        slide.ValueChanged += (_, _) => { value.Text = $"{Time.N(slide.Value)} MHz"; go.IsEnabled = free; };
        var said = Ui.Text(_clock?.Text ?? "", 13.5, ink: _clock?.Ok == false ? "Warn" : "Acc", margin: new(0, 2, 0, 4)); AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        async void Do(int? m)
        {
            go.IsEnabled = back.IsEnabled = slide.IsEnabled = false; var bad = await GpuPower.Cap(s, m); back.IsEnabled = slide.IsEnabled = true;
            _clock = (bad is null ? m is { } x ? $"Pronto. A placa aceitou o teto de {Time.N(x)} MHz." : "Pronto. A placa voltou ao padrão." : bad + ".", bad is null); said.Text = _clock.Value.Text; said.SetResourceReference(TextBlock.ForegroundProperty, bad is null ? "Acc" : "Warn");
        }
        go.Click += (_, _) => Do((int)slide.Value); back.Click += (_, _) => Do(null);
        _power.Children.Add(new WrapPanel { Children = { value, slide, go, back }, Margin = new(0, 4, 0, 4) }); _power.Children.Add(said);
        _power.Children.Add(Soft($"Um teto menor deixa a placa mais fria e silenciosa, com menos desempenho. Vai de {Time.N(least)} a {Time.N(s.MostMhz)} MHz e some ao reiniciar o PC. Passar da velocidade de fábrica (overclock) o Lastro não faz."));
    }
    private readonly StackPanel _volts = new(); private long _voltsAt = long.MinValue / 2;
    // A ficha vem do Windows, não do gravador: abre mesmo com ele parado. Só as tensões vêm dele
    public override void Show(View v)
    {
        if (Environment.TickCount64 - _voltsAt < 5000) return; _voltsAt = Environment.TickCount64;
        var l = Machine.Laptop ? [] : Machine.Sample ? Samples.Volts : W.Cool?.Sensors.Where(s => s is { Kind: Core.Thermal.SensorKind.Voltage, Present: true, Hidden: false }).Select(s => (s.Title, s.Why == Core.Thermal.Quality.Good ? s.Value : null)).ToArray() ?? [];
        _volts.Children.Clear(); _voltBox!.Visibility = l.Length == 0 ? Visibility.Collapsed : Visibility.Visible; if (l.Length == 0) return;
        foreach (var (name, volts) in l)
        {
            // O padrão ATX aceita 5 % para cada lado nas três linhas da fonte. As outras mudam com o uso e não têm faixa única
            double? right = name switch { "Linha de 12 V" => 12, "Linha de 5 V" => 5, "Linha de 3,3 V" => 3.3, _ => null };
            var off = right is { } r && volts is { } x && Math.Abs(x - r) > r * .05;
            _volts.Children.Add(Line(name, right is null ? "Muda com o uso" : off ? "Fora dos 5 % que o padrão da fonte aceita. Confira com um multímetro antes de trocar peça" : "Dentro dos 5 % que o padrão da fonte aceita", volts is { } y ? ($"{Time.N(y, 2)} V", off ? "Warn" : right is null ? "Ink" : "Acc") : ("Sem leitura", "Ink2")));
        }
        _volts.Children.Add(Soft("São leituras do sensor da placa-mãe, atualizadas a cada 10 segundos. Servem para acompanhar mudanças, não para medir com precisão. O Lastro só lê, nunca altera tensão.", 10));
    }
    private Border? _cell; private string _cellSaid = "";
    /// <summary>A bateria muda enquanto a tela está aberta: a ficha dela acompanha.</summary>
    public override void Live(LiveReply? l)
    {
        if (l?.Battery is not { } b || _cards.Children.Count == 0) return;
        var facts = BatteryText.Facts(b); var said = string.Join('|', facts); if (_cell is not null && said == _cellSaid) return;
        _cellSaid = said; var fresh = Piece("Bateria", "ATime", "Bateria do notebook", facts);
        if (_cell is null) _cards.Children.Add(fresh); else { var at = _cards.Children.IndexOf(_cell); _cards.Children.RemoveAt(at); _cards.Children.Insert(at, fresh); }
        _cell = fresh;
    }
    private async void Load()
    {
        if (!_read)
        {
            _read = true;
            var m = await Task.Run(Machine.Read);
            _cards.Children.Clear();
            foreach (var (area, ink, name, facts) in Sheet(m)) _cards.Children.Add(Piece(area, ink, name, facts));
            _cell = null; Live(W.Fresh);
        }
        var disks = await Task.Run(Machine.Disks); DisksReply? r = null;
        if (!Machine.Sample) await W.Ask(async p => r = await p.AskAsync<DisksReply>(Op.Disks, new RangeRequest(DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())));
        _disks.Children.Clear();
        var worst = Health.Good; var blind = 0;
        foreach (var d in disks)
        {
            var row = r?.Disks.FirstOrDefault(x => x.Nvme == !d.Sata && x.Name == d.Name);
            var (level, why) = d.Sata ? DiskHealth.Of(d.Health) : DiskHealth.Of(row?.WearPct, row?.MediaErrors);
            if (d.Asleep && d.Health is null && d.Sata) why = "Está parado. O Lastro não acorda o disco só para olhar";
            if (level == Health.Bad || level == Health.Watch && worst == Health.Good) worst = level; if (level is not (Health.Good or Health.Watch or Health.Bad)) blind++;
            var more = new List<string>();
            if ((d.Health?.Hours ?? row?.PowerHours) is { } h) more.Add($"{Time.N(h)} horas ligado");
            if (row?.WrittenB is { } wr) more.Add($"{Time.Bytes(wr)} gravados na vida");
            if (d.Health?.CableErrors > 0) more.Add($"{Time.N(d.Health.CableErrors.Value)} falhas de comunicação desde novo, em geral do cabo");
            _disks.Children.Add(Line(d.Name, $"{(d.SizeB > 0 ? Time.Bytes(d.SizeB) + ". " : "")}{why}.{(more.Count > 0 ? " " + string.Join(". ", more) + "." : "")}", level switch { Health.Good => ("Bom", "Acc"), Health.Watch => ("Atenção", "Warn"), Health.Bad => ("Ruim", "Crit"), _ => ("Sem leitura", "Ink2") }));
        }
        _title.Text = worst == Health.Bad ? "Um disco precisa ser trocado" : worst == Health.Watch ? "Um disco pede atenção" : "O seu PC por dentro";
        _title.SetResourceReference(TextBlock.ForegroundProperty, worst == Health.Bad ? "Crit" : "Ink"); _sub.Text = worst is Health.Bad or Health.Watch ? "Faça uma cópia do que é importante antes de qualquer outra coisa." : (disks.Length > blind ? "Discos saudáveis." : "") + (blind == 1 ? " 1 disco sem leitura." : blind > 1 ? $" {blind} discos sem leitura." : "");
        _disks.Children.Add(Soft(disks.Length == 0 ? "Nenhum disco respondeu." : "A nota usa o que o próprio disco informa. Um disco pode falhar sem avisar: mantenha cópia do que é importante.", 10));
    }

    private static IEnumerable<(string Area, string Ink, string Name, (string, string?)[] Facts)> Sheet(MachineSheet m)
    {
        var b = m.Board;
        static string? Mb(int? kb) => kb is not { } k ? null : k >= 1024 ? $"{Time.N(k / 1024.0, k % 1024 == 0 ? 0 : 1)} MB" : $"{k} KB";
        yield return ("Processador", "ACpu", m.Cpu, [("Núcleos", b?.Cores is { } c ? $"{c}, com {b.Threads} tarefas ao mesmo tempo" : null), ("Encaixe", b?.Socket), ("Memória rápida (cache)", Mb(b?.L3Kb) is { } l3 ? $"{l3} no nível 3, {Mb(b!.L2Kb) ?? "–"} no nível 2, {Mb(b.L1Kb) ?? "–"} no nível 1" : null), ("Instruções", string.Join(", ", m.Features))]);
        foreach (var g in m.Gpus)
            yield return ("Placa de vídeo", "AGpu", g.Name, [("Memória", g.VramGb is { } gb ? Time.N(gb, Math.Abs(gb - Math.Round(gb)) < 0.1 ? 0 : 1) + " GB" + (g.BusBits is { } bits ? $", {bits} bits" : "") : null), ("Driver", g.Driver), ("Velocidade", g.Clocks), ("Limite de potência", g.Power), ("Conexão", g.Link), ("Unidades de cálculo", g.Units is { } u ? Time.N(u) : null), ("BIOS da placa", g.Bios)]);
        if (b is null) yield break;
        if (b.Memory.Count > 0)
            yield return ("Memória RAM", "AMem", $"{Time.N(b.Memory.Sum(x => (double)x.SizeMb) / 1024)} GB {b.Memory[0].Kind}".Trim(),
                [("Velocidade", b.Memory[0].RunningMts is { } r ? $"{Time.N(r)} MT/s" : null), ("Encaixes", b.Slots >= b.Memory.Count ? $"{b.Memory.Count} de {b.Slots} em uso" + (b.MaxMemoryMb is { } mx ? $", aceita até {Time.N(mx / 1024.0)} GB" : "") : null),
                 .. b.Memory.Select((x, i) => ($"Pente {i + 1}, {x.Slot}", (string?)$"{Time.N(x.SizeMb / 1024.0)} GB {x.Maker} {x.Part}".Trim())), ("Tensão, segundo a BIOS", b.Memory[0].Volts is { } vo ? Time.N(vo, 2) + " V" : null)]);
        yield return ("Placa-mãe", "ATime", b.Model ?? "Sem nome", [("Fabricante", b.Maker), ("BIOS", b.BiosVersion), ("Data da BIOS", DriversHome.BiosDay(b.BiosDate))]);
    }
    private static Border Piece(string area, string ink, string name, (string Name, string? Value)[] facts)
    {
        var s = Ui.Stack(Area(area, ink), Ui.Text(name, 17, margin: new(0, 6, 0, 8), wrap: true));
        foreach (var (n, val) in facts)
        {
            if (string.IsNullOrWhiteSpace(val)) continue;
            var g = new Grid { Margin = new(0, 4, 0, 4) }; g.ColumnDefinitions.Add(new() { Width = new(150) }); g.ColumnDefinitions.Add(new());
            var v = Ui.Text(val, 13.5, wrap: true); SetColumn(v, 1); g.Children.Add(Ui.Text(n, 13.5, ink: "Ink2", wrap: true)); g.Children.Add(v); s.Children.Add(g);
        }
        return Box(s, new(0, 0, 12, 12));
    }
    internal static FrameworkElement Line(string name, string text, (string Word, string Ink) state)
    {
        var d = new DockPanel { Margin = new(0, 10, 0, 10) };
        var w = Ui.Text(state.Word, 14.5, ink: state.Ink); (w.VerticalAlignment, w.Margin) = (VerticalAlignment.Center, new(20, 0, 0, 0)); DockPanel.SetDock(w, Dock.Right);
        d.Children.Add(w); d.Children.Add(Ui.Stack(Ui.Text(name, 14.5), Soft(text, 2)));
        return Ui.Stack(d, Ui.Rule());
    }
}

/// <summary>Uma linha por driver: como está, a versão instalada, a mais nova que se conhece e o que dá para fazer.</summary>
internal sealed class DriversHome : SimplePage
{
    private sealed record Item(string Area, string Name, string Maker, string State, string Ink, string Have, string Latest, int Rank, string? Button, Action? Go, string? Key = null, DriverOffer? Offer = null);
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3), _own = Soft("", 14);
    private readonly Button _look; private readonly StackPanel _list = new(), _past = new();
    private readonly Button _every; private readonly Flow _flow = new() { Margin = new(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, (TextBlock State, Flow Bar)> _live = []; private readonly System.Windows.Threading.DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private List<InstalledDriver>? _have; private string? _asking; private bool _all; private const string Everyone = "*";

    public DriversHome(MainWindow w) : base(w)
    {
        _look = Ui.Button("Procurar versões novas", () => _ = Updates.LookForDrivers(), "Procurar versões novas no Windows Update e na NVIDIA", "Main"); (_look.Height, _look.Padding) = (38, new(18, 0, 18, 0));
        _every = Ui.Button("Atualizar todos", () => { _asking = _asking == Everyone ? null : Everyone; Draw(); }, "Atualizar todos os drivers que têm versão nova", "Main"); (_every.Height, _every.Padding, _every.Margin) = (38, new(18, 0, 18, 0), new(10, 0, 0, 0));
        var both = Ui.Across(_look, _every); (both.VerticalAlignment, both.Margin) = (VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(both, Dock.Right);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite); AutomationProperties.SetName(_flow, "Andamento dos drivers");
        foreach (var x in new UIElement[] { Band(51, ["AMem", "ACpu"], new DockPanel { Children = { both, Ui.Stack(_title, _sub, _flow) } }), new FrameworkElement { Height = 18 }, _list, _own, _past }) Body.Children.Add(x);
        _title.Text = "Lendo os drivers";
        _tick.Tick += (_, _) => Head();
        Loaded += (_, _) => { Updates.Changed -= Changed; Updates.Changed += Changed; Updates.Moved -= Moved; Updates.Moved += Moved; Load(); }; Unloaded += (_, _) => { Updates.Changed -= Changed; Updates.Moved -= Moved; _tick.Stop(); };
    }
    /// <summary>Só o andamento: troca o texto e a barra no lugar, sem piscar.</summary>
    private void Moved() => Dispatcher.BeginInvoke(() =>
    {
        foreach (var (k, (text, bar)) in _live) { if (Updates.State.TryGetValue(k, out var s)) { text.Text = s.Text; text.SetResourceReference(TextBlock.ForegroundProperty, s.Ink); } Bar(k, bar); }
        Head();
    });
    private static void Bar(string k, Flow bar) { var on = Updates.Percent.TryGetValue(k, out var p); bar.Visibility = on ? Visibility.Visible : Visibility.Collapsed; bar.Value = on ? p : 0; }
    private void Changed() => Dispatcher.BeginInvoke(async () => { if (!Updates.Running && !Updates.LookingDrivers) _have = await Task.Run(PresentDrivers.List); Draw(); });
    public override void Show(View v) { }
    private async void Load() { if (_have is null) { await Task.Run(Machine.Read); _have = await Task.Run(PresentDrivers.List); } Draw(); }

    private static string Day(DateOnly? d) => d is { } x ? x.ToString(Time.F("dd/MM/yyyy"), Time.Pt) : "sem data";
    /// <summary>A BIOS escreve mês/dia/ano.</summary>
    internal static string? BiosDay(string? s) => DateOnly.TryParseExact(s, "MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? Day(d) : s;
    private static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }
    private static string Maker(string s) => s.StartsWith("Advanced Micro", StringComparison.OrdinalIgnoreCase) ? "AMD" : s.StartsWith("Micro-Star", StringComparison.OrdinalIgnoreCase) ? "MSI" : s;

    private List<Item> Items(out int own)
    {
        var l = new List<Item>(); var looked = Updates.DriversWhen is not null; var board = Machine.Read().Board; own = 0;
        var done = new HashSet<string>();
        foreach (var g in _have!.GroupBy(d => (Area: Drivers.Area(d.Class), d.Provider, d.Device, d.Version)).Select(g => g.OrderByDescending(d => Drivers.Trouble(d.Problem) is not null).First()))
        {
            var area = Drivers.Area(g.Class); var offer = Updates.Drivers?.FirstOrDefault(o => o.For.Device == g.Device && done.Add(o.Offer.UpdateId)); var trouble = Drivers.Trouble(g.Problem);
            // Driver que vem com o Windows se atualiza com ele. Só aparece se tiver problema ou versão nova
            if (trouble is null && offer is null && (area is null || g.Provider.Length == 0 || g.Provider == "Microsoft")) { if (area is not null) own++; if (!_all || g.Version is null) continue; }
            var have = g.Version is { } ver ? $"{ver}\n{Day(g.Date)}" : "–"; var maker = Maker(g.Provider);
            var nvidia = area == "Vídeo" && g.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);
            if (nvidia && Updates.CardInstalled is { } ci) have = $"{ci}\n{Day(g.Date)}";
            // O monitor funciona igual com o driver do Windows: oferece, sem chamar de pendência
            if (offer is not null && area == "Monitor" && trouble is null) l.Add(new(area, g.Device, maker, "Funcionando", "Acc", have, $"Opcional, do fabricante\n{Day(offer.Offer.Date)}", 2, "Atualizar", null, offer.Offer.UpdateId, offer));
            else if (offer is not null) l.Add(new(area ?? "Outros", g.Device, maker, trouble ?? "Tem versão nova", "Warn", have, $"No Windows Update\n{Day(offer.Offer.Date)}", 0, "Atualizar", null, offer.Offer.UpdateId, offer));
            else if (nvidia && Updates.Card is { } c && Updates.CardInstalled is { } inst && Nvidia.Newer(c.Version, inst)) l.Add(new(area!, g.Device, maker, trouble ?? "Tem versão nova", "Warn", have, $"{c.Version}\n{Day(c.Date)}", 0, c.File is null ? "Ver na NVIDIA" : "Atualizar", c.File is null ? () => Open(c.Page ?? Drivers.Site("NVIDIA")!) : null, Updates.CardKey));
            else
            {
                var site = Drivers.Site(g.Provider) ?? (board?.Maker is { } bm ? Drivers.Site(bm) : null);
                var latest = nvidia && Updates.Card is { } same ? $"{same.Version}\n{Day(same.Date)}" : !looked ? "Ainda não procurei" : Updates.Drivers is null ? "Não deu para procurar" : "Nada no Windows Update";
                l.Add(new(area ?? "Outros", g.Device, maker, trouble ?? (nvidia && Updates.Card is not null ? "Em dia" : "Funcionando"), trouble is null ? "Acc" : g.Problem == 22 ? "Ink2" : "Crit", have, latest, trouble is null || g.Problem == 22 ? 2 : 0, trouble is null && (nvidia && Updates.Card is not null || g.Provider == "Microsoft") ? null : "Ver no fabricante", site is null ? null : () => Open(site)));
            }
        }
        // Depois de instalar, a peça pode mudar de nome. O resultado continua na tela até a próxima procura
        foreach (var o in Updates.Drivers ?? []) if (!done.Contains(o.Offer.UpdateId) && Updates.State.ContainsKey(o.Offer.UpdateId))
            l.Add(new(Drivers.Area(o.For.Class) ?? "Outros", o.For.Device, Maker(o.For.Provider), "Tem versão nova", "Warn", o.For.Version is { } v ? $"{v}\n{Day(o.For.Date)}" : "–", $"No Windows Update\n{Day(o.Offer.Date)}", 0, "Atualizar", null, o.Offer.UpdateId, o));
        if (board is { BiosVersion: { } bios })
        {
            var site = Drivers.Site(board.Maker ?? "");
            l.Add(new("BIOS", board.Model is { } model ? $"BIOS, {model}" : "BIOS da placa-mãe", Maker(board.Maker ?? ""), "Instalada", "Ink2", $"{bios}\n{BiosDay(board.BiosDate) ?? "sem data"}", "Conferir no fabricante", 3, site is null ? null : "Abrir site da " + Maker(board.Maker!), site is null ? null : () => Open(site)));
        }
        return l;
    }

    private static readonly string[] Order = ["Vídeo", "Rede", "Som", "Bluetooth", "Placa-mãe", "Processador", "Discos", "USB", "Monitor", "Impressora", "Câmera", "Segurança", "Outros", "BIOS"];
    private List<Item> _items = [];
    private static bool Good(Item x) => x.Key is { } k && Updates.State.TryGetValue(k, out var s) && s.Ink == "Acc";
    /// <summary>O que o Lastro sabe instalar, tem versão nova e ainda não foi pedido. Driver opcional de monitor fica de fora.</summary>
    private static Item[] Todo(List<Item> l) => [.. l.Where(x => x is { Rank: 0, Go: null, Key: not null } && !Good(x) && !Updates.Waiting(x.Key!))];
    /// <summary>Título, frase e barra do topo: o que está acontecendo agora.</summary>
    private void Head()
    {
        var bad = _items.Count(x => x.Ink == "Crit"); var fresh = _items.Count(x => x.State == "Tem versão nova" && !Good(x)); var (total, over, good, pct) = Updates.Round;
        var many = $"{fresh} drivers têm versão nova"; var trouble = $"{bad} peças estão com problema no driver";
        _title.Text = Updates.LookingDrivers ? "Procurando versões novas"
            : Updates.Running ? total == 1 ? "Atualizando o driver" : $"Atualizando {Math.Min(over + 1, total)} de {total} drivers"
            : total > 0 ? good == total ? total == 1 ? "Driver atualizado" : $"{total} drivers atualizados" : good == 0 ? total == 1 ? "O driver não foi atualizado" : "Nenhum driver foi atualizado" : $"{good} de {total} drivers atualizados"
            : bad > 0 ? bad == 1 ? "1 peça está com problema no driver" : trouble : fresh > 0 ? fresh == 1 ? "1 driver tem versão nova" : many : "Todos os drivers estão funcionando";
        var spent = (int)Math.Max(0, (DateTime.Now - Updates.LookStarted).TotalSeconds);
        _sub.Text = Updates.LookingDrivers ? (Updates.WindowsAnswered ? "O Windows Update já respondeu. Falta a NVIDIA." : Updates.CardAnswered && Updates.Card is not null ? "A NVIDIA já respondeu. Falta o Windows Update." : "Perguntando ao Windows Update.") + $" Costuma levar menos de 1 minuto. Procurando há {spent} s."
            : Updates.Running ? $"{pct} % do total. Pode usar o PC e trocar de tela, mas não desligue agora."
            : total > 0 ? Updates.Restart ? "Reinicie o PC para terminar." : good == total ? "Pronto. Não precisa reiniciar." : "O motivo está ao lado de cada um."
            : Updates.DriversWhy is { } why ? why + "." : Updates.DriversWhen is { } t ? $"Procurei às {t:HH:mm} no Windows Update{(Updates.Card is not null ? " e na NVIDIA" : "")}. Os fabricantes podem ter versões que não estão lá." : "Procurar usa a internet. Nada é instalado sem você clicar.";
        var on = Updates.LookingDrivers || Updates.Running; _flow.Visibility = on ? Visibility.Visible : Visibility.Collapsed; _flow.Value = Updates.Running ? pct : null;
        _look.Content = Updates.LookingDrivers ? "Procurando" : "Procurar versões novas"; _look.IsEnabled = !on && Updates.Installing is null; _every.IsEnabled = !Updates.LookingDrivers;
        if (Updates.LookingDrivers && IsLoaded) _tick.Start(); else _tick.Stop();
    }
    private void Draw()
    {
        if (_have is null) return;
        var l = Items(out var own); _items = l; Head(); _live.Clear();
        var todo = Todo(l); _every.Visibility = todo.Length > 1 && !Updates.LookingDrivers ? Visibility.Visible : Visibility.Collapsed;
        if (_every.IsVisible || todo.Length > 1) _look.SetResourceReference(StyleProperty, typeof(System.Windows.Controls.Button)); else _look.SetResourceReference(StyleProperty, "Main");
        if (_asking == Everyone && todo.Length < 2) _asking = null;
        _list.Children.Clear();
        // Uma tabela só. O que pede atenção vem primeiro, com título próprio
        if (_asking == Everyone) _list.Children.Add(AskAll(todo));
        foreach (var g in l.GroupBy(x => Good(x) ? 1 : x.Rank == 0 ? 0 : 2).OrderBy(g => g.Key))
        {
            var head = Row(Ui.Text(g.Key == 0 ? "Precisam de você" : g.Key == 1 ? "Atualizados agora" : l.Exists(x => x.Rank == 0) ? "Os outros" : "Peça", 15.5), Ui.Text("Situação", 12.5, ink: "Ink2"), Ui.Text("Instalado", 12.5, ink: "Ink2"), Ui.Text("Versão mais nova", 12.5, ink: "Ink2"), null); head.Margin = new(0, 18, 0, 6);
            foreach (FrameworkElement e in head.Children) e.VerticalAlignment = VerticalAlignment.Bottom;
            _list.Children.Add(head); _list.Children.Add(Ui.Rule());
            foreach (var x in g.OrderBy(x => Array.IndexOf(Order, x.Area)).ThenBy(x => x.Name))
            {
                var (state, ink) = x.Key is { } k && Updates.State.TryGetValue(k, out var s) ? s : (x.State, x.Ink);
                Button? b = null;
                var ours = x.Go is null && x.Key is not null;
                if (x.Button is not null && (x.Go is not null || ours))
                {
                    var again = ours && Updates.State.TryGetValue(x.Key!, out var st) && st.Ink == "Warn" ? "Tentar de novo" : x.Button;
                    b = Ui.Button(again, x.Go ?? (() => { _asking = _asking == x.Key ? null : x.Key; Draw(); }), $"{again}: {x.Name}", ours && todo.Length < 2 ? "Main" : null);
                    if (ours && (Good(x) || Updates.Waiting(x.Key!))) b = null; else b.IsEnabled = !ours || !Updates.LookingDrivers && (Updates.Running || Updates.Installing is null);
                }
                var says = Ui.Text(state, 14, ink: ink, wrap: true); UIElement cell = says;
                if (ours) { var bar = new Flow { Margin = new(0, 6, 0, 0) }; Bar(x.Key!, bar); _live[x.Key!] = (says, bar); AutomationProperties.SetName(bar, x.Name); AutomationProperties.SetLiveSetting(says, AutomationLiveSetting.Polite); cell = Ui.Stack(says, bar); }
                var row = Row(Ui.Stack(Ui.Text(x.Name, 14.5, wrap: true), Soft(x.Maker.Length > 0 ? $"{x.Area}, {x.Maker}" : x.Area)), cell, Two(x.Have), Two(x.Latest), b); row.Margin = new(0, 9, 0, 9);
                _list.Children.Add(row);
                if (ours && _asking == x.Key) _list.Children.Add(Ask(x.Offer));
                _list.Children.Add(Ui.Rule());
            }
        }
        _own.Text = own > 0 || _all ? $"{(_all ? "Mostrando também" : "Mais")} {own} peças que usam o driver do próprio Windows. Elas se atualizam com ele." : "";
        if (_past.Children.Count == 0)
        {
            var b = Ui.Button("Mostrar todos", () => { }, "Mostrar também os drivers que vêm com o Windows"); b.Click += (_, _) => { _all = !_all; b.Content = _all ? "Mostrar só os principais" : "Mostrar todos"; Draw(); };
            var back = Ui.Button("Desfazer uma atualização", () => Open("devmgmt.msc"), "Abrir o Gerenciador de Dispositivos do Windows"); back.Margin = new(10, 0, 0, 0);
            var line = Ui.Across(b, back); line.Margin = new(0, 10, 0, 6); _past.Children.Add(line);
            _past.Children.Add(Soft("Para desfazer, o Windows abre o Gerenciador de Dispositivos: escolha a peça, Propriedades, Driver e Reverter driver. A BIOS nunca é instalada pelo Lastro."));
        }
    }
    private static Grid Row(UIElement name, UIElement state, UIElement have, UIElement latest, UIElement? action)
    {
        var g = new Grid();
        foreach (var w in new GridLength[] { new(2.2, GridUnitType.Star), new(1.2, GridUnitType.Star), new(1.1, GridUnitType.Star), new(1.2, GridUnitType.Star), new(164) }) g.ColumnDefinitions.Add(new() { Width = w });
        var i = 0;
        foreach (var e in new[] { name, state, have, latest, action }) { if (e is FrameworkElement f) { SetColumn(f, i); f.VerticalAlignment = VerticalAlignment.Center; if (i < 4) f.Margin = new(0, 0, 14, 0); else f.HorizontalAlignment = HorizontalAlignment.Right; g.Children.Add(f); } i++; }
        return g;
    }
    private static StackPanel Two(string s) { var p = s.Split('\n'); var t = Ui.Text(p[0], 13.5, wrap: true); return p.Length > 1 ? Ui.Stack(t, Soft(p[1])) : Ui.Stack(t); }
    private Border AskAll(Item[] all)
    {
        var fans = W.Cool is { } h && FansHome.Ours(h) > 0; bool Card(Item x) => x.Offer is null || x.Offer.For.Class.Equals("Display", StringComparison.OrdinalIgnoreCase);
        var go = all.Where(x => !fans || !Card(x)).ToArray(); var left = all.Length - go.Length;
        var yes = Ui.Button(Updates.Running ? "Pôr na fila" : "Instalar agora", () => { _asking = null; Updates.Enqueue(go.Where(x => x.Offer is not null).Select(x => x.Offer!), go.Any(x => x.Offer is null)); }, style: "Main"); yes.IsEnabled = go.Length > 0; var no = Ui.Button("Cancelar", () => { _asking = null; Draw(); }); no.Margin = new(10, 0, 0, 0);
        var line = Ui.Across(yes, no); line.Margin = new(0, 12, 0, 0); var list = Ui.Stack(); foreach (var x in go) list.Children.Add(Soft(x.Name, 4));
        var both = go.Any(x => x.Offer is null) && go.Any(x => x.Offer is not null);
        return Box(Ui.Stack(Ui.Text(go.Length == 1 ? "Instalar 1 driver?" : $"Instalar {go.Length} drivers, um depois do outro?", 14.5, wrap: true), list,
            Soft((left > 0 ? "O da placa de vídeo fica para depois: antes, volte as ventoinhas dela ao automático. " : "") + "Salve o que estiver fazendo. A tela, o som ou a internet podem piscar, e pode ser preciso reiniciar no fim."), Soft(both ? "O Windows vai pedir o seu Sim duas vezes: uma para os do Windows Update e outra para o da NVIDIA." : "O Windows vai pedir o seu Sim uma vez."),
            Soft((Updates.RestoreOn ? "Antes, o Lastro pede ao Windows um ponto de restauração, se não houver um das últimas 24 horas." : "A Restauração do Sistema está desligada neste PC, então não haverá ponto de restauração.") + " Ao instalar, você aceita os termos de cada fabricante."), line));
    }
    private Border Ask(DriverOffer? o)
    {
        var fans = (o is null || o.For.Class.Equals("Display", StringComparison.OrdinalIgnoreCase)) && W.Cool is { } h && FansHome.Ours(h) > 0;
        var go = Ui.Button(Updates.Running ? "Pôr na fila" : "Instalar agora", () => { _asking = null; Updates.Enqueue(o is null ? [] : [o], o is null); }, style: "Main"); go.IsEnabled = !fans; var no = Ui.Button("Cancelar", () => { _asking = null; Draw(); }); no.Margin = new(10, 0, 0, 0);
        var line = Ui.Across(go, no); line.Margin = new(0, 12, 0, 0);
        return Box(Ui.Stack(Ui.Text(o is null ? $"Instalar o driver {Updates.Card?.Version} da NVIDIA?" : $"Instalar {o.Offer.Title}?", 14.5, wrap: true),
            Soft(fans ? "Antes, volte as ventoinhas ao automático: o Lastro está no comando das da placa de vídeo." : $"Salve o que estiver fazendo. A tela, o som ou a internet podem piscar, e pode ser preciso reiniciar. O Windows vai pedir o seu Sim. {(o is null ? $"O arquivo{(Updates.Card?.Size is { } z ? $", de {z}," : "")} vem do site da NVIDIA e só é aberto se tiver a assinatura dela. Para voltar atrás, use Desfazer uma atualização." : Updates.RestoreOn ? "Antes, o Lastro pede ao Windows um ponto de restauração, se não houver um das últimas 24 horas." : "A Restauração do Sistema está desligada neste PC, então não haverá ponto de restauração.")} Ao instalar, você aceita os termos do fabricante.", 4), line), new(0, 2, 0, 14));
    }
}

/// <summary>Programas com versão nova, pelo winget. Nada se atualiza sozinho.</summary>
internal sealed class UpdatesHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3); private readonly Button _look, _every;
    private readonly StackPanel _list = new(), _done = new(); private readonly Flow _flow = new() { Margin = new(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    public UpdatesHome(MainWindow w) : base(w)
    {
        _look = Ui.Button("Procurar", () => _ = Updates.Look(), "Procurar programas com versão nova"); _every = Ui.Button("Atualizar todos", () => _ = Every(), style: "Main"); _every.Margin = new(10, 0, 0, 0);
        var both = Ui.Across(_look, _every); (both.VerticalAlignment, both.Margin) = (VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(both, Dock.Right);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        foreach (var x in new UIElement[] { Band(59, ["ACpu", "ATime"], new DockPanel { Children = { both, Ui.Stack(_title, _sub, _flow) } }), _list, _done }) Body.Children.Add(x);
        Loaded += (_, _) => { Updates.Changed -= Changed; Updates.Changed += Changed; Draw(); }; Unloaded += (_, _) => Updates.Changed -= Changed;
    }
    private void Changed() => Dispatcher.BeginInvoke(Draw);
    private static ProgramUpdate[] Waiting => [.. (Updates.Programs ?? []).Where(p => !Updates.Memory.Ignored.Contains(p.Id))];
    private static bool Done(ProgramUpdate p) => Updates.State.TryGetValue(p.Id, out var s) && s.Ink == "Acc";
    private async Task Every()
    {
        foreach (var p in Waiting.Where(p => !Done(p) && Winget.Care(p.Id) is null && p.Installed is not null)) await Updates.Install(p);
    }
    private void Draw()
    {
        var l = Waiting; var left = l.Count(p => !Done(p)); var busy = Updates.Looking || Updates.Installing is not null || Updates.Running; _flow.Visibility = Updates.Looking ? Visibility.Visible : Visibility.Collapsed; _flow.Value = null; AutomationProperties.SetName(_flow, "Procurando versões novas");
        _title.Text = Updates.Looking ? "Procurando versões novas" : Updates.NeedsTerms ? "Falta você aceitar os termos do catálogo" : Updates.ProgramsWhy is not null ? "Não deu para procurar" : Updates.Programs is null ? "Veja se há programas para atualizar" : left == 0 ? "Nenhum programa para atualizar" : left == 1 ? "1 programa tem versão nova" : $"{left} programas têm versão nova";
        _sub.Text = Updates.Looking ? "Costuma levar menos de 1 minuto." : Updates.NeedsTerms ? "O catálogo é da Microsoft. Os termos estão em aka.ms/microsoft-store-terms-of-transaction." : Updates.ProgramsWhy is { } w ? w + "." :
            Updates.When is { } t ? $"Procurei às {t:HH:mm} no catálogo oficial do winget, da Microsoft. Programas de fora dele não aparecem.{(Updates.Unread > 0 ? $" {Updates.Unread} não deram para ler." : "")}" : "Procurar usa a internet. Nada é instalado sem você clicar.";
        (_look.IsEnabled, _every.IsEnabled) = (!busy, !busy); if (l.Length == 0) _look.SetResourceReference(StyleProperty, "Main"); else _look.SetResourceReference(StyleProperty, typeof(System.Windows.Controls.Button)); _every.Visibility = left > 1 ? Visibility.Visible : Visibility.Collapsed;
        _list.Children.Clear();
        // Antes da primeira procura, a tela conta o que vai acontecer em vez de ficar vazia
        if (Updates.Programs is null && !Updates.Looking && !Updates.NeedsTerms && Updates.ProgramsWhy is null)
            foreach (var (n, what) in new[] { ("1. Você manda procurar", "O Lastro compara os seus programas com o catálogo oficial da Microsoft."), ("2. Aparece a lista", "Cada programa com a versão que você tem e a nova."), ("3. Você escolhe", "Atualiza um, todos ou nenhum. Dá para ignorar os que não interessam.") }) { _list.Children.Add(Ui.Stack(Ui.Text(n, 14.5, margin: new(0, 12, 0, 0)), Soft(what, 2), new FrameworkElement { Height = 12 })); _list.Children.Add(Ui.Rule()); }
        if (Updates.NeedsTerms) { var ok = Ui.Button("Aceitar os termos e procurar", () => _ = Updates.Look(true), style: "Main"); ok.HorizontalAlignment = HorizontalAlignment.Left; _list.Children.Add(ok); }
        foreach (var p in l)
        {
            var state = Updates.State.GetValueOrDefault(p.Id); var care = Winget.Care(p.Id); var terms = state.Text == Updates.Terms;
            var fans = p.Id.Equals("namazso.PawnIO", StringComparison.OrdinalIgnoreCase) && W.Cool is { } h && FansHome.Ours(h) > 0;
            var go = Ui.Button(terms ? "Aceitar e atualizar" : "Atualizar", () => _ = Updates.Install(p, terms), "Atualizar " + p.Name); go.IsEnabled = !busy && !Done(p) && !fans;
            var skip = Ui.Button("Ignorar", () => Updates.Ignore(p.Id, true), "Não mostrar mais " + p.Name, "Link"); skip.Margin = new(0, 0, 8, 0); skip.IsEnabled = Updates.Installing != p.Id;
            var right = Ui.Across(skip, go); right.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(right, Dock.Right);
            var text = Ui.Stack(Ui.Text(p.Name, 14.5), Soft($"{(p.Installed is { } v ? $"De {v} para {p.Available}" : $"Versão instalada desconhecida. A nova é {p.Available}")}", 2));
            if (state.Text is not null) { text.Children.Add(Ui.Text(state.Text, 13.5, ink: state.Ink, margin: new(0, 2, 0, 0), wrap: true)); if (Updates.Percent.TryGetValue(p.Id, out var pct)) { var bar = new Flow { Margin = new(0, 6, 16, 0), Value = pct }; AutomationProperties.SetName(bar, p.Name); text.Children.Add(bar); } } else if (care is not null) text.Children.Add(Soft(care + ".", 2));
            _list.Children.Add(new DockPanel { Children = { right, text }, Margin = new(0, 10, 0, 10) }); _list.Children.Add(Ui.Rule());
        }
        if (l.Length > 0) _list.Children.Add(Soft("Feche o programa e salve o seu trabalho antes. Alguns pedem o seu Sim de administrador. O winget não volta sozinho para a versão anterior.", 12));
        _done.Children.Clear();
        if (Updates.Memory.Ignored.Length > 0) { var b = Ui.Button(Updates.Memory.Ignored.Length == 1 ? "Mostrar de novo o programa ignorado" : $"Mostrar de novo os {Updates.Memory.Ignored.Length} ignorados", () => { foreach (var i in Updates.Memory.Ignored) Updates.Ignore(i, false); }); (b.HorizontalAlignment, b.Margin) = (HorizontalAlignment.Left, new(0, 14, 0, 0)); _done.Children.Add(b); }
        if (Updates.Memory.Done.Length == 0) return;
        _done.Children.Add(Title("O que já foi atualizado"));
        foreach (var n in Updates.Memory.Done.Take(12)) _done.Children.Add(PartsHome.Line(n.Name, $"{n.At.ToString(Time.F("d MMM, HH:mm"), Time.Pt)}. De {n.From ?? "versão desconhecida"} para {n.To}", (n.Text, n.Ok ? "Acc" : "Warn")));
    }
}

/// <summary>Cada programa com o seu plano de energia. Quem troca é o ícone ao lado do relógio.</summary>
internal sealed class RulesHome : SimplePage
{
    private readonly StackPanel _list = new(), _new = new(); private readonly TextBlock _note = Soft("", 14);
    private string? _exe; private string _plan = Keep; private int _priority, _cores;
    private const string Keep = "Não mudar";
    private static readonly string[] Priorities = [Keep, "Menor", "Maior", "Alta"], Halves = [Keep, "Só a primeira metade", "Só a segunda metade"];
    public RulesHome(MainWindow w) : base(w)
    {
        foreach (var x in new UIElement[] { Band(63, ["APower", "ACpu"], Ui.Text("Regras para cada programa", 26), Soft("Quando o programa abre, o Lastro muda o que você escolheu. O plano de energia volta quando ele fecha, e se você trocar o plano no meio, a sua escolha vale.", 3)), _note, _new, _list }) Body.Children.Add(x);
        Loaded += (_, _) => Draw();
    }
    public override void Show(View v) { }
    private static readonly Version Since = new(2, 1, 6);
    internal static string? Trouble(string what, string it, Version? since = null)
    {
        if (Machine.Sample) return null;
        var l = Process.GetProcessesByName("Lastro.Agent"); foreach (var p in l) p.Dispose();
        var exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lastro", "Lastro.Agent.exe");
        return !System.IO.File.Exists(exe) || !Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion, out var v) || v < (since ?? Since) ? $"{what} só começa a valer na próxima instalação completa do Lastro. Já dá para deixar pronto."
            : l.Length == 0 ? $"O ícone do Lastro ao lado do relógio está fechado. {it} só vale com ele aberto." : null;
    }
    private static string Say(PlanRule r, (Guid Id, string Name)[] plans)
    {
        var l = new List<string>(); if (r.Plan != Guid.Empty) l.Add(plans.FirstOrDefault(p => p.Id == r.Plan).Name is { } n ? "Plano " + n : "O plano escolhido não existe mais no Windows");
        if (r.Priority is > 0 and < 4) l.Add("Prioridade " + Priorities[r.Priority].ToLower(Time.Pt)); if (r.Cores is 1 or 2) l.Add(Halves[r.Cores] + " dos núcleos"); return string.Join(". ", l);
    }
    private void Draw()
    {
        var rules = PlanRules.Load(); var plans = PowerPlans.All(); _note.Text = Trouble("A regra", "A regra", new(2, 1, 8)) ?? "";
        _new.Children.Clear(); _list.Children.Clear();
        string[] names = [Keep, .. plans.Length > 1 ? plans.Select(p => p.Name) : []];
        // Só o nome do arquivo de quem está com janela aberta. O título nunca é lido
        string[] open = Machine.Sample ? Lang.English ? ["example-editor.exe", "example-game.exe"] : ["editor-exemplo.exe", "jogo-exemplo.exe"] : [.. Process.GetProcesses().Select(p => { using (p) try { return p.MainWindowHandle != 0 ? p.ProcessName + ".exe" : ""; } catch (InvalidOperationException) { return ""; } }).Where(x => PlanRules.Valid(x) && !x.StartsWith("Lastro", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Except(rules.Select(r => r.Exe), StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        if (open.Length > 0)
        {
            if (_exe is null || !open.Contains(_exe)) _exe = open[0]; if (!names.Contains(_plan)) _plan = Keep;
            var idle = Soft("", 10); AutomationProperties.SetLiveSetting(idle, AutomationLiveSetting.Polite);
            Button add = null!;
            void Warn()
            {
                add.IsEnabled = _plan != Keep || _priority != 0 || _cores != 0; idle.Visibility = _plan == Keep ? Visibility.Collapsed : Visibility.Visible; if (_plan == Keep) return;
                var (s, z) = PowerPlans.Idle(plans.First(p => p.Name == _plan).Id); idle.Text = PowerPlans.Tell(s, z); idle.SetResourceReference(TextBlock.ForegroundProperty, s == 0 && z == 0 ? "Ink2" : "Warn");
            }
            var a = Ui.Picker("Programa aberto agora", open, () => _exe!, x => _exe = x); var b = Ui.Picker("Plano de energia", names, () => _plan, x => { _plan = x; Warn(); });
            var c = Ui.Picker("Prioridade", Priorities, () => Priorities[_priority], x => { _priority = Array.IndexOf(Priorities, x); Warn(); }); var d = Ui.Picker("Núcleos do processador", Halves, () => Halves[_cores], x => { _cores = Array.IndexOf(Halves, x); Warn(); });
            add = Ui.Button("Criar regra", () => { PlanRules.Save([.. rules, new(_exe!, _plan == Keep ? Guid.Empty : plans.First(p => p.Name == _plan).Id, _priority, _cores)]); (_exe, _plan, _priority, _cores) = (null, Keep, 0, 0); Draw(); }, style: "Main");
            static StackPanel Named(string n, UIElement e) { var s = Ui.Stack(Soft(n), e); s.Margin = new(0, 0, 12, 8); foreach (FrameworkElement x in s.Children) x.HorizontalAlignment = HorizontalAlignment.Left; ((FrameworkElement)e).Margin = new(0, 4, 0, 0); return s; }
            _new.Children.Add(Title("Nova regra")); _new.Children.Add(new WrapPanel { Children = { Named("Programa", a), Named("Plano de energia", b), Named("Prioridade", c), Named("Núcleos", d) } }); if (!ProgramTuner.Halves) d.IsEnabled = false;
            _new.Children.Add(idle); add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new(0, 10, 0, 0); _new.Children.Add(add); Warn(); _new.Children.Add(Soft("A lista mostra os programas abertos agora. Abra o seu antes, se ele não aparecer. Prioridade maior faz o Windows atender esse programa primeiro. Limitar os núcleos ajuda alguns jogos e atrapalha outros: teste. Programas protegidos, como jogos com antitrapaça, podem recusar.", 12));
        }
        _list.Children.Add(Title("Suas regras"));
        if (rules.Length == 0) _list.Children.Add(Soft("Nenhuma ainda."));
        foreach (var r in rules)
        {
            var del = Ui.Button("Apagar", () => { PlanRules.Save([.. PlanRules.Load().Where(x => x != r)]); Draw(); }, "Apagar a regra de " + r.Exe); del.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(del, Dock.Right);
            _list.Children.Add(new DockPanel { Children = { del, Ui.Stack(Ui.Text(r.Exe, 14.5), Soft(Say(r, plans), 2)) }, Margin = new(0, 10, 0, 10) }); _list.Children.Add(Ui.Rule());
        }
        if (rules.Length > 1) _list.Children.Add(Soft("Com dois programas da lista abertos, vale o que está mais em cima.", 10));
    }
}

/// <summary>Quem não pode usar a internet, pelo Firewall do Windows.</summary>
internal sealed class BlockHome : SimplePage
{
    private readonly StackPanel _new = new(), _list = new(); private readonly TextBlock _said = Ui.Text("", 13.5, margin: new(0, 10, 0, 0), wrap: true);
    private string? _path; private bool _busy;
    public BlockHome(MainWindow w) : base(w)
    {
        AutomationProperties.SetLiveSetting(_said, AutomationLiveSetting.Polite);
        var tell = new DockPanel { Margin = new(0, 22, 0, 0) };
        var on = Ui.Switch("Avisar quando um programa usar a internet pela primeira vez", UserPrefs.Now.NetNotice, x => UserPrefs.Save(UserPrefs.Now with { NetNotice = x })); on.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(on, Dock.Right); tell.Children.Add(on);
        tell.Children.Add(Ui.Stack(Ui.Text("Avisar quando um programa usar a internet pela primeira vez", 14.5), Soft(RulesHome.Trouble("Este aviso", "Ele") ?? "Quem avisa é o ícone do Lastro ao lado do relógio.", 2)));
        foreach (var x in new UIElement[] { Band(67, ["ANet", "ADisk"], Ui.Text("Programas sem internet", 26), Soft("O bloqueio é do Firewall do Windows e vale mesmo com o Lastro fechado. Um clique desfaz.", 3)), _said, _list, _new, tell }) Body.Children.Add(x);
        Loaded += (_, _) => Draw();
    }
    public override void Show(View v) { }
    private async void Do(string path, bool block)
    {
        if (_busy) return;
        _busy = true; Say("Esperando o seu Sim", "Ink2"); _new.IsEnabled = _list.IsEnabled = false;
        var bad = await Firewall.Change(path, block); _busy = false; _new.IsEnabled = _list.IsEnabled = true;
        var name = System.IO.Path.GetFileName(path); Say(bad is not null ? bad + "." : block ? $"{name} está sem internet." : $"{name} voltou a ter internet.", bad is null ? "Acc" : "Warn"); Draw();
    }
    private void Say(string s, string ink) { _said.Text = s; _said.SetResourceReference(TextBlock.ForegroundProperty, ink); }
    private async void Draw()
    {
        var l = await Task.Run(Firewall.Read);
        string[] open = Machine.Sample ? [Lang.English ? @"C:\Example\example-editor.exe" : @"C:\Exemplo\editor-exemplo.exe"] : await Task.Run(() => Process.GetProcesses().Select(p => { using (p) try { return p.MainModule?.FileName ?? ""; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return ""; } }).Where(Firewall.Allowed).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        _list.Children.Clear(); _new.Children.Clear();
        if (l is null) { _list.Children.Add(Soft("O Firewall do Windows não respondeu.", 14)); return; }
        _list.Children.Add(Title("Bloqueados"));
        if (l.Count == 0) _list.Children.Add(Soft("Nenhum."));
        foreach (var b in l)
        {
            var free = Ui.Button("Liberar", () => Do(b.Path, false), "Liberar a internet de " + System.IO.Path.GetFileName(b.Path)); free.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(free, Dock.Right);
            _list.Children.Add(new DockPanel { Children = { free, Ui.Stack(Ui.Text(System.IO.Path.GetFileName(b.Path), 14.5), Soft(System.IO.File.Exists(b.Path) || Machine.Sample ? b.Path : "O programa não está mais nesta pasta. Se ele se atualizou, bloqueie de novo", 2)) }, Margin = new(0, 10, 0, 10) }); _list.Children.Add(Ui.Rule());
        }
        var names = open.Where(p => l.All(b => !b.Path.Equals(p, StringComparison.OrdinalIgnoreCase))).GroupBy(p => System.IO.Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First());
        if (names.Count == 0) return;
        if (_path is null || !names.ContainsKey(_path)) _path = names.Keys.First();
        var pick = Ui.Picker("Programa aberto agora", [.. names.Keys], () => _path!, x => _path = x); var go = Ui.Button("Bloquear", () => Do(names[_path!], true), style: "Main"); go.Margin = new(10, 0, 0, 0);
        _new.Children.Add(Title("Bloquear um programa")); _new.Children.Add(new WrapPanel { Children = { pick, go } }); _new.Children.Add(Soft("A lista mostra os programas abertos agora. O Windows pede o seu Sim. Programas do próprio Windows ficam de fora.", 8));
    }
}
