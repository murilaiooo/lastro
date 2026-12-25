using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Temperaturas: o agora, o período e o que mais andava junto. Cada sensor escolhido guarda a sua cor.</summary>
internal sealed class HeatPage : Page
{
    private const int Slots = 6;
    private static readonly Col[] Wide = [new("No gráfico", false, 96), new("Sensor", false), new("Peça", false), new("Agora", true, 96), new("Mín. hist.", true, 84), new("Méd. hist.", true, 84), new("Máx. hist.", true, 84), new("Hora do pico", true, 120)];
    private static readonly Col[] Slim = [new("No gráfico", false, 96), new("Sensor", false), new("Agora", true, 88), new("Méd. hist.", true, 80), new("Máx. hist.", true, 80), new("Hora do pico", true, 110)];
    private static readonly Col[] RuleCols = [new("Alerta", false), new("Limite", true, 96), new("Durante", true, 90), new("Estado", true, 110)];
    internal static readonly Col[] EventCols = [new("Quando", false, 130), new("Tipo", false, 130), new("O que aconteceu", false), new("Durou", true, 90)];
    private static readonly (string Key, string Name)[] Groups = [("*cpu", "Processador, qualquer sensor"), ("*gpu", "Placa de vídeo, qualquer sensor"), ("*nvme", "SSD, qualquer sensor"), ("*board", "Placa-mãe, qualquer sensor")];

    private readonly ChartBlock _chart, _other;
    private readonly Table _table = new() { None = "Nenhum sensor respondeu" }, _events = new() { None = "Nada aconteceu neste período" }, _rules = new() { None = "Nenhum alerta criado" };
    private readonly StackPanel _tabs, _curve, _form = new() { Width = 320 }, _open = new();
    private readonly Button _with, _keep, _csv, _show, _organize, _showHidden, _tray;
    private readonly TextBox _find = new() { Width = 170 };
    private readonly TextBlock _hint = Ui.Text("Buscar sensor", ink: "Ink2"), _done = Ui.Text("", 12.5, ink: "Acc"), _empty = Ui.Text("", ink: "Ink2", margin: new(0, 10, 0, 10), wrap: true);
    private readonly Grid _sensors, _alerts;
    private readonly Border _strip = Parts.Strip();
    private readonly RowDefinition _otherRow;
    private string _part = "Sensores", _line = "Média", _beside = "Nada";
    private bool _hidden;
    private SensorRow[] Temps = [];
    private string[] _listed = [];
    private View? _v;
    private ThermalLive? _h;
    private Dictionary<long, SensorStat> _stats = [];
    private (long From, long To)? _statsRange;
    private Dictionary<long, SensorLine> _lines = [];
    private AlertRow[] _openAlerts = [];
    private readonly Button _setup;
    private long[] _pick = UserPrefs.Now.HeatShown is { Length: Slots } p ? p : [];
    private AlertRule[] _all = []; private string? _rule;
    private int _seq;

    public override double Least => _part == "Sensores" && _beside != "Nada" ? 940 : 640;
    public override Need Needs => Need.Before;
    public override bool WantsHeat => true;

    public HeatPage(MainWindow w) : base(w)
    {
        TimeChart main = new() { Unit = Say.CUnit, Fit = true }, below = new() { Unit = "W" };
        main.Selected += w.Select; below.Selected += w.Select; (main.Twins, below.Twins) = ([below], [main]);
        _curve = Ui.Tabs("Curva de temperatura", ["Média", "Máxima"], _line, c => { _line = c; Draw(); });
        _with = Ui.Picker("Mostrar junto, embaixo", ["Nada", "Potência", "Uso", "Ventoinhas"], () => _beside == "Nada" ? "Comparar com" : _beside, b => { _beside = b; Beside(); w.Refit(); if (_v is { } v) Show(v); });
        _keep = Ui.Button("Proteger trecho", Keep, "A limpeza do histórico não apaga este trecho");
        _with.Margin = new(16, 0, 0, 0); _keep.Margin = new(8, 0, 0, 0);
        _chart = new("Temperatura", Say.Degrees + " · arraste para escolher um trecho", main, Ui.Across(_curve, _with, _keep));
        _other = new("", "", below);

        _show = Ui.Button("Pôr no gráfico", Toggle);
        _setup = Ui.Button("Abrir assistente", () => W.Go("Ventoinhas", "Configurar"));
        _organize = Ui.Button("Organizar", Organize, "Organizar os sensores de temperatura");
        _showHidden = Ui.Button("Mostrar ocultos", () => { _hidden = !_hidden; List(); });
        _tray = Ui.Button("Pôr na bandeja", ToggleTray, "Alternar o ícone deste sensor ao lado do relógio");
        _csv = Ui.Button("Salvar CSV", Save, "Salvar as curvas do gráfico em CSV");
        foreach (var b in new[] { _show, _organize, _showHidden, _tray, _csv }) b.Margin = new(0, 0, 6, 4);
        (_hint.IsHitTestVisible, _hint.VerticalAlignment, _hint.Margin) = (false, VerticalAlignment.Center, new(11, 0, 0, 0));
        AutomationProperties.SetName(_find, "Buscar sensor");
        _find.TextChanged += (_, _) => { _hint.Visibility = _find.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; List(); };

        _table.SelectionChanged += (_, _) => { if (!_table.Refreshing) Buttons(); };
        _table.Opened += _ => Toggle();
        _table.SizeChanged += (_, e) => { if (e.PreviousSize.Width > 760 != e.NewSize.Width > 760) Dispatcher.BeginInvoke(List); };
        AutomationProperties.SetName(_table, "Sensores de temperatura no período");
        var tools = new WrapPanel { Margin = new(0, 8, 0, 4), MinHeight = 32 };
        tools.Children.Add(new Grid { Children = { _find, _hint }, Margin = new(0, 0, 8, 4) });
        foreach (var b in new[] { _show, _tray, _organize, _showHidden, _csv }) tools.Children.Add(b);
        _sensors = Ui.Rows((1.25, Pad(_chart, 0, 4, 0, 8)), (0, _other), (0, Ui.Rule()), (0, tools), (0, Ui.Text("Agora: leitura ao vivo. Histórico: período ou trecho selecionado; os resumos podem incluir dados nas bordas do intervalo.", 12, ink: "Ink2", wrap: true, margin: new(0, 0, 0, 6))), (1, _table), (0, _empty));
        _otherRow = _sensors.RowDefinitions[1];

        _rules.SelectionChanged += (_, _) => { if (!_rules.Refreshing) { _rule = (_rules.SelectedItem as Row)?.Tag as string; Form(); } };
        AutomationProperties.SetName(_rules, "Alertas"); AutomationProperties.SetName(_events, "Acontecimentos de temperatura e ventoinha");
        var add = Ui.Button("Novo alerta", New); add.HorizontalAlignment = HorizontalAlignment.Left;
        _alerts = Ui.Columns((1, Ui.Rows((0, _open), (0, Pad(add, 0, 4, 0, 8)), (1, _rules))), (0, Ui.VRule()), (0, _form)); _alerts.Margin = new(0, 0, 0, 12);

        _tabs = Ui.Tabs("Temperaturas", ["Sensores", "Alertas", "Acontecimentos"], _part, t => { _part = t; Part(); });
        _done.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetLiveSetting(_done, AutomationLiveSetting.Polite); DockPanel.SetDock(_done, Dock.Right);
        var bar = new DockPanel { Margin = new(0, 12, 0, 12) }; bar.Children.Add(_done); bar.Children.Add(_tabs);
        Fill(Ui.Rows((0, _strip), (0, bar), (1, new Grid { Children = { _sensors, _alerts, _events } })));
        Beside(); Part(); Buttons(); Form();
    }

    public override void Tab(string t) => Ui.Pick(_tabs, t);
    /// <summary>Só para as capturas.</summary>
    internal void With(string b) { _beside = b; Beside(); W.Refit(); if (_v is { } v) Show(v); }
    private void Beside()
    {
        var on = _beside != "Nada"; _other.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _otherRow.Height = on ? new(.9, GridUnitType.Star) : new(0); _other.Margin = new(0, 4, 0, 8);
    }
    private void Part()
    {
        foreach (var (e, n) in new (UIElement, string)[] { (_sensors, "Sensores"), (_alerts, "Alertas"), (_events, "Acontecimentos") }) e.Visibility = n == _part ? Visibility.Visible : Visibility.Collapsed;
        W.Refit();
        if (_v is { } v) Show(v);
    }
    private SensorRow? Chosen => (_table.SelectedItem as Row)?.Tag is long id ? _h?.Sensors.FirstOrDefault(s => s.Id == id) : null;

    // Agora ---------------------------------------------------------------------------------
    public override void Heat(ThermalLive? h)
    {
        var first = _h is null; _h = h;
        if (h is null)
        {
            Temps = [.. Temps.Select(s => s with { Value = null, Why = Quality.Missing })];
            _strip.Tell("Leituras de agora indisponíveis. O histórico continua na tela.", "Warn");
            List(); Open();
            return;
        }
        Temps = [.. h.Sensors.Where(s => s.Kind == SensorKind.Temperature)];
        var componentNeeded = !Temps.Any(s => s.Present && SensorGroup.Of(s.Key) is "cpu" or "board");
        _strip.Tell(h.Simulated ? "Placa simulada. Nenhum número desta tela é deste PC." : componentNeeded ? "Leitura de processador e placa-mãe indisponível. Veja as fontes e o componente de sensores no assistente." : null,
            h.Simulated ? "Warn" : "Edge", h.Simulated || !componentNeeded ? null : _setup);
        if (_pick.Length != Slots && Temps.Any(s => s.Present))
        {
            _pick = new long[Slots]; var i = 0;
            foreach (var g in new[] { "cpu", "gpu", "nvme", "board" }) if (Temps.FirstOrDefault(s => s.Present && SensorGroup.Of(s.Key) == g) is { } s) _pick[i++] = s.Id;
        }
        List(); Open();
        if (first && _v is { } v) Show(v);
    }

    // Período ------------------------------------------------------------------------------------
    public override async void Show(View v)
    {
        _v = v;
        var seq = ++_seq;
        long from = v.Sel?.From ?? v.From, to = v.Sel?.To ?? v.To;
        if (_statsRange is { } previous && previous != (from, to))
        {
            _stats.Clear(); _statsRange = null;
            List();
        }
        if (_part == "Acontecimentos")
        {
            ThermalEventRow[] ev = [];
            if (await W.Ask(async p => ev = await p.AskAsync<ThermalEventRow[]>(Op.ThermalEvents, new RangeRequest(from, to))) && seq == _seq) Events(_events, ev);
            return;
        }
        if (_part == "Alertas") { if (_all.Length > 0 || await W.Ask(async p => _all = await p.AskAsync<AlertRule[]>(Op.AlertRules))) if (seq == _seq) { Rules(); Form(); } return; }
        if (_h is null) return;
        SensorStat[] st = []; ThermalSeriesReply? now = null, old = null;
        var ids = _pick.Where(x => x > 0).ToArray();
        var fans = _beside == "Ventoinhas" ? Fans : [];
        var sel = Chosen is { } c && ids.Contains(c.Id) ? c.Id : ids.FirstOrDefault();
        if (!await W.Ask(async p =>
        {
            st = await p.AskAsync<SensorStat[]>(Op.ThermalStats, new ThermalStatsRequest([.. Temps.Select(s => s.Id)], from, to));
            if (ids.Length + fans.Length > 0) now = await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([.. ids, .. fans.Select(f => f.Id)], v.From, v.S.StepS, v.S.N));
            if (v.Before is { } b && sel > 0) old = await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([sel], b.FromUtcMs, v.S.StepS, v.S.N));
        }) || seq != _seq) return;
        _stats = st.ToDictionary(s => s.Id); _statsRange = (from, to);
        _lines = now?.Lines.ToDictionary(l => l.Id) ?? [];
        _before = old?.Lines.FirstOrDefault(); _resolution = now?.ResolutionS ?? 0;
        List(); Draw();
    }
    private SensorLine? _before; private int _resolution;
    private SensorRow[] Fans => [.. (_h?.Sensors ?? []).Where(s => s.Kind == SensorKind.Rpm && s.Present && !s.Hidden).Take(Slots)];

    private void Draw()
    {
        if (_v is not { } v) return;
        var l = new List<Line>(); var peak = _line == "Máxima";
        for (var i = 0; i < _pick.Length; i++)
        {
            if (_pick[i] == 0 || !_lines.TryGetValue(_pick[i], out var x)) continue;
            var name = _h?.Sensors.FirstOrDefault(s => s.Id == _pick[i]) is { } s ? Say.Full(s, Temps) : "Sensor";
            float[] mean = Say.DegreesOf(SensorLine.Unpack(x.Mean)), max = Say.DegreesOf(SensorLine.Unpack(x.Max));
            l.Add(new(name, $"S{i + 1}", peak ? max : mean, Also: peak ? mean : max, AlsoName: peak ? "média" : "máx."));
        }
        if (_before is { } b && l.Count > 0) l.Add(new($"{v.Period.BeforeName}, {(_h?.Sensors.FirstOrDefault(s => s.Id == b.Id) is { } bs ? Say.Full(bs, Temps) : "o mesmo")}", "Ink2", Say.DegreesOf(SensorLine.Unpack(peak ? b.Max : b.Mean)), true));
        _chart.Show(v, [.. l]);
        _keep.Visibility = v.Sel is null ? Visibility.Collapsed : Visibility.Visible;
        var each = Math.Max(v.S.StepS, _resolution);
        _chart.Caption.Text = l.Count == 0 ? "Escolha um sensor na lista e ponha no gráfico" : $"Um ponto a cada {(each < 60 ? $"{each} s" : each < 3600 ? $"{each / 60} min" : each < 86_400 ? $"{each / 3600} h" : "1 dia")}{(peak ? ", a leitura mais alta de cada um" : "")}";
        if (_beside == "Nada") return;
        Line[] o; string unit;
        switch (_beside)
        {
            case "Potência": (_other.Title, _other.Sub, unit) = ("Potência", "Watts, pelos contadores das peças", "W"); o = [new("Processador", "ACpu", v.S.CpuW), new("Placa de vídeo", "AGpu", v.S.GpuW)]; break;
            case "Uso": (_other.Title, _other.Sub, unit) = ("Uso", "Por cento da capacidade", "%"); o = [new("Processador", "ACpu", v.S.CpuPct), new("Placa de vídeo", "AGpu", v.S.GpuPct)]; break;
            default:
                (_other.Title, _other.Sub, unit) = ("Rotação das ventoinhas", "Rotações por minuto", "RPM"); var f = Fans;
                o = [.. f.Select((s, i) => _lines.TryGetValue(s.Id, out var x) ? new Line(s.Title, $"S{i + 1}", SensorLine.Unpack(x.Mean)) : null).OfType<Line>()]; break;
        }
        _other.Chart.Unit = unit;
        _other.Show(v, o);
        _other.Caption.Text = l.Count > 0 && o.Length > 0 ? Together(l[0], o) : "";
    }

    /// <summary>C4: correlação de Pearson entre a primeira temperatura e a linha de baixo que mais acompanha. Diz o número, nunca a causa.</summary>
    private static string Together(Line a, Line[] o)
    {
        (string, double)? best = null;
        foreach (var b in o) if (Pearson(a.V, b.V) is { } r && (best is null || Math.Abs(r) > Math.Abs(best.Value.Item2))) best = (b.Name, r);
        return best is { } x ? $"Correlação entre {a.Name} e {x.Item1}: {Time.N(x.Item2, 2)}. Vai de -1 a 1 e não diz qual causa qual" : "Poucos pontos em comum para comparar";
    }
    internal static double? Pearson(float[] a, float[] b)
    {
        double n = 0, sa = 0, sb = 0, aa = 0, bb = 0, ab = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) { if (!float.IsFinite(a[i]) || !float.IsFinite(b[i])) continue; double x = a[i], y = b[i]; n++; sa += x; sb += y; aa += x * x; bb += y * y; ab += x * y; }
        if (n < 30) return null;
        var d = Math.Sqrt(Math.Max(0, n * aa - sa * sa)) * Math.Sqrt(Math.Max(0, n * bb - sb * sb));
        return d < 1e-9 ? null : (n * ab - sa * sb) / d;
    }

    private void List()
    {
        var find = _find.Text.Trim(); var wide = _table.ActualWidth is 0 or > 760; var all = InOrder();
        var visible = all.Where(s => (!s.Hidden || _hidden) && $"{s.Title} {s.Hardware} {s.Name}".Contains(find, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        _listed = visible.Select(OrderId).ToArray();
        var rows = visible.Select(s =>
        {
            var st = _stats.GetValueOrDefault(s.Id); var slot = Array.IndexOf(_pick, s.Id);
            Cell T(double? v, string ink = "Ink2") => new(Say.C(v, 1), v, ink);
            Cell dot = slot < 0 ? new("", 99) : new("●  no gráfico", slot, $"S{slot + 1}"), name = new((s.Favorite ? "★ " : "") + Say.Full(s, all) + (s.Hidden ? " (oculto)" : ""), s.Title, "Ink"), now = s.Value is { } v ? T(v, "Ink") : new(s.Present ? Say.Why(s.Why) : "Fora do PC");
            Cell when = st is { } t && _v is { } view ? new(view.Clock(t.MaxUtcMs), t.MaxUtcMs) : new("–");
            return new Row(s.Id, wide ? [dot, name, new(Say.Piece(s), s.Hardware), now, T(st?.Min), T(st?.Mean), T(st?.Max), when] : [dot, name, now, T(st?.Mean), T(st?.Max), when]);
        }).ToArray();
        _table.Show(wide ? Wide : Slim, rows);
        var out_ = all.Count(s => s.Hidden);
        _showHidden.Content = _hidden ? $"Esconder ocultos ({out_})" : $"Mostrar ocultos ({out_})";
        _showHidden.Visibility = out_ > 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = rows.Length == 0 && find.Length > 0 ? $"Nenhum sensor com \"{find}\"." : "";
        _empty.Visibility = _empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Buttons();
    }
    private void Buttons()
    {
        var s = Chosen; var on = s is not null && _pick.Contains(s.Id);
        _show.Content = on ? "Tirar do gráfico" : "Pôr no gráfico"; _show.IsEnabled = s is not null && (on || _pick.Contains(0)); _show.ToolTip = s is not null && !on && !_pick.Contains(0) ? "Cabem seis sensores. Tire um antes" : null;
        ToolTipService.SetShowOnDisabled(_show, true);
        _organize.IsEnabled = s is not null || UserPrefs.Now.TemperatureOrder is { Length: > 0 };
        var pinned = s is not null && (UserPrefs.Now.TrayTemperatures ?? []).Contains(OrderId(s));
        _tray.Content = pinned ? "Tirar da bandeja" : "Pôr na bandeja";
        _tray.IsEnabled = pinned || s is { Present: true };
        _csv.IsEnabled = _lines.Count > 0;
    }

    private static string OrderId(SensorRow s) => s.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private SensorRow[] InOrder() => Arrangement.Ordered(Temps.OrderByDescending(s => s.Favorite)
        .ThenBy(s => SensorGroup.Of(s.Key)).ThenBy(s => s.Title), UserPrefs.Now.TemperatureOrder, OrderId);

    private void Organize()
    {
        var s = Chosen;
        var index = s is null ? -1 : Array.IndexOf(_listed, OrderId(s));
        Arrangement.Menu(_organize,
            (s?.Favorite == true ? "Tirar dos favoritos" : "Marcar como favorito", s is not null, () => { if (s is not null) Edit(new(s.Id, s.Alias, !s.Favorite, s.Hidden)); }),
            ("Renomear", s is not null, () => { if (s is not null) Parts.Prompt(_organize, "Nome deste sensor. Vazio volta ao original", s.Alias ?? "", "Salvar", n => Edit(new(s.Id, n.Length == 0 ? null : n, s.Favorite, s.Hidden))); }),
            (s?.Hidden == true ? "Reexibir" : "Ocultar", s is not null, () => { if (s is not null) Edit(new(s.Id, s.Alias, s.Favorite, !s.Hidden)); }),
            ("Mover para cima", index > 0, () => Move(-1)),
            ("Mover para baixo", index >= 0 && index < _listed.Length - 1, () => Move(1)),
            ("Restaurar ordem padrão", UserPrefs.Now.TemperatureOrder is { Length: > 0 }, () => SaveOrder(null)));
    }

    private void Move(int by)
    {
        if (Chosen is { } s) SaveOrder(Arrangement.Move(InOrder().Select(OrderId).ToArray(), _listed, OrderId(s), by));
    }
    private void SaveOrder(string[]? keys)
    {
        if (!UserPrefs.Save(UserPrefs.Now with { TemperatureOrder = keys })) { Told("Não deu para salvar a ordem"); return; }
        _table.ClearSort(); List();
    }

    private void ToggleTray()
    {
        if (Chosen is not { } s) return;
        var keys = UserPrefs.Now.TrayTemperatures ?? [];
        var key = OrderId(s);
        var has = keys.Contains(key);
        if (!has && !s.Present) return;
        if (!has && keys.Length >= UserPrefs.TrayTemperatureLimit) { Told($"A bandeja está no limite de {UserPrefs.TrayTemperatureLimit} sensores"); return; }
        string[] next = has ? keys.Where(k => k != key).ToArray() : [.. keys, key];
        if (!UserPrefs.Save(UserPrefs.Now with { TrayTemperatures = next })) { Told("Não deu para salvar a preferência"); return; }
        Told(has ? "Ícone removido" : "Ícone fixado. O Windows pode colocá-lo na área de ícones ocultos.");
        Buttons();
    }

    // Ações -------------------------------------------------------------------------------------
    private void Toggle()
    {
        if (Chosen is not { } s) return;
        var i = Array.IndexOf(_pick, s.Id);
        if (i >= 0) _pick[i] = 0; else if (Array.IndexOf(_pick, 0) is >= 0 and var free) _pick[free] = s.Id; else return;
        UserPrefs.Save(UserPrefs.Now with { HeatShown = [.. _pick] });
        List(); if (_v is { } v) Show(v);
    }
    private async void Edit(SensorEditRequest q)
    {
        if (!await W.Ask(p => p.AskAsync<bool>(Op.SensorEdit, q))) return;
        Temps = [.. Temps.Select(x => x.Id == q.Id ? x with { Alias = q.Alias, Favorite = q.Favorite, Hidden = q.Hidden } : x)];
        List(); Draw();
    }
    private async void Keep()
    {
        if (_v?.Sel is not { } s) return;
        var kept = false;
        if (await W.Ask(async p => kept = await p.AskAsync<bool>(Op.ThermalKeep, new RangeRequest(s.From, s.To)))) Told(kept ? "Trecho protegido da limpeza" : "Nada gravado neste trecho");
    }
    private async void Told(string s) { _done.Text = s; await Task.Delay(4000); if (_done.Text == s) _done.Text = ""; }
    private void Save()
    {
        if (_v is not { } v || _lines.Count == 0) return;
        var d = new Microsoft.Win32.SaveFileDialog { FileName = $"lastro-temperaturas-{Time.Local(v.From):yyyy-MM-dd}.csv", Filter = "CSV|*.csv" };
        if (d.ShowDialog(W) != true) return;
        var sensors = Temps.Concat(_h?.Sensors.Where(s => s.Kind != SensorKind.Temperature) ?? []).ToDictionary(s => s.Id);
        var cols = _lines.Where(l => sensors.ContainsKey(l.Key)).Select(l =>
        {
            var s = sensors[l.Key];
            float[] Values(byte[] body) => s.Kind == SensorKind.Temperature ? Say.DegreesOf(SensorLine.Unpack(body)) : SensorLine.Unpack(body);
            return (S: s, Mean: Values(l.Value.Mean), Min: Values(l.Value.Min), Max: Values(l.Value.Max), Cover: SensorLine.Unpack(l.Value.Cover));
        }).ToArray();
        var b = new StringBuilder("hora;hora_utc");
        foreach (var c in cols) { var n = $"{c.S.Title}, {c.S.Hardware}, {Say.Unit(c.S.Kind)}"; b.Append(';').AppendJoin(';', new[] { "média", "mínima", "máxima", "lido 0 a 1" }.Select(x => Parts.CsvText($"{n}, {x}"))); }
        b.Append("\r\n");
        for (var i = 0; i < v.S.N; i++)
        {
            var at = v.From + (long)i * v.S.StepS * 1000;
            b.Append(Time.Local(at).ToString("yyyy-MM-dd HH:mm:ss")).Append(';').Append(DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"));
            foreach (var c in cols) b.Append(';').AppendJoin(';', new[] { c.Mean, c.Min, c.Max, c.Cover }.Select(x => i < x.Length ? Parts.Csv(x[i]) : ""));
            b.Append("\r\n");
        }
        try { File.WriteAllText(d.FileName, b.ToString(), new UTF8Encoding(true)); Told("Salvo em " + Path.GetFileName(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Told("Não deu para salvar: " + e.Message); }
    }

    // Alertas ------------------------------------------------------------------------------------
    internal static void Events(Table t, ThermalEventRow[] ev) => t.Show(EventCols, ev.Select(e => new Row(e.Id, new(Time.Local(e.UtcMs).ToString(Time.F("d MMM, HH:mm:ss"), Time.Pt), e.UtcMs, "Ink"), new(Say.Event(e.Kind), e.Kind, e.Severity >= 2 ? "Crit" : e.Severity == 1 ? "Warn" : "Ink2"), new(e.Detail, e.Detail), e.EndUtcMs is { } z ? new(Time.Ms(z - e.UtcMs), z - e.UtcMs) : new("–"))), 0);

    private void Open()
    {
        var alerts = _h?.Alerts ?? [];
        if (_openAlerts.AsSpan().SequenceEqual(alerts)) return;
        _openAlerts = alerts;
        _open.Children.Clear();
        foreach (var a in alerts)
        {
            var d = new DockPanel { Margin = new(0, 6, 0, 6) };
            var b = a.Silenced ? (FrameworkElement)Ui.Text("Silenciado", ink: "Ink2") : Ui.Button("Silenciar por 1 h", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.SilenceAlert, new SilenceRequest(a.Rule, 60)))) Told("Silenciado por 1 hora"); }, "Silenciar por 1 hora: " + a.Text);
            b.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
            var i = Ui.Icon("", 14, a.Severity >= 2 ? "Crit" : "Warn"); i.Margin = new(0, 0, 10, 0); d.Children.Add(i);
            var t = Ui.Text($"{a.Text}, desde {Day(a.SinceUtcMs)}", wrap: true); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t);
            _open.Children.Add(d); _open.Children.Add(Ui.Rule());
        }
    }
    private string Target(AlertRule r) => Groups.FirstOrDefault(g => g.Key == r.Sensor).Name ?? (_h?.Sensors.FirstOrDefault(s => s.Key == r.Sensor) is { } s ? Say.Full(s, Temps) + (s.Kind == SensorKind.Rpm ? ", rotação" : s.Kind == SensorKind.Duty ? ", velocidade" : "") : "Sensor que não está no PC");
    private SensorKind KindOf(AlertRule r) => _h?.Sensors.FirstOrDefault(s => s.Key == r.Sensor)?.Kind ?? SensorKind.Temperature;
    private void Rules() => _rules.Show(RuleCols, _all.Select(r => new Row(r.Id, new(Target(r), Target(r), r.On ? "Ink" : "Ink2"),
        new(r.Kind switch { AlertKind.Above => $"≥ {Say.V(KindOf(r), r.Limit)}", AlertKind.Below => $"≤ {Say.V(KindOf(r), r.Limit)}", AlertKind.Stopped => "Parada", _ => "Sem leitura" }, r.Limit), new(Time.Span(TimeSpan.FromSeconds(r.ForS)), r.ForS),
        !r.On ? new("Desligado", 2) : _h?.Alerts.Any(a => a.Rule == r.Id || a.Rule.StartsWith(r.Id + ":", StringComparison.Ordinal)) == true ? new("Avisando", 0, "Warn") : new("De olho", 1, "Acc"))));

    private void New() { var r = new AlertRule("pessoa-" + Guid.NewGuid().ToString("N")[..8], AlertKind.Above, "*gpu", 85, 3, 60, 1); _rule = r.Id; Store([.. _all, r]); }
    private async void Store(AlertRule[] l)
    {
        var old = _all; _all = l;
        if (!await W.Ask(p => p.AskAsync<bool>(Op.SaveAlertRules, l))) _all = old; else Told("Alertas salvos");
        Rules(); if (_rule is { } r) _rules.Choose(r); Form();
    }
    private void Form()
    {
        _form.Children.Clear();
        if (_all.FirstOrDefault(r => r.Id == _rule) is not { } r)
        {
            _form.Children.Add(Ui.Head("Detalhes")); _form.Children.Add(Ui.Text("Escolha um alerta para mudar, ou crie um novo. Um alerta avisa uma vez e só volta a avisar depois que a medida se recuperar.", ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true)); return;
        }
        void Set(AlertRule n) => Store([.. _all.Select(x => x.Id == n.Id ? n : x)]);
        var kind = KindOf(r); var unit = Say.Unit(kind);
        var targets = Groups.Select(g => (g.Key, g.Name)).Concat((_h?.Sensors ?? []).Where(s => s.Present && !s.Hidden && s.Kind != SensorKind.Voltage).OrderBy(s => s.Kind).Select(s => (s.Key, Say.Full(s, _h!.Sensors) + (s.Kind == SensorKind.Temperature ? "" : s.Kind == SensorKind.Rpm ? ", rotação" : ", velocidade")))).ToArray();
        (AlertKind, string)[] kinds = kind == SensorKind.Rpm ? [(AlertKind.Below, "Abaixo de"), (AlertKind.Above, "Acima de"), (AlertKind.Stopped, "Parada"), (AlertKind.NoReading, "Sem leitura")] : [(AlertKind.Above, "Acima de"), (AlertKind.Below, "Abaixo de"), (AlertKind.NoReading, "Sem leitura")];
        _form.Children.Add(Ui.Head(Target(r)));
        _form.Children.Add(SettingsPage.Line("Ligado", "", Ui.Switch("Alerta ligado", r.On, x => Set(r with { On = x }))));
        _form.Children.Add(SettingsPage.Line("Sensor", "", Parts.Pick("Sensor do alerta", targets, r.Sensor, k => { var n = r with { Sensor = k }; var rpm = KindOf(n) == SensorKind.Rpm; if (rpm != (kind == SensorKind.Rpm)) n = rpm ? n with { Kind = AlertKind.Stopped, Limit = 0, ForS = 15 } : n with { Kind = AlertKind.Above, Limit = 85, Back = 3 }; Set(n); }, max: 190)));
        _form.Children.Add(SettingsPage.Line("Avisar quando", "", Parts.Pick("Condição do alerta", kinds, r.Kind, k => Set(r with { Kind = k }))));
        if (r.Kind is AlertKind.Above or AlertKind.Below)
        {
            var limit = kind == SensorKind.Temperature
                ? Parts.Temperature("Limite do alerta", r.Limit, 0, 125, v => Set(r with { Limit = v }))
                : Parts.Number("Limite do alerta", r.Limit, 0, kind == SensorKind.Rpm ? 30_000 : 100, unit, v => Set(r with { Limit = v }));
            var back = kind == SensorKind.Temperature
                ? Parts.Temperature("Folga para o alerta acabar", r.Back, 0, 30, v => Set(r with { Back = v }), difference: true)
                : Parts.Number("Folga para o alerta acabar", r.Back, 0, kind == SensorKind.Rpm ? 1000 : 30, unit, v => Set(r with { Back = v }));
            _form.Children.Add(SettingsPage.Line("Limite", "", limit));
            _form.Children.Add(SettingsPage.Line("Folga para acabar", "Evita que o alerta abra e feche sem parar", back));
        }
        _form.Children.Add(SettingsPage.Line("Durante", "Tempo seguido antes de avisar", Parts.Number("Segundos seguidos antes de avisar", r.ForS, 0, 3600, "s", v => Set(r with { ForS = (int)v }))));
        _form.Children.Add(SettingsPage.Line("Gravidade", "Informação só entra na lista. As outras notificam", Parts.Pick("Gravidade do alerta", [(0, "Informação"), (1, "Atenção"), (2, "Grave")], r.Severity, x => Set(r with { Severity = x }))));
        var del = Ui.Button("Apagar alerta", () => { _rule = null; Store([.. _all.Where(x => x.Id != r.Id)]); }); (del.HorizontalAlignment, del.Margin) = (HorizontalAlignment.Left, new(0, 14, 0, 0));
        _form.Children.Add(del);
    }
}
