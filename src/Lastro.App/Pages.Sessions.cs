using System.Windows;
using System.Windows.Controls;
using Lastro.Contracts;

namespace Lastro.App;

internal sealed partial class SessionsPage : Page
{
    private sealed record Session(long From, long To, string End, string Ink, bool Open);
    private static readonly Col[] Cols = [new("Começo", false), new("Fim", false), new("Duração", true, 110), new("Como terminou", false)];
    private static readonly Col[] GameCols = [new("Jogo", false), new("Começo", false, 130), new("Jogado", true, 84), new("FPS médio", true, 88), new("GPU, máxima", true, 100), new("Potência média", true, 116)];
    private static readonly Col[] SlimGames = GameCols[..4];
    private readonly Table _table = new() { None = "Nada neste período" };
    private readonly StackPanel _side = new() { Width = 300 }, _tabs;
    private readonly TextBlock _note = Ui.Text("", ink: "Ink2");
    private string _what = "PC ligado";
    private Session[] _all = [];
    private GameRow[] _games = [];
    private View? _v;
    private int _seq, _load;
    public override Need Needs => Need.None;

    /// <param name="games">A tela Jogos do menu: só as partidas, sem a aba de PC ligado.</param>
    public SessionsPage(MainWindow w, bool games = false) : base(w)
    {
        if (games) _what = "Jogos";
        _table.SelectionChanged += (_, _) => { if (!_table.Refreshing) Side(); };
        _note.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Margin = new(0, 16, 0, 10) };
        // Na tela Jogos, as abas são as partidas e as medições de benchmark. Em Sessões não há o que escolher
        _tabs = games
            ? Ui.Tabs("Jogos", ["Partidas", "Medições"], "Partidas", t => { _what = t == "Partidas" ? "Jogos" : t; _table.SelectedItem = null; if (_v is { } v) Show(v); })
            : new();
        DockPanel.SetDock(_tabs, Dock.Left);
        bar.Children.Add(_tabs); bar.Children.Add(Pad(_note, games ? 12 : 0, 0, 0, 0));
        // O detalhe rola sozinho: medição com comparação e anotação passa da altura da janela
        var side = new ScrollViewer { Content = _side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        Fill(Ui.Rows((0, bar), (1, Pad(Ui.Columns((1, _table), (0, Ui.VRule()), (0, side)), 0, 0, 0, 12))));
        Side();
    }
    public override void Tab(string t) => Ui.Pick(_tabs, t);

    public override async void Show(View v)
    {
        _v = v;
        var turn = ++_load;
        if (_what == "Medições") { await ShowBenches(v, turn); return; }
        if (_what == "Jogos")
        {
            GameRow[] g = [];
            if (!await W.Ask(async p => g = await p.AskAsync<GameRow[]>(Op.Games, new RangeRequest(v.From, v.To))) || turn != _load) return;
            _games = g;
            _note.Text = g.Length == 0 ? "Nenhum jogo em primeiro plano por 1 minuto ou mais neste período" : $"{g.Length} {(g.Length == 1 ? "partida" : "partidas")} · {Time.Ms(g.Sum(x => x.PlayedMs))} jogados · {Time.Kwh(g.Sum(x => x.Kwh))} em CPU e GPU";
            _table.Show(_table.ActualWidth is > 0 and < 600 ? SlimGames : GameCols, g.Select(x => new Row((x.AppId, x.FromUtcMs), new(x.Name, x.Name, "Ink"), new(Day(x.FromUtcMs), x.FromUtcMs), new(Time.Ms(x.PlayedMs), x.PlayedMs), new(x.AvgFps is { } f ? $"{f:0}" : "–", x.AvgFps), new(Say.C(x.GpuCMax), x.GpuCMax), new(x.AvgW is { } a ? $"{a:0} W" : "–", x.AvgW))), 1);
            Side();
            return;
        }
        EventRow[] ev = [];
        // Uma sessão pode ter começado antes do período
        if (!await W.Ask(async p => ev = await p.AskAsync<EventRow[]>(Op.Events, new RangeRequest(v.From - 14 * 86_400_000L, v.To))) || turn != _load) return;
        var l = new List<Session>();
        long? start = null;
        foreach (var e in ev.OrderBy(e => e.UtcMs))
        {
            if (e.Kind == "boot") { if (start is { } s) l.Add(new(s, e.UtcMs, "Fim não registrado", "Ink2", false)); start = e.UtcMs; }
            else if (e.Kind is "shutdown" or "crash" && start is { } s) { l.Add(new(s, e.UtcMs, e.Kind == "crash" ? e.Title : "Desligado normalmente", e.Kind == "crash" ? "Crit" : "Ink2", false)); start = null; }
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (start is { } o) l.Add(new(o, Math.Min(now, v.To), v.To >= now - 60_000 ? "Ligado agora" : "Continua depois do período", "Acc", true));
        _all = [.. l.Where(s => s.To > v.From)];
        _note.Text = "Cada vez que o PC ficou ligado, do início ao desligamento";
        _table.Show(Cols, _all.Select(s => new Row(s.From, new(Time.Local(s.From).ToString(Time.F("ddd, d MMM, HH:mm"), Time.Pt), s.From, "Ink"), new(s.Open ? "–" : Time.Local(s.To).ToString(Time.F("ddd, d MMM, HH:mm"), Time.Pt), s.To), new(Time.Ms(s.To - s.From), s.To - s.From), new(s.End, s.End, s.Ink))), 0);
        Side();
    }

    /// <summary>Aplicativos que agem como jogo e ainda não têm o rótulo. Um clique decide.</summary>
    private async Task Hints(int seq)
    {
        GameHint[] hints = [];
        if (!await W.Ask(async p => hints = await p.AskAsync<GameHint[]>(Op.GameHints)) || seq != _seq || hints.Length == 0) return;
        _side.Children.Add(Ui.Text("Parecem jogos", 14, true, margin: new(0, 24, 0, 4)));
        _side.Children.Add(Ui.Text("Ficaram na frente usando a placa de vídeo como um jogo. Marcados como jogo, entram nesta lista com as partidas antigas.", 12, ink: "Ink2", margin: new(0, 0, 0, 8), wrap: true));
        foreach (var h in hints)
        {
            _side.Children.Add(Ui.Text(h.Name, 13, true, margin: new(0, 8, 0, 0)));
            _side.Children.Add(Ui.Text($"{Time.Ms(h.FgMs)} na frente nos últimos 14 dias", 12, ink: "Ink2"));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 6, 0, 0) };
            row.Children.Add(Ui.Button("É jogo", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.AppEdit, new AppEditRequest(h.AppId, null, "game")))) W.Load(); }));
            row.Children.Add(Pad(Ui.Button("Não é", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.GameHintDismiss, new GameHintRequest(h.AppId)))) Side(); }, style: "Bare"), 8, 0, 0, 0));
            _side.Children.Add(row);
        }
    }

    private async void Side()
    {
        var seq = ++_seq;
        var tag = (_table.SelectedItem as Row)?.Tag;
        if (_what == "Medições") { BenchSide(seq, tag); return; }
        var games = _what == "Jogos";
        if (games && _games.FirstOrDefault(g => (g.AppId, g.FromUtcMs).Equals(tag)) is { } game) { Game(game); return; }
        if (games || _all.FirstOrDefault(s => s.From.Equals(tag)) is not { } s)
        {
            _side.Children.Clear();
            _side.Children.Add(Ui.Head("Detalhes"));
            _side.Children.Add(Ui.Text(games ? "Escolha uma partida na lista. Se um jogo não aparece aqui, marque-o como jogo em Aplicativos, no botão Editar." : "Escolha uma sessão na lista.", ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
            if (games) await Hints(seq);
            return;
        }
        SummaryReply? sum = null; AppRow[] apps = [];
        var q = new RangeRequest(s.From, s.To);
        if (!await W.Ask(async p => { sum = await p.AskAsync<SummaryReply>(Op.Summary, q); apps = await p.AskAsync<AppRow[]>(Op.Apps, q); }) || seq != _seq) return;
        _side.Children.Clear();
        _side.Children.Add(Ui.Head(Time.Local(s.From).ToString(Time.F("d 'de' MMMM, HH:mm"), Time.Pt)));
        _side.Children.Add(Ui.Text(s.End, 12.5, ink: s.Ink, margin: new(0, 2, 0, 12)));
        _side.Children.Add(Ui.Rule());
        Add("Duração", Time.Ms(s.To - s.From));
        if (sum!.OnMs == 0) { _side.Children.Add(Ui.Text("Sem medidas. O Lastro ainda não gravava.", ink: "Ink2", margin: new(0, 10, 0, 0), wrap: true)); return; }
        Add("Em uso", Time.Ms(sum.InputMs + sum.PresentMs));
        Add("Energia, CPU + GPU", Time.Kwh(sum.CpuKwh + sum.GpuKwh));
        Add("Rede", Time.Bytes(sum.RxB + sum.TxB));
        Add("CPU, média", Time.N(sum.CpuPct) + " %");
        Add("Memória, máxima", Time.N(sum.RamMaxMib / 1024, 1) + " GB");
        Add("GPU, máxima", Say.C(sum.GpuCMax));
        await Heat(s.From, s.To, seq);
        if (seq != _seq) return;
        _side.Children.Add(Ui.Text("Mais usados", 13, true, margin: new(0, 18, 0, 4)));
        foreach (var a in apps.Where(a => a.FgMs > 0).OrderByDescending(a => a.FgMs).Take(5)) Add(a.Name, Time.Ms(a.FgMs));
    }
    private void Add(string name, string value, string ink = "Ink2") => _side.Children.Add(Ui.Fact(name, value, ink));

    /// <summary>Máxima e média de cada peça no trecho. Só aparece o que foi medido nele.</summary>
    private async Task Heat(long from, long to, int seq)
    {
        if (await Say.Heat(W, from, to) is not { Facts.Count: > 0 } h || seq != _seq) return;
        _side.Children.Add(Ui.Text(h.Simulated ? "Temperaturas, máxima e média (simuladas)" : "Temperaturas, máxima e média", 13, true, margin: new(0, 18, 0, 4)));
        foreach (var (n, t) in h.Facts) Add(n, t);
        var go = Ui.Link("Ver em Temperaturas", () => { W.Set(Period.Days(Time.Local(from), Time.Local(to)), (from, to)); W.Go("Temperaturas", "Sensores"); }); go.Margin = new(-7, 6, 0, 0);
        _side.Children.Add(go);
    }

    /// <summary>Modo de apresentação do PresentMon, em palavras. O original fica entre parênteses para quem quer comparar.</summary>
    internal static string? PresentMode(string? m) => m switch
    {
        null or "" => null,
        "Hardware: Independent Flip" => "Direto, sem o compositor",
        "Hardware Composed: Independent Flip" => "Direto, em camada da placa",
        "Hardware: Legacy Flip" or "Hardware: Legacy Copy to front buffer" => "Tela cheia exclusiva",
        "Composed: Flip" => "Pelo compositor do Windows",
        _ when m.StartsWith("Composed", StringComparison.Ordinal) => "Pelo compositor, com cópia",
        _ => m,
    } is var t && t != m ? $"{t} ({m})" : m;

    private async void Game(GameRow g)
    {
        _side.Children.Clear();
        _side.Children.Add(Ui.Head(g.Name));
        _side.Children.Add(Ui.Text($"{Time.Local(g.FromUtcMs).ToString(Time.F("ddd, d MMM, HH:mm"), Time.Pt)} a {Time.Local(g.ToUtcMs):HH:mm}", 12.5, ink: "Ink2", margin: new(0, 2, 0, 12)));
        _side.Children.Add(Ui.Rule());
        Add("Em primeiro plano", Time.Ms(g.PlayedMs));
        if (g.AvgFps is { } fps)
        {
            Add("FPS médio", $"{fps:0}");
            Add("1 % baixo", g.Low1Fps is { } l1 ? $"{l1:0} FPS" : "poucos quadros");
            Add("0,1 % baixo", g.Low01Fps is { } l01 ? $"{l01:0} FPS" : "poucos quadros");
            Add("Engasgos", g.Stutters switch { null => "ritmo irregular, sem contagem", 0 => "nenhum", { } n => n.ToString(Time.Pt) }, g.Stutters > 0 ? "Warn" : "Ink2");
            if (PresentMode(g.PresentMode) is { } pm) Add("Como chegou à tela", pm);
        }
        Add("Energia, CPU + GPU", Time.Kwh(g.Kwh));
        Add("Custo estimado", View.Cost(g.Kwh));
        Add("Potência média", g.AvgW is { } a ? $"{a:0} W" : "–");
        Add("Uso da GPU, média", g.GpuPct is { } gp ? $"{gp:0} %" : "–");
        Add("Uso da CPU, média", g.CpuPct is { } cp ? $"{cp:0} %" : "–");
        Add("GPU, máxima", Say.C(g.GpuCMax));
        if (g.ThermalLimitMs > 1000) Add("Limitada pela temperatura", Time.Ms(g.ThermalLimitMs), "Warn");
        Add("Memória de vídeo, máxima", g.VramMaxMib is { } v ? Time.N(v / 1024, 1) + " GB" : "–");
        Add("Memória, máxima", g.RamMaxMib is { } m ? Time.N(m / 1024, 1) + " GB" : "–");
        var seq = _seq;
        await Heat(g.FromUtcMs, g.ToUtcMs, seq);
        if (seq != _seq) return;
        _side.Children.Add(Ui.Text("Os números são do PC inteiro enquanto o jogo estava na frente.", 12, ink: "Ink2", margin: new(0, 12, 0, 12), wrap: true));
        var b = Ui.Button("Ver nos gráficos", () => { W.Set(Period.Days(Time.Local(g.FromUtcMs), Time.Local(g.ToUtcMs)), (g.FromUtcMs, g.ToUtcMs)); W.Go("Hardware"); });
        b.HorizontalAlignment = HorizontalAlignment.Left;
        _side.Children.Add(b);
    }
}
