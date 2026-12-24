using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Painel: a pessoa escolhe os blocos e a ordem. Gráficos à esquerda, listas à direita, todos no mesmo período.</summary>
internal sealed class OverviewPage : Page
{
    /// <summary>Todos os blocos, na ordem de fábrica. Os quatro primeiros gráficos e listas aparecem ligados.</summary>
    public static readonly (string Name, bool Chart, bool On, string About)[] Blocks =
    [
        ("Temperaturas", true, true, "Processador, placa de vídeo e SSD"), ("Potência", true, true, "Processador e placa de vídeo, somados"), ("Uso", true, false, "Processador e placa de vídeo"),
        ("Rede", true, false, "O que entrou e saiu"), ("Atividade", true, true, "Ligado, em uso e sem ninguém"),
        ("Ventoinhas", false, true, "Rotação e velocidade de agora"), ("Resumo", false, true, "Quatro números do período, escolhidos em Configurações"), ("Aplicativos", false, true, "Quem mais usou"), ("Avisos", false, true, "O que pede atenção e os últimos eventos"),
    ];
    /// <summary>Números do resumo. A escolha fica em Configurações.</summary>
    private static readonly (string Name, string Title, Func<View, (string Value, string Sub, string Ink)> V)[] Cards =
    [
        ("Energia", "Energia · CPU + GPU", v => (Time.Kwh(v.Kwh), $"{View.Cost(v.Kwh)} · {v.Until}", "Acc")),
        ("Custo", "Custo · CPU + GPU", v => (View.Cost(v.Kwh), v.MonthPace(v.Kwh) is { } m ? $"Neste ritmo, {View.Cost(m)} no mês" : $"{Time.Kwh(v.Kwh)} · {v.Until}", "Acc")),
        ("PC inteiro, estimado", "PC inteiro, estimado", v => v.WholePc is { } k ? (Time.Kwh(k), $"{View.Cost(k)} · {v.Until}", "Acc") : ("–", "Informe o consumo em Configurações", "Ink2")),
        ("Rede", "Rede física", v => (Time.Bytes(v.Sum.RxB + v.Sum.TxB), $"↓ {Time.Bytes(v.Sum.RxB)}  ·  ↑ {Time.Bytes(v.Sum.TxB)}", "Ink2")),
        ("Em atividade", "Tempo em atividade", v => (Time.Ms(v.Sum.InputMs + v.Sum.PresentMs), $"Ligado por {Time.Ms(v.Sum.OnMs)}" + (v.Sum.AgentLostMs > 600_000 ? $", {Time.Ms(v.Sum.AgentLostMs)} sem saber" : ""), "Ink2")),
        ("Jogos", "Jogos", v => (v.Sum.GameMs < 1000 ? "–" : Time.Ms(v.Sum.GameMs), v.Apps.Where(a => a.Kind == "game" && a.FgMs > 0).MaxBy(a => a.FgMs) is { } g ? $"Mais jogado: {g.Name}" : "Nenhum na frente " + v.Until, "Ink2")),
        ("Saúde", "Saúde do sistema", Health),
        ("GPU, máxima", "GPU, máxima", v => (Say.C(v.Sum.GpuCMax), $"Uso médio {Time.N(v.Sum.GpuPct)} %", "Ink2")),
        ("Memória", "Memória em uso, média", v => (v.Sum.RamMib is { } r ? Time.N(r / 1024, 1) + " GB" : "–", $"Máximo {Time.N(v.Sum.RamMaxMib / 1024, 1)} GB", "Ink2")),
        ("Processador", "Uso do processador, médio", v => (Time.N(v.Sum.CpuPct) + " %", $"Máximo {Time.N(v.Sum.CpuPctMax)} % · {Time.N(v.Sum.CpuWMax)} W", "Ink2")),
    ];
    public static IEnumerable<string> CardNames => Cards.Select(c => c.Name);
    private static (string, string, string) Health(View v)
    {
        var bad = v.Events.Where(e => e.Severity >= 1).ToArray();
        return bad.Length == 0 ? ("Sem avisos", v.Name, "Ink2") : (bad.Length == 1 ? "1 incidente" : $"{bad.Length} incidentes", $"{bad[0].Title} · {Day(bad[0].UtcMs)}", "Warn");
    }
    private const string Cpu = "ACpu", Gpu = "AGpu", Ssd = "ADisk";

    private readonly Grid _host = new() { Margin = new(0, 6, 0, 10) };
    private readonly ChartBlock _heat, _power, _use, _net;
    private readonly Lanes _lanes = new() { ShowTimes = false };
    private readonly StackPanel _fans = new(), _sum = new(), _events = new(), _insights = new();
    private readonly Ranking _apps;
    private readonly Dictionary<string, FrameworkElement> _blocks = [];
    private readonly Dictionary<string, (TextBlock Value, TextBlock Sub)> _fanRows = [];
    private readonly Button _arrange;
    private string[] _shown;
    private View? _v;
    private ThermalLive? _h;
    private int _seq, _ins;

    public override UIElement? Tool => _arrange;
    public override Need Needs => Need.Apps | Need.Events | Need.Before;
    public override double Least
    {
        get
        {
            double wide = _shown.Sum(n => n == "Atividade" ? 116 : Chart(n) ? 190 : 0);
            double side = _shown.Sum(n => n switch { "Ventoinhas" => 40 + Ui.FactHeight * Math.Max(1, _fanRows.Count), "Resumo" => 40 + 4 * Ui.FactHeight, "Aplicativos" => 230, "Avisos" => 190, _ => 0 });
            return Math.Max(420, Math.Max(wide, side) + 20);
        }
    }
    private static bool Chart(string n) => Blocks.Any(b => b.Name == n && b.Chart);
    private static string[] Chosen() => UserPrefs.Now.Board is { Length: > 0 } b ? [.. b.Where(n => Blocks.Any(x => x.Name == n)).Distinct()] : [.. Blocks.Where(b => b.On).Select(b => b.Name)];

    public OverviewPage(MainWindow w) : base(w)
    {
        _heat = Block("Temperaturas", "", Say.CUnit); _power = Block("Potência", "", "W"); _use = Block("Uso", "", "%"); _net = Block("Rede", "", "Mbps");
        foreach (var c in new[] { _heat, _power, _use, _net }) c.Sub = "";
        _apps = new("Aplicativos", Rankings);
        _blocks["Temperaturas"] = _heat; _blocks["Potência"] = _power; _blocks["Uso"] = _use; _blocks["Rede"] = _net;
        _blocks["Atividade"] = Ui.Stack(Pad(Ui.Head("Atividade"), 0, 0, 0, 8), _lanes);
        _blocks["Ventoinhas"] = Ui.Stack(Pad(Ui.Head("Ventoinhas"), 0, 0, 0, 4), Ui.Rule(), _fans);
        _blocks["Resumo"] = Ui.Stack(Pad(Ui.Head("Resumo"), 0, 0, 0, 4), Ui.Rule(), _sum);
        _blocks["Aplicativos"] = _apps;
        _blocks["Avisos"] = Ui.Stack(Pad(Ui.Head("Avisos e eventos"), 0, 0, 0, 6), _insights, _events);
        _arrange = Ui.Button("Organizar", Arrange, "Escolher o que o painel mostra e em que ordem");
        _shown = Chosen();
        Fill(_host);
        Lay();
    }

    private void Lay()
    {
        foreach (var b in _blocks.Values) (b.Parent as Panel)?.Children.Remove(b);
        _host.Children.Clear();
        Grid Column(bool chart)
        {
            var rows = new List<(double, UIElement)>();
            foreach (var n in _shown.Where(n => Chart(n) == chart))
            {
                if (rows.Count > 0) rows.Add((0, Ui.Rule(10, 10)));
                rows.Add((n is "Atividade" or "Ventoinhas" or "Resumo" or "Avisos" ? 0 : 1, _blocks[n]));
            }
            return Ui.Rows([.. rows]);
        }
        bool left = _shown.Any(Chart), right = _shown.Any(n => !Chart(n));
        if (_shown.Length == 0) _host.Children.Add(Ui.Text("O painel está vazio. Use Organizar para escolher o que ele mostra.", ink: "Ink2"));
        else _host.Children.Add(left && right ? Ui.Columns((1.9, Column(true)), (0, Ui.VRule()), (1, Column(false))) : Column(left));
        TimeChart[] together = [.. new[] { _heat, _power, _use, _net }.Where(c => _shown.Any(n => _blocks[n] == c)).Select(c => c.Chart)];
        foreach (var c in together) c.Twins = [.. together.Where(o => o != c)];
        W.Refit();
    }

    // Organizar -------------------------------------------------------------------------------------
    private void Arrange()
    {
        var list = new StackPanel();
        var order = new List<string>([.. _shown, .. Blocks.Select(b => b.Name).Where(n => !_shown.Contains(n))]);
        var on = _shown.ToHashSet();
        void Apply()
        {
            _shown = [.. order.Where(on.Contains)];
            // Vazio de propósito não é o mesmo que nunca escolhido
            UserPrefs.Save(UserPrefs.Now with { Board = _shown.Length == 0 ? ["vazio"] : _shown });
            Lay();
            if (_v is { } v) Show(v);
        }
        void Draw(string? focus = null)
        {
            list.Children.Clear();
            foreach (var chart in new[] { true, false })
            {
                var part = order.Where(n => Chart(n) == chart).ToArray();
                list.Children.Add(Ui.Text(chart ? "Gráficos, à esquerda" : "Listas, à direita", 12, ink: "Ink2", margin: new(0, chart ? 0 : 12, 0, 4)));
                for (var i = 0; i < part.Length; i++)
                {
                    var (n, at) = (part[i], i);
                    Button Step(string glyph, string say, int by)
                    {
                        var b = Ui.Button(Ui.Icon(glyph, 9), () => { int a = order.IndexOf(n), c = order.IndexOf(part[at + by]); (order[a], order[c]) = (order[c], order[a]); Apply(); Draw(n + by); }, $"{say}: {n}", "Bare");
                        (b.Width, b.Height, b.Padding, b.IsEnabled, b.Tag) = (26, 26, new(0), at + by >= 0 && at + by < part.Length, n + by);
                        return b;
                    }
                    var row = new DockPanel { Height = 40, Width = 340 };
                    var move = Ui.Across(Step("\uE70E", "Mover para cima", -1), Step("\uE70D", "Mover para baixo", 1)); move.VerticalAlignment = VerticalAlignment.Center;
                    var sw = Ui.Switch(n, on.Contains(n), x => { if (x) on.Add(n); else on.Remove(n); Apply(); }); sw.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(sw, Dock.Right); DockPanel.SetDock(move, Dock.Right);
                    row.Children.Add(sw); row.Children.Add(move);
                    var names = Ui.Stack(Ui.Text(n), Ui.Text(Blocks.First(b => b.Name == n).About, 12, ink: "Ink2")); names.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(names);
                    list.Children.Add(row);
                }
            }
            if (focus is not null) Dispatcher.BeginInvoke(() => All(list).OfType<Button>().FirstOrDefault(b => focus.Equals(b.Tag) && b.IsEnabled)?.Focus());
        }
        Draw();
        var box = new Border { Padding = new(16, 14, 16, 14), CornerRadius = new(6), BorderThickness = new(1), Child = list };
        box.SetResourceReference(Border.BackgroundProperty, "Plot"); box.SetResourceReference(Border.BorderBrushProperty, "Ctl");
        KeyboardNavigation.SetTabNavigation(box, KeyboardNavigationMode.Cycle);
        var pop = new Popup { PlacementTarget = _arrange, Placement = PlacementMode.Bottom, VerticalOffset = 4, StaysOpen = false, AllowsTransparency = true, Child = box };
        box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { pop.IsOpen = false; _arrange.Focus(); e.Handled = true; } };
        pop.Opened += (_, _) => box.MoveFocus(new(FocusNavigationDirection.First));
        box.SetResourceReference(FrameworkElement.LayoutTransformProperty, "Zoom");
        pop.IsOpen = true;
        static IEnumerable<UIElement> All(Panel p) => p.Children.OfType<UIElement>().SelectMany(c => c is Panel q ? All(q).Prepend(c) : [c]);
    }
    /// <summary>Só para as capturas.</summary>
    internal void Open() => Arrange();

    // Agora ------------------------------------------------------------------------------------------
    public override void Calm(ThermalLive? h)
    {
        var first = _h is null && h is not null;
        _h = h;
        Fans();
        if (first && _v is { } v) _ = Heat(v);
    }
    private void Fans()
    {
        var had = _fanRows.Count;
        var rows = new List<(string Key, string Name, string Value, string Sub, string Ink)>();
        if (_h is { } h)
        {
            var named = h.Sensors.Where(s => s.Key.Length > 0).ToDictionary(s => s.Key);
            foreach (var c in Arrangement.Ordered(h.Controls.OrderBy(Say.Control), UserPrefs.Now.FanOrder, c => c.Key))
            {
                if (h.Sensors.FirstOrDefault(s => s.Id == c.NameId) is { Hidden: true }) continue;
                rows.Add((c.Key, Say.Control(c), c.RpmNow is { } r ? r == 0 ? "Parada" : Time.N(r) + " RPM" : "–", c.Mode is ChannelState.Curve or ChannelState.Manual or ChannelState.Fault ? $"{Say.Mode(c.Mode)}  ·  {Say.Pct(c.DutyPct)}" : Say.Pct(c.DutyPct), Say.ModeInk(c.Mode)));
            }
            foreach (var s in h.Sensors.Where(s => s is { Kind: SensorKind.Rpm, Present: true, Hidden: false } && h.Controls.All(c => c.Rpm != s.Key)).OrderBy(s => s.Title))
                rows.Add((s.Key, s.Title, Say.V(s.Kind, s.Value), "", "Ink2"));
        }
        if (!rows.Select(r => r.Key).SequenceEqual(_fanRows.Keys))
        {
            _fans.Children.Clear(); _fanRows.Clear();
            foreach (var r in rows) _fanRows[r.Key] = Line(_fans, r.Name);
            if (rows.Count == 0) _fans.Children.Add(Ui.Text(_h is null ? "Sem leitura de ventoinhas agora" : "Nenhuma ventoinha encontrada", ink: "Ink2", margin: new(0, 8, 0, 0)));
            if (had != _fanRows.Count) W.Refit();
        }
        foreach (var r in rows)
        {
            var (value, sub) = _fanRows[r.Key];
            (value.Text, sub.Text) = (r.Value, r.Sub);
            sub.SetResourceReference(TextBlock.ForegroundProperty, r.Ink);
        }
    }
    /// <summary>Nome à esquerda, explicação no meio, número à direita.</summary>
    private static (TextBlock Value, TextBlock Sub) Line(StackPanel at, string name)
    {
        TextBlock value = Ui.Text("–"), sub = Ui.Text("", 12, ink: "Ink2", margin: new(12, 0, 0, 0)), title = Ui.Text(name);
        (value.MinWidth, value.TextAlignment, title.TextTrimming) = (86, TextAlignment.Right, TextTrimming.CharacterEllipsis);
        var d = new Trio(title, sub, value) { Height = Ui.FactHeight - 1, ClipToBounds = true };
        at.Children.Add(d); at.Children.Add(Ui.Rule());
        return (value, sub);
    }

    // Período ----------------------------------------------------------------------------------------
    public override void Show(View v)
    {
        _v = v;
        ++_seq;
        void Put(ChartBlock c, string caption, params Line[] l) { c.Show(v, l); c.Caption.Text = caption; }
        Line[] watt = [new(v.HasBefore ? v.Name : "Processador e placa de vídeo", "APower", v.S.SumW)];
        // O desligado do período aparece uma vez, no gráfico de cima
        var gaps = v.Gaps() + v.NoBefore; var first = _shown.FirstOrDefault(n => Chart(n) && n != "Atividade");
        string Cap(string n) => n == first ? gaps : "";
        Put(_power, Cap("Potência"), v.HasBefore ? [.. watt, new(v.Period.BeforeName, "Ctl", v.Before!.SumW, true)] : watt);
        Put(_use, Cap("Uso"), new("Processador", Cpu, v.S.CpuPct), new("Placa de vídeo", Gpu, v.S.GpuPct));
        Put(_net, Cap("Rede"), new("Baixado", "ANet", v.S.Rx), new("Enviado", "ANet2", v.S.Tx));
        foreach (var c in new[] { _heat, _power, _use, _net }) c.Caption.Visibility = Cap(_blocks.First(b => b.Value == c).Key).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _heat.Caption.Text = Cap("Temperaturas");
        _ = Heat(v);
        _sum.Children.Clear();
        foreach (var (n, i) in UserPrefs.Now.ShownCards.Select((n, i) => (n, i)))
        {
            var card = Cards.FirstOrDefault(c => c.Name == n) is { Name: not null } x ? x : Cards.First(c => c.Name == UserPrefs.DefaultCards[i]);
            // Eventos vêm do Windows e existem mesmo sem medidas
            var (value, sub, ink) = v.Empty && card.V != Health ? ("–", "Sem medidas", "Ink2") : card.V(v);
            var line = Line(_sum, card.Title);
            (line.Value.Text, line.Sub.Text) = (value, sub);
            line.Sub.SetResourceReference(TextBlock.ForegroundProperty, ink == "Acc" ? "Ink2" : ink);
        }
        _apps.Show(v.Apps);
        _lanes.Show(v.S, v.From, v.To);
        Events(v);
        _ = Insights(v);
    }

    /// <summary>A do processador vem do sensor, que o período não traz junto. As outras duas já vieram.</summary>
    private async Task Heat(View v)
    {
        if (!_shown.Contains("Temperaturas")) return;
        var turn = _seq;
        float[]? cpu = null;
        var hot = _h?.Sensors.Where(s => s is { Kind: SensorKind.Temperature, Present: true } && SensorGroup.Of(s.Key) == "cpu").OrderByDescending(s => s.Name.Contains("Tctl", StringComparison.Ordinal)).FirstOrDefault();
        if (hot is not null)
        {
            ThermalSeriesReply? r = null;
            if (!await W.Ask(async p => r = await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([hot.Id], v.S.FromUtcMs, v.S.StepS, v.S.N))) || turn != _seq) return;
            if (r!.Lines.FirstOrDefault() is { } l) cpu = Say.DegreesOf(SensorLine.Unpack(l.Mean));
        }
        List<Line> lines = [];
        if (cpu is not null) lines.Add(new("Processador", Cpu, cpu));
        lines.Add(new("Placa de vídeo", Gpu, Say.DegreesOf(v.S.GpuC)));
        lines.Add(new("SSD", Ssd, Say.DegreesOf(v.S.NvmeC)));
        _heat.Show(v, [.. lines]);
    }

    private void Events(View v)
    {
        _events.Children.Clear();
        if (v.Status.PendingIncident is { } id)
        {
            var b = Ui.Button("O PC parou sozinho. O que você viu?", () => W.OpenIncident(id)); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new(0, 0, 0, 8);
            b.SetResourceReference(Control.BorderBrushProperty, "Warn");
            _events.Children.Add(b);
        }
        foreach (var e in v.Events.Where(Worth).Take(v.Status.PendingIncident is null ? 3 : 1))
        {
            var row = Ui.Across(Dot(Ink(e)), Ui.Text(Day(e.UtcMs), ink: "Ink2", margin: new(0, 0, 10, 0)), Ui.Text(e.Title)); row.Height = 24;
            foreach (FrameworkElement x in row.Children) x.VerticalAlignment = VerticalAlignment.Center;
            _events.Children.Add(row);
        }
        if (_events.Children.Count == 0) _events.Children.Add(Ui.Text("Nenhum evento neste período", ink: "Ink2", margin: new(0, 2, 0, 0)));
    }
    private static Ellipse Dot(string ink) { var d = new Ellipse { Width = 7, Height = 7, Margin = new(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center }; d.SetResourceReference(Shape.FillProperty, ink); return d; }

    /// <summary>Avisos dos últimos 7 dias que a pessoa não descartou. No máximo dois, acima dos eventos.</summary>
    private async Task Insights(View v)
    {
        if (!_shown.Contains("Avisos")) return;
        var turn = ++_ins;
        InsightRow[] l = [];
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!await W.Ask(async p => l = await p.AskAsync<InsightRow[]>(Op.Insights, new RangeRequest(now - 7 * 86_400_000L, now + 1))) || turn != _ins) return;
        _insights.Children.Clear();
        foreach (var i in l.Where(i => i.Vote != -1).DistinctBy(i => i.Title).Take(2))
        {
            var title = new DockPanel();
            var dot = Dot(i.Severity >= 2 ? "Crit" : "Warn"); (dot.VerticalAlignment, dot.Margin) = (VerticalAlignment.Top, new(0, 6, 9, 0));
            title.Children.Add(dot);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(-7, 0, 0, 0) };
            row.Children.Add(Ui.Link("Ver", () => W.Go(i.Go)));
            void Vote(string text, int vote) => row.Children.Add(Ui.Button(text, async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.InsightVote, new InsightVote(i.Id, vote)))) _ = Insights(v); }, style: "Bare"));
            if (i.Vote is null) { Vote("Útil", 1); Vote("Dispensar", -1); }
            var body = Ui.Stack(Ui.Text(i.Title, 13, wrap: true), row);
            body.ToolTip = i.Text;
            title.Children.Add(body);
            _insights.Children.Add(title);
        }
    }
}
