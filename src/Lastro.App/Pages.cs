using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Lastro.Contracts;

namespace Lastro.App;

internal abstract class Page(MainWindow w) : Grid
{
    protected readonly MainWindow W = w;
    /// <summary>Altura mínima. Abaixo dela a página rola.</summary>
    public virtual double Least => 640;
    /// <summary>A tela tem a própria rolagem e usa a margem direita da janela para a barra. Sem isso, a barra ficaria escondida fora do recorte.</summary>
    public virtual bool Rolls => false;
    public abstract void Show(View v);
    public virtual void Live(LiveReply? l) { }
    public virtual Need Needs => Need.All;
    /// <summary>Pede ao gravador o uso de cada núcleo, que só é lido enquanto alguém olha.</summary>
    public virtual bool WantsCores => false;
    /// <summary>Pede a velocidade de agora de cada aplicativo.</summary>
    public virtual bool WantsNet => false;
    public virtual void Net(NetNowReply? n) { }
    /// <summary>Pede temperaturas e ventoinhas de agora. O gravador lê mais depressa enquanto alguém olha.</summary>
    public virtual bool WantsHeat => false;
    public virtual void Heat(ThermalLive? h) { }
    /// <summary>A mesma leitura, sem pressa, para quem só mostra um resumo.</summary>
    public virtual void Calm(ThermalLive? h) { }
    /// <summary>De 0 a 1, o tempo ligado com leitura do que a tela mostra. Nulo: a da energia.</summary>
    public virtual double? Cover(View v) => null;
    public virtual void Tab(string name) { }
    public virtual void Leaving() { }
    /// <summary>Esc sem trecho escolhido. Verdadeiro se havia o que desfazer.</summary>
    public virtual bool Back() => false;
    /// <summary>Botão da própria tela, ao lado do período.</summary>
    public virtual UIElement? Tool => null;
    protected void Fill(UIElement e) => Children.Add(e);

    /// <param name="simple">A versão simples da tela, quando ela tem uma.</param>
    public static Page Make(string name, MainWindow w, bool simple = false) => name is "Peças" ? new PartsHome(w) : name is "Drivers" ? new DriversHome(w) : name is "Atualizar programas" ? new UpdatesHome(w) : name is "Energia por programa" ? new RulesHome(w) : name is "Bloquear internet" ? new BlockHome(w) : name is "Luzes" ? new LightsHome(w) : simple ? name switch
    {
        "Ventoinhas" => new FansHome(w), "Temperaturas" => new HeatHome(w), "Rede" => new NetHome(w), "Aplicativos" => new AppsHome(w), "Relatórios" => new PastHome(w), "Configurações" => new SettingsHome(w), _ => new StartPage(w),
    } : name switch
    {
        "Energia" => new EnergyPage(w), "Rede" => new NetworkPage(w), "Atividade" => new ActivityPage(w), "Aplicativos" => new AppsPage(w), "Sessões" => new SessionsPage(w), "Jogos" => new SessionsPage(w, games: true),
        "Hardware" => new HardwarePage(w), "Temperaturas" => new HeatPage(w), "Ventoinhas" => new FansPage(w), "Armazenamento" => new StoragePage(w), "Saúde do sistema" => new HealthPage(w), "Relatórios" => new ReportPage(w), "Configurações" => new SettingsPage(w),
        _ => new OverviewPage(w),
    };

    protected ChartBlock Block(string title, string sub, string unit, UIElement? link = null, bool select = true)
    {
        var c = new TimeChart { Unit = unit };
        if (select) c.Selected += W.Select;
        return new(title, sub, c, link);
    }

    protected static string Day(long utc) => Time.Local(utc) is var t && t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString(t.Year == DateTime.Today.Year ? Time.F("d MMM, HH:mm") : Time.F("d MMM yyyy"), Time.Pt);
    protected static string Ink(EventRow e) => e.Severity >= 2 ? "Crit" : e.Severity == 1 ? "Warn" : "Down";
    /// <summary>Pedido de desligar e atualização são detalhe, não acontecimento.</summary>
    protected static bool Worth(EventRow e) => e.Kind is not ("stop_request" or "update" or "clock");
    protected static T Pad<T>(T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new(l, t, r, b); return e; }

    /// <summary>A loja do Windows põe o código do produto na frente do nome.</summary>
    protected static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\b9[0-9A-Z]{11}-", "");

    /// <summary>A mesma mudança repetida em seguida vira uma linha só, com a conta.</summary>
    protected static (ChangeRow C, string Text)[] Changes(ChangeRow[] all)
    {
        var l = new List<(ChangeRow C, string Name, int N)>();
        foreach (var c in all)
            if (Change(c) is var t && l.Count > 0 && l[^1] is var last && last.Name == t && Math.Abs(last.C.UtcHi - c.UtcHi) < 600_000) l[^1] = (last.C, t, last.N + 1);
            else l.Add((c, t, 1));
        return [.. l.Select(x => (x.C, x.N > 1 ? $"{x.Name} ({x.N} vezes)" : x.Name))];
    }
    protected static string Change(ChangeRow c)
    {
        var name = c.Component switch
        {
            "gpu/driver" => "Driver de vídeo", "gpu/nome" => "Placa de vídeo", "gpu/limite" => "Limite de potência da GPU", "gpu/vram" => "Memória de vídeo", "cpu/nome" => "Processador", "cpu/nucleos" => "Processadores lógicos", "placa/nome" => "Placa-mãe", "placa/bios" => "BIOS",
            "windows/build" => "Compilação do Windows", "windows/versao" => "Versão do Windows", "ram/gb" => "Memória, GB", "disco/lista" => "Discos", "lastro/espera" => "Lastro: tempo até contar como sem ninguém", "driver" or "update" => "", _ => c.Component,
        };
        return name.Length == 0 ? Plain(c.New ?? c.Old ?? c.Component) : c.Old is { } o && c.New is { } n ? $"{name}: {o} → {n}" : $"{name}: {c.New ?? c.Old}";
    }

    protected static readonly (string Name, string Head, Func<AppRow, long?> V, Func<long, string> Text)[] Rankings =
    [
        ("CPU", "Tempo de CPU", a => a.CpuMs, v => Time.Ms(v)), ("GPU", "Tempo de GPU", a => a.GpuMs, v => Time.Ms(v)), ("Em uso", "Primeiro plano", a => a.FgMs, v => Time.Ms(v)),
        ("Lido", "Lido", a => a.ReadKib, v => Time.Bytes(v * 1024.0)), ("Gravado", "Gravado", a => a.WriteKib, v => Time.Bytes(v * 1024.0)),
        ("Memória", "Memória, máxima", a => a.RamMaxMib, v => v >= 1024 ? Time.N(v / 1024.0, 1) + " GB" : v + " MB"), ("Aberto", "Aberto", a => a.OpenMs, v => Time.Ms(v)),
    ];
}

/// <summary>Ranking curto de programas, com a medida à escolha e o resto somado em Outros.</summary>
internal sealed class Ranking : StackPanel
{
    private readonly StackPanel _list = new();
    private readonly TextBlock _head = Ui.Text("", 12, true, "Ink2");
    private readonly (string Name, string Head, Func<AppRow, long?> V, Func<long, string> Text)[] _by;
    private int _at, _rows = 5;
    private AppRow[] _apps = [];

    public Ranking(string title, (string, string, Func<AppRow, long?>, Func<long, string>)[] by, UIElement? link = null)
    {
        _by = by;
        var top = new DockPanel { Height = 28, Margin = new(0, 0, 0, 4) };
        var pick = Ui.Picker("Ordenar por", [.. _by.Select(b => b.Name)], () => _by[_at].Name, n => { _at = Array.FindIndex(_by, b => b.Name == n); Draw(); });
        DockPanel.SetDock(pick, Dock.Right);
        top.Children.Add(pick);
        var h = Ui.Head(title); h.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(h);
        Children.Add(top);
        var cols = new DockPanel { Height = 24 };
        _head.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_head, Dock.Right);
        cols.Children.Add(_head);
        var n = Ui.Text("Aplicativo", 12, true, "Ink2"); n.VerticalAlignment = VerticalAlignment.Center;
        cols.Children.Add(n);
        Children.Add(cols); Children.Add(Ui.Rule()); Children.Add(_list);
        if (link is FrameworkElement l) { l.Margin = new(-7, 8, 0, 0); Children.Add(l); }
    }

    protected override Size ArrangeOverride(Size s)
    {
        // Cabe quantos couberem, entre 4 e 14
        var rows = (int)Math.Clamp((s.Height - 118) / Ui.FactHeight, 3, 14);
        if (rows != _rows) { _rows = rows; Dispatcher.BeginInvoke(Draw); }
        return base.ArrangeOverride(s);
    }

    public void Show(AppRow[] a) { _apps = a; Draw(); }
    private void Draw()
    {
        var by = _by[_at];
        _head.Text = by.Head;
        _list.Children.Clear();
        var l = _apps.Where(a => by.V(a) > 0).OrderByDescending(a => by.V(a)).ToArray();
        foreach (var a in l.Take(_rows)) _list.Children.Add(Ui.Fact(a.Name, by.Text(by.V(a)!.Value)));
        if (l.Length > _rows && by.Name is not ("Memória" or "Aberto")) _list.Children.Add(Ui.Fact("Outros", by.Text(l.Skip(_rows).Sum(a => by.V(a)!.Value))));
        if (l.Length == 0) _list.Children.Add(Ui.Text("Nada medido neste período", ink: "Ink2", margin: new(0, 10, 0, 0)));
    }
}

internal sealed class EnergyPage : Page
{
    private static readonly Col[] PartCols = [new("Parte", false), new("Energia", false), new("Custo", true)];
    private readonly Kpi _now = new("Potência agora"), _sum = new("Energia medida"), _cost = new("Custo estimado"), _pc = new("PC inteiro, estimado");
    private readonly ChartBlock _chart;
    private readonly Table _parts = new();
    private readonly TextBlock _cover = Ui.Text("", ink: "Ink2");
    private readonly StackPanel _how = new();
    private View? _v;
    private string _source = "CPU + GPU";
    private double _peak;
    private LiveReply? _l;
    public override double Least => 656;
    public override Need Needs => Need.Before;

    public EnergyPage(MainWindow w) : base(w)
    {
        var pick = Ui.Picker("Medida do gráfico", ["CPU + GPU", "CPU", "GPU"], () => _source, s => { _source = s; if (_v is { } v) Show(v); Live(_l); });
        _cover.VerticalAlignment = VerticalAlignment.Center;
        var tariff = Ui.Button("Tarifa", () => w.Go("Configurações", "Energia e custo"));
        var daily = Pad(Ui.Button("Dia a dia", () => w.Go("Relatórios", "Dia a dia")), 0, 0, 8, 0); DockPanel.SetDock(daily, Dock.Right);
        DockPanel.SetDock(pick, Dock.Left); DockPanel.SetDock(tariff, Dock.Right);
        var bar = new DockPanel { Margin = new(0, 16, 0, 0) };
        bar.Children.Add(pick); bar.Children.Add(tariff); bar.Children.Add(daily); bar.Children.Add(Pad(_cover, 20, 0, 0, 0));
        _chart = Block("Potência", "Watts · média de cada ponto", "W");
        var low = Ui.Columns((1.5, Ui.Rows((0, Ui.Head("Para onde foi")), (1, _parts))), (0, Ui.VRule()), (1, Ui.Stack(Pad(Ui.Head("Origem e cálculo"), 0, 0, 0, 8), _how)));
        low.Margin = new(0, 14, 0, 8); low.Height = 212;
        Fill(Ui.Rows((0, bar), (0, Kpi.Line(_now, _sum, _cost, _pc)), (0, Ui.Rule()), (1, Pad(_chart, 0, 16, 0, 12)), (0, Ui.Rule()), (0, low)));
    }

    public override void Live(LiveReply? l)
    {
        _l = l;
        var w = _source switch { "CPU" => l?.CpuW, "GPU" => l?.GpuW, _ => l?.CpuW + l?.GpuW };
        _now.Set(w is null ? "–" : $"{w:0} W", _peak > 0 ? $"Pico observado {_peak:0} W" : "");
    }

    public override void Show(View v)
    {
        _v = v;
        var s = v.Sum;
        var (kwh, curve) = _source switch { "CPU" => (s.CpuKwh, v.S.CpuW), "GPU" => (s.GpuKwh, v.S.GpuW), _ => (v.Kwh, v.S.SumW) };
        // O pico do conjunto vem do máximo dentro de cada minuto. Nas partes, da média de cada ponto
        _peak = (_source == "CPU + GPU" ? v.S.SumHi : curve).Where(float.IsFinite).DefaultIfEmpty(0).Max();
        Live(_l);
        _cover.Text = v.Empty ? "Sem medidas neste período" : $"Cobertura {Time.N(s.Coverage * 100)} %  ·  Sensores da CPU e da placa de vídeo";
        _sum.Set(v.Empty ? "–" : (s.LowerBound ? "≥ " : "") + Time.Kwh(kwh), $"{v.Name} · média {Time.N(_source == "CPU + GPU" ? s.AvgW : curve.Where(float.IsFinite).Select(x => (double?)x).Average())} W", "Acc");
        _cost.Set(v.Empty ? "–" : View.Cost(kwh), v.MonthPace(kwh) is { } m ? $"Neste ritmo, {View.Cost(m)} no mês" : $"{UserPrefs.Now.Currency} {Time.N(UserPrefs.Now.Tariff, 2)}/kWh · só {_source}");
        _pc.Set(v.WholePc is { } pc ? Time.Kwh(pc) : "–", v.WholePc is { } pk ? $"{View.Cost(pk)} · {Time.N(UserPrefs.Now.RestW)} W de resto, fonte a {Time.N(UserPrefs.Now.Efficiency * 100)} %" : v.Empty ? "" : "Informe o resto do PC em Tarifa");
        _chart.Title = "Potência de " + _source;
        var old = _source switch { "CPU" => v.Before?.CpuW, "GPU" => v.Before?.GpuW, _ => v.Before?.SumW };
        Line[] lines = [new(v.HasBefore ? v.Name : "Medido", "APower", curve)];
        _chart.Show(v, v.HasBefore ? [.. lines, new(v.Period.BeforeName, "Ctl", old!, true)] : lines);
        _chart.Caption.Text = v.Gaps() + v.NoBefore;
        Row R(string n, double k) => new(n, new(n, n, "Ink"), new(v.Empty ? "–" : Time.Kwh(k), k), new(v.Empty ? "–" : View.Cost(k), k));
        _parts.Show(PartCols, [R("Processador", s.CpuKwh), R("Placa de vídeo", s.GpuKwh), R(s.AgentLostMs > 60_000 ? "Com alguém, ou sem saber" : "Com alguém usando", Math.Max(0, v.Kwh - s.AwayKwh)), R("Sem ninguém", s.AwayKwh)]);
        _how.Children.Clear();
        foreach (var t in new[]
        {
            "Contadores de energia do processador e da placa NVIDIA, lidos a cada 2 s.",
            $"Janela medida de {Time.Ms(s.OnMs - s.NoReadingMs)}.",
            "Não é o PC inteiro: monitor, placa-mãe, discos e perda da fonte ficam de fora.",
            s.BulkKwh > 0 ? $"{Time.Kwh(s.BulkKwh)} vieram de trechos sem leitura, pela diferença do contador." : "",
        }.Where(t => t.Length > 0)) _how.Children.Add(Ui.Text(t, ink: "Ink2", margin: new(0, 0, 0, 8), wrap: true));
    }
}

internal sealed class ActivityPage : Page
{
    private readonly Kpi _on = new("Ligado"), _use = new("Com alguém usando"), _away = new("Sem ninguém"), _waste = new("Energia sem ninguém");
    private readonly Lanes _lanes = new() { ShowTimes = true };
    private readonly Heat _heat = new();
    private readonly TextBlock _gap = Ui.Text("", 12, ink: "Ink2", margin: new(0, 8, 0, 0));
    private readonly Ranking _apps;
    private long _heatAt = long.MinValue / 2;
    public override double Least => 660;
    public override Need Needs => Need.Apps;

    public ActivityPage(MainWindow w) : base(w)
    {
        _apps = new("O que esteve na frente", [Rankings[2], Rankings[0], Rankings[1]], Ui.Link("Ver aplicativos", () => w.Go("Aplicativos")));
        var heat = new DockPanel();
        var h = Ui.Stack(Ui.Head("Uso por hora, últimos 7 dias"), Ui.Text("Quanto mais forte a cor, maior a parte da hora com alguém usando. Contorno vazio é hora sem registro.", 12.5, ink: "Ink2", margin: new(0, 2, 0, 12), wrap: true));
        DockPanel.SetDock(h, Dock.Top);
        heat.Children.Add(h); heat.Children.Add(_heat);
        var low = Ui.Columns((1.9, heat), (0, Ui.VRule()), (1, _apps)); low.Margin = new(0, 16, 0, 12);
        Fill(Ui.Rows((0, Kpi.Line(_on, _use, _away, _waste)), (0, Ui.Rule()), (0, Pad(Ui.Stack(Pad(Ui.Head("Linha do tempo"), 0, 0, 0, 10), _lanes, _gap), 0, 16, 0, 16)), (0, Ui.Rule()), (1, low)));
    }
    public override async void Show(View v)
    {
        var s = v.Sum;
        string P(long ms) => s.OnMs > 0 ? $"{Time.N(100.0 * ms / s.OnMs)} % do tempo ligado" : "";
        _on.Set(v.Empty ? "–" : Time.Ms(s.OnMs), s.AsleepMs > 60_000 ? "Suspenso por " + Time.Ms(s.AsleepMs) : v.Name);
        _use.Set(v.Empty ? "–" : Time.Ms(s.InputMs + s.PresentMs), P(s.InputMs + s.PresentMs), "Acc");
        _away.Set(v.Empty ? "–" : Time.Ms(s.AwayMs), "Sem entrada ou bloqueado");
        _waste.Set(v.Empty ? "–" : Time.Kwh(s.AwayKwh), v.Empty ? "" : View.Cost(s.AwayKwh) + " · CPU + GPU");
        _lanes.Show(v.S, v.From, v.To);
        _gap.Text = s.AgentLostMs >= 60_000 ? $"Por {Time.Ms(s.AgentLostMs)} o ícone da bandeja esteve fechado, e não dá para saber se havia alguém usando." : v.Gaps();
        _apps.Show(v.Apps);
        if (Environment.TickCount64 - _heatAt < 300_000) return;
        _heatAt = Environment.TickCount64;
        var first = DateTime.Today.AddDays(-6);
        SeriesReply? r = null;
        if (await W.Ask(async p => r = await p.SeriesAsync(new(Time.Utc(first), 600, 1008)))) _heat.Show(r!, first); else _heatAt = long.MinValue / 2;
    }
}

internal sealed class AppsPage : Page
{
    private static readonly Col[] Cols = [new("Aplicativo", false), new("Primeiro plano", true, 120), new("Tempo de CPU", true, 120), new("Tempo de GPU", true, 120), new("Lido", true, 96), new("Gravado", true, 96)];
    private static readonly Col[] Wide = [.. Cols, new("Memória, máxima", true, 124), new("Aberto", true, 96)];
    private static readonly Col[] Slim = Cols[..4];
    /// <summary>As colunas que cabem sem espremer o nome.</summary>
    private static Col[] Fits(double w) => w > 860 ? Wide : w > 0 && w < 640 ? Slim : Cols;
    private static readonly int[] Order = [2, 0, 1, 3, 4, 5, 6];
    private readonly Table _table = new();
    private readonly TextBox _find = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _count = Ui.Text("", ink: "Ink2"), _hint = Ui.Text("Buscar aplicativo", ink: "Ink2");
    private readonly StackPanel _side = new();
    private readonly Bars _bars = new();
    private string _kind = "Todos";
    private View? _v;
    private int _seq;
    public override Need Needs => Need.Apps;

    public AppsPage(MainWindow w) : base(w)
    {
        _find.TextChanged += (_, _) => { _hint.Visibility = _find.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; Draw(); };
        System.Windows.Automation.AutomationProperties.SetName(_find, "Buscar aplicativo");
        (_hint.IsHitTestVisible, _hint.VerticalAlignment, _hint.Margin) = (false, VerticalAlignment.Center, new(11, 0, 0, 0));
        var box = new Grid(); box.Children.Add(_find); box.Children.Add(_hint);
        var kind = Pad(Ui.Picker("Tipo", ["Todos", "Aplicativos", "Jogos", "Windows e serviços"], () => _kind, k => { _kind = k; Draw(); }), 10, 0, 0, 0);
        _count.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Margin = new(0, 16, 0, 10) };
        DockPanel.SetDock(_count, Dock.Right);
        bar.Children.Add(_count); bar.Children.Add(Ui.Across(box, kind));
        _table.SelectionChanged += (_, _) => { if (!_table.Refreshing) { _editing = false; Side(); } };
        _side.Width = 260;
        _table.SizeChanged += (_, e) => { if (Fits(e.PreviousSize.Width) != Fits(e.NewSize.Width)) Dispatcher.BeginInvoke(Draw); };
        System.Windows.Automation.AutomationProperties.SetName(_bars, "Tempo em primeiro plano ao longo do período");
        Fill(Ui.Rows((0, bar), (1, Pad(Ui.Columns((1, _table), (0, Ui.VRule()), (0, _side)), 0, 0, 0, 12))));
    }
    public override void Show(View v) { _v = v; Draw(); }

    private void Draw()
    {
        if (_v is not { } v) return;
        var l = v.Apps.Where(a => a.Name.Contains(_find.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) && _kind switch { "Aplicativos" => a.Kind is "app" or "ai", "Jogos" => a.Kind == "game", "Windows e serviços" => a.Kind is "system" or "service", _ => true }).ToArray();
        _count.Text = $"{l.Length} de {v.Apps.Length} · {v.Name}";
        Cell C(long? x, Func<long, string> f) => new(x is null or 0 ? "–" : f(x.Value), x);
        var cols = Fits(_table.ActualWidth);
        _table.Show(cols, l.Select(a => new Row(a.Id, [new(a.Name, a.Name, "Ink"), .. Order.Take(cols.Length - 1).Select(i => C(Rankings[i].V(a), Rankings[i].Text))])), 2);
        if (!_editing) Side();
    }

    private void Side()
    {
        var seq = ++_seq;
        _side.Children.Clear();
        if (_v is not { } v || _table.SelectedItem is not Row r || v.Apps.FirstOrDefault(a => a.Id.Equals(r.Tag)) is not { } a)
        {
            _side.Children.Add(Ui.Head("Detalhes"));
            _side.Children.Add(Ui.Text("Escolha um aplicativo na lista.", ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
            return;
        }
        var total = v.Apps.Sum(x => x.CpuMs ?? 0);
        _side.Children.Add(Ui.Head(a.Name));
        _side.Children.Add(Ui.Text(a.Kind switch { "game" => "Jogo", "service" => "Serviço", "system" => "Windows", "ai" => "IA local", "unidentified" => "Sem nome", "other_account" => "Outra conta", _ => "Aplicativo" } + " · " + v.Name, 12.5, ink: "Ink2", margin: new(0, 2, 0, 12)));
        _side.Children.Add(Ui.Rule());
        foreach (var i in Order) _side.Children.Add(Ui.Fact(Rankings[i].Head, Rankings[i].V(a) is > 0 and var x ? Rankings[i].Text(x) : "–"));
        if (total > 0) _side.Children.Add(Ui.Fact("Parte da CPU usada", Time.N(100.0 * (a.CpuMs ?? 0) / total) + " %"));
        _side.Children.Add(Ui.Text(a.Kind == "unidentified" ? "Programas abertos enquanto o ícone da bandeja estava fechado, ou que ele não conseguiu nomear." : "Tempo de CPU soma os núcleos. Lido e gravado incluem arquivos, rede e outros dispositivos.", 12, ink: "Ink2", margin: new(0, 12, 0, 12), wrap: true));
        _side.Children.Add(Ui.Text("Em primeiro plano", 13, true, margin: new(0, 4, 0, 8)));
        _side.Children.Add(_bars);
        History(a, v, seq);
        if (a.Kind is not ("app" or "game" or "ai")) return;
        var edit = Ui.Button("Editar", () => Edit(a));
        var b = Ui.Button("Tornar privado", async () =>
        {
            var q = MessageBox.Show(W, $"{a.Name} deixa de aparecer com nome a partir de agora.\n\nApagar também o histórico dele? O que for apagado não volta.", "Tornar privado", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            if (q == MessageBoxResult.Cancel) return;
            if (await W.Ask(p => p.AskAsync<bool>(Op.AppPrivate, new AppPrivateRequest(a.Id, q == MessageBoxResult.Yes)))) { _table.SelectedItem = null; W.Load(); }
        });
        b.Margin = new(8, 0, 0, 0);
        _side.Children.Add(Pad(Ui.Across(edit, b), 0, 16, 0, 0));
    }

    private async void History(AppRow a, View v, int seq)
    {
        AppHistoryReply? h = null;
        long from = v.Sel?.From ?? v.From, to = v.Sel?.To ?? v.To;
        if (await W.Ask(async p => h = await p.AskAsync<AppHistoryReply>(Op.AppHistory, new AppHistoryRequest(a.Id, from, to))) && seq == _seq && h is not null) _bars.Show(from, to, h.StepS, h.StartUtcMs, h.FgMs);
    }

    /// <summary>Nome e tipo, no próprio painel.</summary>
    private void Edit(AppRow a)
    {
        ++_seq;
        _editing = true;
        _side.Children.Clear();
        _side.Children.Add(Pad(Ui.Head("Editar"), 0, 0, 0, 14));
        var name = new TextBox { Text = a.Name, MaxLength = 80 };
        System.Windows.Automation.AutomationProperties.SetName(name, "Nome do aplicativo");
        (string Text, string Kind)[] kinds = [("Aplicativo", "app"), ("Jogo", "game"), ("IA local", "ai")];
        var kind = a.Kind;
        _side.Children.Add(Ui.Text("Nome", 12, true, "Ink2", new(0, 0, 0, 4))); _side.Children.Add(name);
        _side.Children.Add(Ui.Text("Tipo", 12, true, "Ink2", new(0, 14, 0, 4)));
        var pick = Ui.Picker("Tipo", [.. kinds.Select(k => k.Text)], () => kinds.First(k => k.Kind == kind).Text, t => kind = kinds.First(k => k.Text == t).Kind); pick.HorizontalAlignment = HorizontalAlignment.Left;
        _side.Children.Add(pick);
        _side.Children.Add(Ui.Text("Vale para todo o histórico. Jogos entram na lista de partidas e nos totais de jogo.", 12, ink: "Ink2", margin: new(0, 12, 0, 16), wrap: true));
        void Done() { _editing = false; Side(); }
        var save = Ui.Button("Salvar", async () =>
        {
            var text = name.Text.Trim();
            if (text.Length == 0) { name.Focus(); return; }
            if (await W.Ask(p => p.AskAsync<bool>(Op.AppEdit, new AppEditRequest(a.Id, text == a.Name ? null : text, kind == a.Kind ? null : kind)))) { Done(); W.Load(); }
        });
        save.SetResourceReference(StyleProperty, "Main");
        _side.Children.Add(Ui.Across(save, Pad(Ui.Button("Cancelar", Done), 8, 0, 0, 0)));
        name.Focus(); name.SelectAll();
    }
    private bool _editing;
}

internal sealed class HealthPage : Page
{
    private static readonly Col[] Cols = [new("Quando", false, 130), new("Evento", false), new("Detalhe", false), new("Gravidade", true, 110)];
    private readonly Table _table = new() { None = "Nada neste período com esta gravidade" };
    private readonly TextBlock _count = Ui.Text("", ink: "Ink2"), _span = Ui.Text("", 12.5, ink: "Ink2"), _note = Ui.Text("", margin: new(0, 10, 0, 0), wrap: true);
    private readonly WrapPanel _ask = new() { Margin = new(0, 8, 0, 0) };
    private static readonly Col[] ChangeCols = [new("Quando", false, 130), new("Mudança", false)];
    private readonly Grid _lanes = new();
    private readonly StackPanel _before = new() { Margin = new(24, 0, 0, 0), Width = 330 };
    private readonly (TimeChart Chart, Func<SeriesReply, float[]> V, string Ink, string Name)[] _rows =
    [
        (new() { Lane = true, ShowTimes = false, Unit = "W" }, s => s.SumW, "APower", "CPU + GPU · W"), (new() { Lane = true, ShowTimes = false, Unit = Say.CUnit }, s => Say.DegreesOf(s.GpuC), "AGpu", "GPU · " + Say.CUnit),
        (new() { Lane = true, ShowTimes = false, Unit = "%" }, s => s.CpuPct, "ACpu", "CPU · %"), (new() { Lane = true, Unit = "Mbps" }, s => s.Rx, "ANet", "Rede · Mbps"),
    ];
    private string _level = "Só avisos";
    private View? _v;
    private long? _want;
    private int _seq;
    private readonly Button _pick;
    private readonly DockPanel _head = new() { Margin = new(0, 14, 0, 10) };
    public override double Least => _before.Visibility == Visibility.Visible ? 800 : 656; // a tabela de antes da queda precisa caber inteira
    public override Need Needs => Need.Events | Need.Changes;

    public HealthPage(MainWindow w) : base(w)
    {
        var level = _pick = Ui.Picker("Gravidade", ["Só avisos", "Todos os eventos", "Desligamentos inesperados", "Mudanças no sistema"], () => _level, l => { _level = l; Draw(); });
        var month = Pad(Ui.Button("Últimos 30 dias", () => w.Set(new("Últimos 30 dias"))), 10, 0, 0, 0);
        _count.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Margin = new(0, 16, 0, 12) };
        DockPanel.SetDock(_count, Dock.Right);
        bar.Children.Add(_count); bar.Children.Add(Ui.Across(level, month));
        for (var i = 0; i < _rows.Length; i++)
        {
            _lanes.RowDefinitions.Add(new() { Height = new(i == _rows.Length - 1 ? 1.35 : 1, GridUnitType.Star), MinHeight = i == _rows.Length - 1 ? 62 : 38 });
            var name = Ui.Text(_rows[i].Name, 12.5, ink: "Ink2", margin: new(0, 6, 0, 0));
            SetRow(name, i); _lanes.Children.Add(name);
            var c = _rows[i].Chart; c.Margin = new(108, 0, 0, 6); SetRow(c, i); _lanes.Children.Add(c);
        }
        _table.SelectionChanged += (_, _) => { if (!_table.Refreshing) Detail(); };
        _span.VerticalAlignment = VerticalAlignment.Bottom; DockPanel.SetDock(_span, Dock.Right);
        _head.Children.Add(_span); _head.Children.Add(Ui.Head("Antes e depois do evento"));
        Fill(Ui.Rows((0, bar), (1, _table), (0, Ui.Rule(8)), (0, _head), (1.1, Ui.Columns((1, _lanes), (0, _before))), (0, Pad(Ui.Stack(_note, _ask), 0, 0, 0, 12))));
    }

    public override void Tab(string l) { _level = l; ((TextBlock)((Panel)_pick.Content).Children[0]).Text = l; Draw(); }
    public override void Show(View v)
    {
        _v = v;
        if (W.TakeIncident() is { } id) { _want = id; Find(id); return; }
        Draw();
    }

    /// <summary>Abre a ocorrência pedida, mesmo que ela seja de outro dia.</summary>
    private async void Find(long id)
    {
        IncidentReply? r = null;
        if (await W.Ask(async p => r = await p.AskAsync<IncidentReply>(Op.Incident, new IncidentRequest(id))) && r is not null) W.ShowDay(r.UtcLo);
    }

    private void Draw()
    {
        if (_v is not { } v) return;
        if (_level == "Mudanças no sistema")
        {
            _head.Visibility = Visibility.Collapsed;
            var changes = Changes(v.Changes);
            _count.Text = changes.Length == 0 ? "Nenhuma mudança · " + v.Name : $"{changes.Length} {(changes.Length == 1 ? "mudança" : "mudanças")} · {v.Name}";
            _table.Show(ChangeCols, changes.Select((c, i) => new Row("m" + i, new(Day(c.C.UtcHi), c.C.UtcHi), new(c.Text, c.Text, "Ink"))), 0);
            Detail();
            return;
        }
        _head.Visibility = Visibility.Visible;
        var l = v.Events.Where(e => _level switch { "Só avisos" => e.Severity >= 1, "Todos os eventos" => true, _ => e.Kind == "crash" }).ToArray();
        _count.Text = l.Length == 0 ? "Nenhum evento · " + v.Name : $"{l.Length} {(l.Length == 1 ? "evento" : "eventos")} · {v.Name}";
        _table.Show(Cols, l.Select(e => new Row(e.Id, new(Day(e.UtcMs), e.UtcMs), new(e.Title, e.Title, "Ink"), new(e.Detail, e.Detail), new(e.Severity >= 2 ? "Crítico" : e.Severity == 1 ? "Aviso" : "Informação", e.Severity, Ink(e)))), 0);
        if (_want is { } id && l.FirstOrDefault(e => e.IncidentId == id) is { } hit) { _want = null; _table.SelectedItem = _table.Items.Cast<Row>().First(r => r.Tag!.Equals(hit.Id)); }
        else if (_table.SelectedItem is null && l.Length > 0) _table.SelectedIndex = 0;
        else if (l.Length == 0) Detail();
    }

    /// <summary>Sem medidas, a lista fica com o espaço dos gráficos.</summary>
    private void Lanes(bool on)
    {
        _lanes.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var row = (Grid)_lanes.Parent;
        ((Grid)row.Parent).RowDefinitions[GetRow(row)].Height = on ? new(1.1, GridUnitType.Star) : GridLength.Auto;
    }

    /// <summary>Médias nos últimos segundos e minutos antes da queda, com o que mais usava a CPU.</summary>
    private void Before(IncidentReply? i)
    {
        _before.Children.Clear();
        _before.Visibility = i is { HasContext: true } ? Visibility.Visible : Visibility.Collapsed; W.Refit();
        if (i is not { HasContext: true }) return;
        var g = new Grid();
        g.ColumnDefinitions.Add(new());
        for (var c = 0; c < 3; c++) g.ColumnDefinitions.Add(new() { Width = new(62) });
        void Put(int row, int col, string s, bool head = false)
        {
            var t = Ui.Text(s, head ? 12 : 12.5, head, col == 0 && !head ? "Ink" : "Ink2", new(0, 3, 0, 3));
            if (col > 0) t.HorizontalAlignment = HorizontalAlignment.Right;
            SetRow(t, row); SetColumn(t, col); g.Children.Add(t);
        }
        for (var r = 0; r <= i.Rows.Length; r++) g.RowDefinitions.Add(new() { Height = GridLength.Auto });
        foreach (var (s, c) in new[] { "Média antes da queda", "30 s", "2 min", "10 min" }.Select((s, c) => (s, c))) Put(0, c, s, true);
        for (var r = 0; r < i.Rows.Length; r++)
        {
            var x = i.Rows[r];
            Put(r + 1, 0, $"{x.Measure}, {x.Unit}");
            foreach (var (v, c) in new[] { x.S30, x.M2, x.M10 }.Select((v, c) => (v, c + 1))) Put(r + 1, c, Time.N(v, x.Unit is "GB" or "Mbit/s" ? 1 : 0));
        }
        _before.Children.Add(g);
        if (i.Apps.Length > 0) _before.Children.Add(Ui.Text("Mais CPU nos 2 min finais: " + string.Join(", ", i.Apps.Take(3).Select(a => a.Name)), 12, ink: "Ink2", margin: new(0, 6, 0, 0), wrap: true));
    }

    /// <summary>No instante do evento: quem estava na frente, o jogo, a carga, o que mudou na semana antes e o que costuma causar isso.</summary>
    private void Context(EventRow e, EventContext? c)
    {
        if (c is null) return;
        var lines = new List<UIElement>();
        void Fact(string n, string v, string ink = "Ink2") => lines.Add(Ui.Fact(n, v, ink));
        if (e.Count > 1 && e.FirstUtcMs is { } first) Fact("Repetições", $"{e.Count} vezes em {Time.Ms(Math.Max(1000, e.UtcMs - first))}", "Warn");
        if (c.FgApp is { } fg) Fact("Na frente", fg);
        if (c.Game is { } g) Fact("Jogo", g.AvgFps is { } fps ? $"{g.Name}, {fps:0} FPS" : g.Name);
        if (c.GpuC is not null || c.GpuW is not null) Fact("Placa de vídeo", string.Join(" · ", new[] { c.GpuC is { } t ? Say.C(t) : null, c.GpuW is { } w ? $"{w:0} W" : null }.Where(x => x is not null)));
        if (c.CpuPct is not null || c.CpuW is not null) Fact("Processador", string.Join(" · ", new[] { c.CpuPct is { } p ? $"{p:0} %" : null, c.CpuW is { } w ? $"{w:0} W" : null }.Where(x => x is not null)));
        if (c.SameKind30d > 0 && e.Severity >= 1) Fact("Nos 30 dias antes", $"{c.SameKind30d} {(c.SameKind30d == 1 ? "vez" : "vezes")} o mesmo tipo", c.SameKind30d >= 3 ? "Warn" : "Ink2");
        if (lines.Count == 0 && c.RecentChanges.Length == 0 && c.Hint is null) return;
        _before.Visibility = Visibility.Visible;
        if (inc(_before)) _before.Children.Add(Ui.Rule(10));
        _before.Children.Add(Ui.Text("No instante", 13, true, margin: new(0, 0, 0, 4)));
        foreach (var l in lines) _before.Children.Add(l);
        if (c.RecentChanges.Length > 0)
            _before.Children.Add(Ui.Text("Mudou na semana antes: " + string.Join("; ", c.RecentChanges.Select(Change).Distinct().Take(3)), 12, ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
        if (c.Hint is { } h) _before.Children.Add(Ui.Text(h, 12, ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
        static bool inc(Panel p) => p.Children.Count > 0;
    }

    private async void Detail()
    {
        var seq = ++_seq;
        _ask.Children.Clear();
        if (_table.SelectedItem is not Row row || _v?.Events.FirstOrDefault(e => e.Id.Equals(row.Tag)) is not { } e)
        {
            Lanes(false);
            _before.Visibility = Visibility.Collapsed;
            (_span.Text, _note.Text) = ("", _level == "Mudanças no sistema" ? "Peças, drivers, atualizações e versões, com o valor antigo e o novo quando o Lastro viu os dois." : "Nenhum evento para mostrar neste período. Escolha um período maior ou outra gravidade.");
            return;
        }
        long from = e.UtcMs - 10 * 60_000, to = e.UtcMs + 5 * 60_000;
        SeriesReply? s = null; IncidentReply? inc = null; EventContext? ctx = null;
        if (!await W.Ask(async p =>
        {
            s = await p.SeriesAsync(new(from, 2, 450));
            if (e.IncidentId is { } id) inc = await p.AskAsync<IncidentReply>(Op.Incident, new IncidentRequest(id));
            ctx = await p.AskAsync<EventContext>(Op.EventContext, new EventContextRequest(e.FirstUtcMs ?? e.UtcMs, e.Kind));
        }) || seq != _seq) return;
        var any = s!.SumW.Any(float.IsFinite) || s.CpuPct.Any(float.IsFinite);
        Lanes(any);
        Before(inc);
        Context(e, ctx);
        _span.Text = any ? "Janela de 15 minutos" : "";
        foreach (var r in _rows) { r.Chart.Moment = e.UtcMs; r.Chart.Show(from, to, s.Ground, [], new Line(r.Name, r.Ink, r.V(s))); }
        var off = inc is null ? "" : $" O PC voltou às {Time.Local(inc.UtcHi):HH:mm}, {Time.Ms(inc.UtcHi - inc.UtcLo)} depois do último sinal. Causa indeterminada.";
        _note.Text = $"{e.Title}, {Time.Local(e.UtcMs).ToString(Time.F("d 'de' MMMM, HH:mm:ss"), Time.Pt)}.{off}{(any ? "" : " O Lastro ainda não gravava nesse momento, então não há medidas de antes e depois.")}";
        if (inc is null) return;
        if (inc.Answer is { } a) { _ask.Children.Add(Ui.Text("Você viu: " + a switch { "went_black" => "apagou de vez", "froze" => "travou e você desligou", "outage" => "faltou luz", _ => "não sabe" }, bold: true)); return; }
        var q = Ui.Text("O que você viu?", bold: true, margin: new(0, 0, 14, 0)); q.VerticalAlignment = VerticalAlignment.Center;
        _ask.Children.Add(q);
        foreach (var (t, code) in new[] { ("Apagou de vez", "went_black"), ("Travou e eu desliguei", "froze"), ("Faltou luz", "outage"), ("Não sei", "unknown") })
            _ask.Children.Add(Pad(Ui.Button(t, async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.Answer, new AnswerRequest(inc.Id, code)))) { Detail(); W.Load(); } }), 0, 0, 8, 0));
    }
}
