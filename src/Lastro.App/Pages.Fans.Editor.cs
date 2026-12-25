using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Perfil em edição. Cada mudança é um perfil novo, então desfazer é só voltar ao anterior. Fica em arquivo até ser salvo, para uma janela fechada não levar o trabalho.</summary>
internal sealed class Draft
{
    private sealed record Kept(string Json, int? Revision, string Origin);
    private static string FileName => Path.Combine(Path.GetDirectoryName(UserPrefs.File)!, "rascunho-ventoinhas.json");
    private readonly List<ThermalProfile> _undo = [], _redo = [];
    private string? _last;
    public ThermalProfile P { get; private set; } = Blank();
    public int? Revision { get; private set; }
    public string Origin { get; private set; } = "user";
    public bool Dirty { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public static string NewId() => Guid.NewGuid().ToString("N")[..10];
    public static ThermalProfile Blank() => new(NewId(), "Meu perfil", [], []);

    public void Open(ThermalProfile p, int? revision, string origin, bool dirty) { (P, Revision, Origin, Dirty, _last) = (p, revision, origin, dirty, null); _undo.Clear(); _redo.Clear(); Keep(); }
    /// <param name="gesture">Mudanças seguidas com o mesmo nome contam como uma só para desfazer.</param>
    public void Set(ThermalProfile n, string? gesture = null)
    {
        if (gesture is null || gesture != _last) { _undo.Add(P); if (_undo.Count > 100) _undo.RemoveAt(0); }
        _redo.Clear(); (P, Dirty, _last) = (n, true, gesture);
    }
    public void EndGesture() { _last = null; Keep(); }
    public void Undo() { if (!CanUndo) return; _redo.Add(P); P = _undo[^1]; _undo.RemoveAt(_undo.Count - 1); (Dirty, _last) = (true, null); Keep(); }
    public void Redo() { if (!CanRedo) return; _undo.Add(P); P = _redo[^1]; _redo.RemoveAt(_redo.Count - 1); (Dirty, _last) = (true, null); Keep(); }
    public void Saved(int revision) { (Revision, Dirty) = (revision, false); Keep(); }

    private void Keep()
    {
        try
        {
            if (!Dirty) { File.Delete(FileName); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName + ".novo", System.Text.Json.JsonSerializer.Serialize(new Kept(P.ToJson(), Revision, Origin)));
            File.Move(FileName + ".novo", FileName, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sem arquivo, o rascunho ainda vale enquanto a janela estiver aberta */ }
    }
    public bool Recover()
    {
        try { if (!File.Exists(FileName) || System.Text.Json.JsonSerializer.Deserialize<Kept>(File.ReadAllText(FileName)) is not { } k) return false; Open(ThermalProfile.FromJson(k.Json), k.Revision, k.Origin, true); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { return false; }
    }
}

/// <summary>Cartões de ventoinhas e curvas; ao abrir um, os detalhes dele. Nada aqui chega a uma ventoinha antes de Ativar.</summary>
internal sealed partial class Editor : Grid
{
    private readonly FansPage _page; private readonly MainWindow W;
    private readonly Draft _d = new();
    private readonly StackPanel _issues = new();
    private readonly ContentControl _body = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private double _room; private bool _wide;
    private readonly Button _undo, _redo, _save, _on, _back, _profile, _more;
    private readonly TextBlock _name = Ui.Text("", bold: true);
    private readonly ScrollViewer _scroll;
    private double _homeAt;
    private ProfileRow[] _rows = [];
    private readonly TextBlock _state = Ui.Text("", 12.5, ink: "Ink2");
    private readonly List<Action> _live = [];
    private Inventory _inv = Inventory.Empty;
    private string? _at;
    private bool _opened, _saving;
    private ThermalProfile P => _d.P;
    /// <summary>Com outro programa no comando, dá para montar tudo: o impedimento é da hora, não da peça, e o aviso fica no topo.</summary>
    private Inventory Whole => _page.Now is { } h ? _inv with { Controls = [.. _inv.Controls.Select(c => c with { Blocked = h.Control is not null ? null : h.Controls.FirstOrDefault(r => r.Key == c.Key)?.Blocked })] } : _inv;

    public Editor(FansPage page, MainWindow w)
    {
        (_page, W) = (page, w);
        _back = Ui.Button(Ui.Across(Ui.Icon("\uE72B", 12), Ui.Text("Todas as ventoinhas", margin: new(8, 0, 0, 0))), () => Pick(null), "Voltar para todas as ventoinhas", "Bare");
        _back.Margin = new(-11, 0, 8, 0);
        var arrow = Ui.Icon("\uE70D", 10); arrow.Margin = new(10, 1, 0, 0); _name.MaxWidth = 220;
        _profile = Ui.Button(Ui.Across(_name, arrow), Profiles, "Trocar de perfil");
        _more = Ui.Button(Ui.Icon("\uE712"), More, "Opções do perfil"); (_more.Width, _more.Padding, _more.Margin) = (32, new(0), new(6, 0, 0, 0));
        _undo = Ui.Button(Ui.Icon("\uE7A7"), () => Step(_d.Undo), "Desfazer (Ctrl+Z)"); _redo = Ui.Button(Ui.Icon("\uE7A6"), () => Step(_d.Redo), "Refazer (Ctrl+Y)");
        _save = Ui.Button("Salvar", async () => await Save()); _on = Ui.Button("Ativar", Activate, "O Lastro passa a comandar as ventoinhas com este perfil");
        foreach (var b in new[] { _undo, _redo, _save, _on }) b.Margin = new(6, 0, 0, 0);
        _on.SetResourceReference(FrameworkElement.StyleProperty, "Main");
        _state.VerticalAlignment = VerticalAlignment.Center; _state.Margin = new(12, 0, 0, 0);
        var top = new DockPanel(); var right = Ui.Across(_undo, _redo, _save, _on); DockPanel.SetDock(right, Dock.Right);
        top.Children.Add(right); top.Children.Add(Ui.Across(_back, _profile, _more, _state));
        _body.SizeChanged += (_, e) => { if (!e.WidthChanged) return; _room = e.NewSize.Width; if (_wide != _room >= 1120) Dispatcher.BeginInvoke(Body); };
        _scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new(0, 0, -16, 0), Padding = new(0, 0, 16, 0) };
        var all = Ui.Rows((0, top), (0, _issues), (0, Ui.Rule(12, 0)), (1, _scroll));
        Children.Add(all);
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Z or Key.Y or Key.S)) return;
            e.Handled = true;
            if (e.Key == Key.Z) Step(_d.Undo); else if (e.Key == Key.Y) Step(_d.Redo); else _ = Save();
        };
        All();
    }

    // Entrada e saída ---------------------------------------------------------------------------
    public void Know(Inventory inv) { _inv = inv; All(); }
    public void RefreshUnits() => All();
    public bool ApplyPairings(IReadOnlyDictionary<string, ThermalSetupPair> pairs)
    {
        var updates = _inv.Controls.Where(d => pairs.ContainsKey(d.Key)).Select(d =>
        {
            var original = ChannelOf(d);
            var pair = pairs[d.Key];
            var meter = pair.Sensor ?? d.Rpm;
            return original with
            {
                Paired = pair.Sensor, IgnoreTachometer = pair.IgnoreTachometer,
                Rpm = original.Rpm && !pair.IgnoreTachometer && (original.Paired ?? d.Rpm) == meter,
            };
        }).ToArray();
        if (updates.Length != pairs.Count || updates.Length == 0 ||
            updates.Any(c => c.Paired is { } key && !_page.Meters.Any(s => s.Key == key))) return false;
        Set(P with { Channels = [.. P.Channels.Where(c => !pairs.ContainsKey(c.Control)), .. updates] });
        Pick("@" + updates[0].Control);
        return true;
    }
    /// <summary>Na primeira visita, continua de onde parou: rascunho, perfil em uso ou o último salvo.</summary>
    public async void Started(ProfileRow[] rows)
    {
        _rows = rows; Refresh();
        if (_opened) return;
        _opened = true;
        if (_d.Recover()) { All(); _page.Told("Rascunho recuperado"); return; }
        if ((rows.FirstOrDefault(r => r.Active) ?? rows.FirstOrDefault()) is not { } r) return;
        string? j = null;
        if (await W.Ask(async p => j = await p.AskAsync<string>(Op.ProfileGet, new RevisionRequest(r.Revision)))) Take(ThermalProfile.FromJson(j!), r.Revision, r.Origin);
    }
    public void Take(ThermalProfile p, int? revision, string origin) { _opened = true; _d.Open(p, revision, origin, revision is null); _at = null; All(); }
    public bool CanLeave() => !_d.Dirty || _d.P is { Nodes.Length: 0, Channels.Length: 0 } || Parts.Sure(W, "Trocar de perfil", $"As mudanças em {P.Name} ainda não foram salvas e serão perdidas.");
    public void Pick(string? id)
    {
        if (_at is null && id is not null) _homeAt = _scroll.VerticalOffset;
        _at = id; All();
        Dispatcher.BeginInvoke(() => _scroll.ScrollToVerticalOffset(_at is null ? _homeAt : 0), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    public bool Inside => _at is not null;
    internal void ScrollTo(double y) => _scroll.ScrollToVerticalOffset(y);
    /// <summary>Perfis guardados, cada um na versão mais nova.</summary>
    private void Profiles()
    {
        var last = _rows.GroupBy(r => r.Profile).Select(g => g.OrderByDescending(r => r.Active).ThenByDescending(r => r.Revision).First()).OrderByDescending(r => r.Active).ThenBy(r => r.Name).ToArray();
        if (last.Length == 0) { More(); return; }
        Parts.List(_profile, [.. last.Select(r => (r, r.Name + (r.Active ? " · em uso" : "")))], last.FirstOrDefault(r => r.Profile == P.Id), _page.Open);
    }
    private void More() => Arrangement.Menu(_more,
        [.. Ready.Select(r => ($"Modelo {r.Name.ToLowerInvariant()}", true, (Action)(() => Template(r.Kind)))),
        ("Trazer de outro programa", _page.OtherFile() is not null, _page.BringCurves), ("Importar de um arquivo…", true, _page.PickFile),
        ("Mudar o nome", true, () => Parts.Prompt(_profile, "Nome do perfil", P.Name, "Mudar", n => { if (n.Length > 0) Set(P with { Name = n }); })),
        ("Perfil em branco", true, () => { if (CanLeave()) Take(Draft.Blank(), null, "user"); }), ("Descartar mudanças", _d.Dirty && _rows.Any(r => r.Revision == _d.Revision), Discard), ("Versões anteriores", _rows.Length > 0, () => _page.Tab("Perfis"))]);
    private void Discard() { if (_rows.FirstOrDefault(r => r.Revision == _d.Revision) is { } r) _page.Open(r); }
    private void Step(Action f) { f(); All(); }
    private async Task<bool> Save()
    {
        if (_saving) return false;
        if (!_d.Dirty && _d.Revision is not null) return true;
        // Modelo da tela simples ajustado à mão vira um perfil próprio: o modelo continua sendo o que o nome diz
        if (P.Id.StartsWith(FansHome.Model, StringComparison.Ordinal)) _d.Set(P with { Id = Draft.NewId(), Name = P.Name.Contains("(ajustado)") ? P.Name : P.Name + " (ajustado)" });
        var snapshot = P;
        var request = new ProfileSave(snapshot.ToJson(), _d.Origin);
        ProfileCheck? c = null;
        _saving = true;
        Refresh();
        try
        {
            if (!await W.Ask(async p => c = await p.AskAsync<ProfileCheck>(Op.ProfileSave, request)) || c?.Revision is not { } revision) return false;
            if (!ReferenceEquals(snapshot, P))
            {
                _page.Told("A versão anterior foi salva. As mudanças recentes continuam no rascunho.");
                return false;
            }
            _d.Saved(revision);
            _page.Told(c.Ok ? "Perfil salvo" : "Salvo como rascunho, com pendências");
            return true;
        }
        finally { _saving = false; Refresh(); }
    }
    private async void Activate() { if (await Save() && _d.Revision is { } r) await _page.Activate(r, P.Name); }

    // Mudanças -----------------------------------------------------------------------------------
    private void Set(ThermalProfile n, bool all = true, string? gesture = null) { _d.Set(n, gesture); if (gesture is null) _d.EndGesture(); if (all) All(); else Refresh(); }
    private void Put(Node n, bool all = false, string? gesture = null) => Set(P with { Nodes = [.. P.Nodes.Select(x => x.Id == n.Id ? n : x)] }, all, gesture);
    private void Put(Channel c, bool all = false) => Set(P with { Channels = P.Channels.Any(x => x.Control == c.Control) ? [.. P.Channels.Select(x => x.Control == c.Control ? c : x)] : [.. P.Channels, c] }, all);
    private Channel ChannelOf(ControlDescriptor d) => P.Channels.FirstOrDefault(c => c.Control == d.Key) ?? new(d.Key, MinPct: Math.Max(20, d.MinPct), MaxPct: d.MaxPct);
    private void Add(Node n) { _at = n.Id; Set(P with { Nodes = [.. P.Nodes, n] }); }
    private string Free(string name) { var n = name; for (var i = 2; P.Nodes.Any(x => x.Name == n); i++) n = $"{name} {i}"; return n; }
    /// <summary>Quem depende desta peça. Enquanto houver alguém, ela não pode ser apagada.</summary>
    private string[] Users(string id) => [.. P.Nodes.Where(n => n.Sources.Contains(id)).Select(n => n.Name), .. P.Channels.Where(c => c.Curve == id).Select(c => Label(c.Control))];

    // Nomes e valores de agora ----------------------------------------------------------------------
    /// <summary>O perfil aberto, como está na tela.</summary>
    internal ThermalProfile Plain => P;
    public string? NameOf(string id) => P.Nodes.FirstOrDefault(n => n.Id == id)?.Name;
    private string Label(string control) => _page.Now?.Controls.FirstOrDefault(c => c.Key == control) is { } r ? Say.Control(r) : _inv.Controls.FirstOrDefault(c => c.Key == control)?.Name ?? "Ventoinha que não está no PC";
    private (string, string)[] Temps(string? but = null) =>
        [.. P.Nodes.Where(n => n.Temperature && n.Id != but).Select(n => (n.Id, n.Name + " (criado)")), .. (_page.Now?.Sensors ?? []).Where(s => s is { Kind: SensorKind.Temperature, Present: true } && !s.Hidden).Select(s => (s.Key, Say.Full(s, _page.Now!.Sensors)))];
    private (string, string)[] Curves(string? but = null) => [.. P.Nodes.Where(n => !n.Temperature && n.Id != but).Select(n => (n.Id, n.Name))];
    private string FirstTemp => _page.Now?.Sensors.FirstOrDefault(s => s is { Kind: SensorKind.Temperature, Present: true } && SensorGroup.Of(s.Key) == "cpu")?.Key ?? _page.Now?.Sensors.FirstOrDefault(s => s is { Kind: SensorKind.Temperature, Present: true })?.Key ?? "";

    /// <summary>Prévia do rascunho com as leituras de agora. O que depende do tempo, como média e histerese, aparece sem essa parte.</summary>
    private double? Eval(string id) => Preview.Eval(P, k => _page.Now?.Sensors.FirstOrDefault(s => s.Key == k)?.Value, id);
    private bool IsRpm(string curve) => P.Channels.Any(c => c.Rpm && c.Curve == curve);
    private double TopOf(string curve) => P.Channels.FirstOrDefault(c => c.Rpm && c.Curve == curve) is { } c ? Math.Ceiling((_page.Calibrated.FirstOrDefault(x => x.Control == c.Control)?.MaxRpm ?? 3000) / 500) * 500 : 100;
    private string Short(Node n) => Eval(n.Id) is { } v ? n.Temperature ? Say.C(v) : IsRpm(n.Id) ? Time.N(v) : $"{v:0} %" : "";

    /// <summary>Leituras novas só trocam números: o que a pessoa está editando não se mexe.</summary>
    public void Live()
    {
        foreach (var f in _live) f();
        var running = _page.Now?.Profile is { } r && r == _d.Revision;
        _on.Content = _page.Now?.Profile is not null && _rows.FirstOrDefault(x => x.Active)?.Profile == P.Id ? "Aplicar mudanças" : "Ativar";
        _on.Visibility = running && !_d.Dirty ? Visibility.Collapsed : Visibility.Visible;
        _on.IsEnabled = !_saving && _page.Now is { Control: null } && P.Channels.Any(c => c.Mode != ChannelMode.Firmware);
        _on.ToolTip = _page.Now?.Control ?? (P.Channels.All(c => c.Mode == ChannelMode.Firmware) ? "Escolha uma curva ou velocidade em alguma ventoinha primeiro" : "O Lastro passa a comandar as ventoinhas com este perfil"); ToolTipService.SetShowOnDisabled(_on, true);
        _state.Text = _d.Dirty ? "Mudanças não salvas" : running ? "Em uso" : _d.Revision is not null ? "Salvo, sem comandar" : "";
    }

    // Tela ------------------------------------------------------------------------------------------------
    private void All()
    {
        // Trocar as peças tira o foco: ele volta para o campo de mesmo nome
        var focus = Keyboard.FocusedElement is FrameworkElement f && IsAncestorOf(f) ? AutomationProperties.GetName(f) : null;
        if (_at is null || _at[0] == '@' && _inv.Controls.All(c => "@" + c.Key != _at) || _at[0] != '@' && P.Nodes.All(n => n.Id != _at)) _at = null;
        _name.Text = P.Name; _back.Visibility = _at is null ? Visibility.Collapsed : Visibility.Visible;
        _live.Clear();
        Body(); Refresh();
        if (focus is { Length: > 0 }) Dispatcher.BeginInvoke(() => { if (Keyboard.FocusedElement is not FrameworkElement g || !IsAncestorOf(g)) Named(this, focus)?.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }
    private static FrameworkElement? Named(DependencyObject o, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            if (VisualTreeHelper.GetChild(o, i) is var c && (c is FrameworkElement { Focusable: true, IsVisible: true } e && AutomationProperties.GetName(e) == name ? e : Named(c, name)) is { } x) return x;
        return null;
    }
    private void Refresh()
    {
        (_undo.IsEnabled, _redo.IsEnabled, _save.IsEnabled) = (_d.CanUndo, _d.CanRedo, !_saving && (_d.Dirty || _d.Revision is null));
        _save.Visibility = _d.Dirty || _d.Revision is null ? Visibility.Visible : Visibility.Collapsed;
        _name.Text = P.Name;
        _issues.Children.Clear();
        if (_inv.Controls.Count == 0) { Live(); return; }
        foreach (var i in P.Check(Whole, _page.Calibrated.Select(c => c.Control).ToHashSet()).OrderByDescending(i => i.Fatal).Take(4))
        {
            var d = Ui.Icon(i.Fatal ? "\uE783" : "\uE7BA", 13, i.Fatal ? "Crit" : "Warn"); d.Margin = new(0, 0, 8, 0);
            _issues.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 8, 0, 0), Children = { d, Ui.Text($"{(i.Path.Length > 0 ? i.Path + ": " : "")}{i.Text}", 12.5) } });
        }
        Live();
    }

    private (Func<Node>, string)[] NewCurves()
    {
        var id = Draft.NewId(); var t = FirstTemp; var curves = Curves().Select(c => c.Item1).Take(2).ToArray();
        return
        [
            (() => new GraphCurve(id, Free("Gráfico"), t, [new(35, 30), new(50, 40), new(65, 60), new(80, 100)], new()), "Gráfico, com quantos pontos quiser"), (() => new LinearCurve(id, Free("Linear"), t, 40, 30, 80, 100, new()), "Linear, de uma temperatura a outra"),
            (() => new AutoCurve(id, Free("Automática"), t, 50, 70, 30, 100), "Automática, busca a velocidade que segura a temperatura"), (() => new TriggerCurve(id, Free("Gatilho"), t, 45, 65, 30, 70), "Gatilho, duas velocidades"),
            (() => new FlatCurve(id, Free("Fixa"), 50), "Fixa"), (() => new MixCurve(id, Free("Combinada"), curves, MixOp.Max), "Combina outras curvas"), (() => new SyncCurve(id, Free("Acompanha"), _inv.Controls.FirstOrDefault()?.Key ?? ""), "Acompanha outra ventoinha"),
        ];
    }
    private (Func<Node>, string)[] NewSensors()
    {
        var id = Draft.NewId(); var t = FirstTemp;
        return [(() => new MixSensor(id, Free("Combinado"), [t], MixOp.Max), "Combina sensores: a maior, a média, a diferença"), (() => new AverageSensor(id, Free("Média"), t, 30), "Média no tempo, para ignorar picos"), (() => new OffsetSensor(id, Free("Ajustado"), t, 0), "Sensor com ajuste em graus"), (() => new FileSensor(id, Free("Arquivo"), "meu.sensor"), "Arquivo .sensor, escrito por outro programa")];
    }

    // Formulários ----------------------------------------------------------------------------------------------
    private void Body()
    {
        if (_at is null) { var home = new StackPanel { Margin = new(0, 8, 0, 20) }; Home(home); _wide = _room >= 1120; _body.Content = home; return; }
        var s = new StackPanel { MaxWidth = 820 };
        if (_at[0] == '@') Fan(s, _inv.Controls.First(c => "@" + c.Key == _at)); else Piece(s, P.Nodes.First(n => n.Id == _at));
        var g = new Grid { Children = { s }, Margin = new(0, 12, 0, 20) };
        g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MaxWidth = 820 });
        // Janela larga: a última parte sobe para o lado, e a curva fica à vista enquanto se ajusta o resto
        _wide = _room >= 1120;
        if (_wide && s.Children.OfType<TextBlock>().LastOrDefault(t => "parte".Equals(t.Tag)) is { } last)
        {
            var side = new StackPanel { MaxWidth = 560 };
            for (var i = s.Children.IndexOf(last); i < s.Children.Count;) { var x = s.Children[i]; s.Children.RemoveAt(i); side.Children.Add(x); }
            last.Margin = new(0, 0, 0, 2);
            g.ColumnDefinitions.Add(new() { Width = new(48) }); g.ColumnDefinitions.Add(new() { Width = new(.62, GridUnitType.Star), MaxWidth = 560 });
            Grid.SetColumn(side, 2); g.Children.Add(side);
        }
        _body.Content = g;
    }
    private static UIElement Line(string name, string note, params UIElement[] e) => SettingsPage.Line(name, note, e);
    private static TextBlock Sub(string s) { var t = Ui.Text(s, 13, true, margin: new(0, 20, 0, 2)); t.Tag = "parte"; return t; }

    private void Fan(StackPanel s, ControlDescriptor d)
    {
        var c = ChannelOf(d);
        s.Children.Add(Ui.Head(Label(d.Key)));
        var now = Ui.Text("", 12.5, ink: "Ink2", margin: new(0, 2, 0, 12)); s.Children.Add(now);
        _live.Add(() => { var r = _page.Now?.Controls.FirstOrDefault(x => x.Key == d.Key); now.Text = r is null ? d.Hardware : $"{d.Hardware} · agora {Say.Pct(r.DutyPct)}{(r.RpmNow is { } n ? $", {Time.N(n)} RPM" : "")}"; });
        if (d.Blocked is { } why) s.Children.Add(Ui.Text(why, ink: "Warn", margin: new(0, 0, 0, 10), wrap: true));
        string[] modes = ["Automático", "Velocidade fixa", "Curva"];
        s.Children.Add(Ui.Tabs("Quem decide a velocidade", modes, modes[(int)c.Mode], m =>
        {
            var mode = (ChannelMode)Array.IndexOf(modes, m);
            if (mode == ChannelMode.Curve && (c.Curve is null || P.Nodes.All(n => n.Id != c.Curve)))
            {
                // Sem curva nenhuma, já nasce uma com a temperatura da peça certa
                if (Curves().FirstOrDefault().Item1 is { } first) { Put(c with { Mode = mode, Curve = first }, true); return; }
                var made = FirstCurve(d);
                Set(P with { Nodes = [.. P.Nodes, made], Channels = [.. P.Channels.Where(x => x.Control != d.Key), c with { Mode = mode, Curve = made.Id }] });
                return;
            }
            Put(c with { Mode = mode }, true);
        }));
        if (c.Mode == ChannelMode.Firmware) { s.Children.Add(Ui.Text("O Lastro só lê esta ventoinha. Quem decide a velocidade é a BIOS ou a placa de vídeo.", ink: "Ink2", margin: new(0, 12, 0, 0), wrap: true)); Try(s, d); return; }
        if (c.Mode == ChannelMode.Manual) s.Children.Add(Line("Velocidade", "Não acompanha a temperatura. A emergência continua valendo", Parts.Number("Velocidade fixa", c.ManualPct, 0, 100, "%", v => Put(ChannelOf(d) with { ManualPct = v }))));
        else
        {
            var link = Ui.Button("Editar curva", () => { if (ChannelOf(d).Curve is { } id) Pick(id); }); link.Margin = new(6, 0, 0, 0);
            s.Children.Add(Line("Curva", "", Parts.Pick("Curva desta ventoinha", Curves(), c.Curve, id => Put(ChannelOf(d) with { Curve = id }, true)), link));
            var cal = c.IgnoreTachometer ? null : _page.Calibrated.FirstOrDefault(x => x.Control == d.Key && x.Matches(d, c.Paired));
            if (cal is not null && c.Curve is { } cid) s.Children.Add(Line("Curva em RPM", "A rotação pedida vira velocidade pela calibração. Cria uma cópia da curva na outra unidade", Ui.Switch("Curva em RPM", c.Rpm, on => Unit(d, cal, on))));
        }
        s.Children.Add(Sub("Limites"));
        s.Children.Add(Line("Mínima e máxima", d.Critical ? "Processador e bomba nunca param" : "", Parts.Number("Velocidade mínima", c.MinPct, d.MinPct, 100, "%", v => Put(ChannelOf(d) with { MinPct = v })), Parts.Number("Velocidade máxima", c.MaxPct, 0, d.MaxPct, "%", v => Put(ChannelOf(d) with { MaxPct = v }))));
        s.Children.Add(Line("Subir e descer", "Pontos por segundo. Zero muda na hora", Parts.Number("Pontos por segundo ao subir", c.UpPerS, 0, 100, "", v => Put(ChannelOf(d) with { UpPerS = v }), 1, 60), Gap(Parts.Number("Pontos por segundo ao descer", c.DownPerS, 0, 100, "%/s", v => Put(ChannelOf(d) with { DownPerS = v }), 1, 60))));
        s.Children.Add(Line("Ajuste", "Somado ao que a curva pede", Parts.Number("Ajuste em pontos", c.OffsetPct, -100, 100, "%", v => Put(ChannelOf(d) with { OffsetPct = v }))));
        if (d is { CanZero: true, Critical: false })
        {
            s.Children.Add(Line("Pode parar", "Abaixo da velocidade de parada, desliga de vez", Ui.Switch("Esta ventoinha pode parar", c.AllowZero, on => Put(ChannelOf(d) with { AllowZero = on }, true))));
            if (c.AllowZero) s.Children.Add(Line("Para abaixo de, volta com", "O empurrão faz a ventoinha sair do zero", Parts.Number("Para abaixo de", c.StopPct, 0, 100, "%", v => Put(ChannelOf(d) with { StopPct = v })), Parts.Number("Empurrão para voltar a girar", c.StartPct, 0, 100, "%", v => Put(ChannelOf(d) with { StartPct = v }))));
        }
        var bands = new TextBox { Width = 170, Text = string.Join("; ", (c.Avoid ?? []).Select(b => b.From.ToString("0.#", Time.Pt) + (Lang.English ? " to " : " a ") + b.To.ToString("0.#", Time.Pt))) }; AutomationProperties.SetName(bands, "Faixas de velocidade a evitar");
        void Read()
        {
            var l = new List<Band>();
            foreach (var part in bands.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var x = part.Split([" a ", " to "], StringSplitOptions.TrimEntries);
                if (x.Length != 2 || !double.TryParse(x[0], System.Globalization.NumberStyles.Float, Time.Pt, out var a) || !double.TryParse(x[1], System.Globalization.NumberStyles.Float, Time.Pt, out var b)) { bands.SetResourceReference(Control.ForegroundProperty, "Crit"); return; }
                l.Add(new(a, b));
            }
            bands.SetResourceReference(Control.ForegroundProperty, "Ink");
            if (!l.SequenceEqual(ChannelOf(d).Avoid ?? [])) Put(ChannelOf(d) with { Avoid = l.Count == 0 ? null : [.. l] });
        }
        bands.LostKeyboardFocus += (_, _) => Read(); bands.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Read(); } };
        s.Children.Add(Line("Faixas a evitar", "Onde ela vibra ou apita. Como 40 a 45; 60 a 63", bands));
        if (_page.Calibrated.FirstOrDefault(x => x.Control == d.Key && x.Matches(d, c.Paired))?.Unstable is { Length: > 0 } measured)
        {
            var copy = Ui.Button("Copiar faixas medidas", () =>
            {
                var channel = ChannelOf(d);
                var valid = measured.Select(x => new Band(Math.Max(x.FromPct, channel.MinPct), Math.Min(x.ToPct, channel.MaxPct)))
                    .Where(x => x.From < x.To && x.To < channel.MaxPct).ToArray();
                if (valid.Length == 0) { _page.Told("Nenhuma faixa instável cabe dentro dos limites desta ventoinha."); return; }
                if (channel.Avoid is { Length: > 0 } && !Parts.Sure(W, "Copiar faixas medidas", "As faixas medidas substituirão as faixas anotadas neste rascunho.")) return;
                Put(channel with { Avoid = valid }, true);
            });
            s.Children.Add(Line("Instabilidade medida", "Copiar para este rascunho as faixas dentro dos limites do canal", copy));
        }

        s.Children.Add(Sub("Proteção"));
        s.Children.Add(Line("Emergência", "Limiar térmico para acionar a proteção", Parts.Temperature("Temperatura de emergência", c.EmergencyC ?? 90, 40, 110, v => Put(ChannelOf(d) with { EmergencyC = v }))));
        s.Children.Add(Many("Quem dispara a emergência", c.Guard is { Length: > 0 } ? "" : "Vazio usa os sensores da própria curva", c.Guard ?? [], [.. Temps().Where(t => P.Nodes.All(n => n.Id != t.Item1))], l => Put(ChannelOf(d) with { Guard = l.Length == 0 ? null : l }, true), 0));
        var rpms = (_page.Now?.Sensors ?? []).Where(x => x is { Kind: SensorKind.Rpm, Present: true })
            .Select(x => (new ThermalSetupPair(x.Key), Say.Full(x, _page.Now!.Sensors)))
            .Prepend((new ThermalSetupPair(null, true), "Nenhum medidor"))
            .Prepend((new ThermalSetupPair(null), d.Rpm is null ? "Padrão, sem medidor" : "Medidor informado pela peça")).ToArray();
        s.Children.Add(Line("Medidor de rotação", "Quem confirma que ela está girando",
            Parts.Pick("Medidor de rotação desta ventoinha", rpms, new ThermalSetupPair(c.Paired, c.IgnoreTachometer),
                pair => Put(ChannelOf(d) with { Paired = pair.Sensor, IgnoreTachometer = pair.IgnoreTachometer, Rpm = false }, true), "Medidor fora do PC")));
        Try(s, d);
    }
    private static FrameworkElement Gap(FrameworkElement e) { e.Margin = new(10, 0, 0, 0); return e; }

    /// <summary>Troca a unidade da curva sem mexer na original, que outra ventoinha pode usar.</summary>
    private void Unit(ControlDescriptor d, CalibrationResult cal, bool rpm)
    {
        var c = ChannelOf(d); var n = P.Nodes.First(x => x.Id == c.Curve);
        double F(double y)
        {
            if (!rpm) return Math.Round(cal.PctFor(y));
            if (y <= 0 && c.AllowZero) return 0;
            var points = cal.Points;
            if (points.Length == 0) return 0;
            if (y <= points[0].C) return points[0].Y;
            for (var i = 1; i < points.Length; i++)
            {
                var (p, q) = (points[i - 1], points[i]);
                if (y <= q.C) return Math.Round(p.Y + (q.Y - p.Y) * (y - p.C) / (q.C - p.C));
            }
            return points[^1].Y;
        }
        var id = Draft.NewId(); var name = Free(rpm ? n.Name + " em RPM" : n.Name.Replace(" em RPM", "") + " em %");
        Node? made = n switch
        {
            GraphCurve g => g with { Id = id, Name = name, Points = [.. g.Points.Select(p => p with { Y = F(p.Y) })] }, LinearCurve l => l with { Id = id, Name = name, Y0 = F(l.Y0), Y1 = F(l.Y1) }, FlatCurve f => f with { Id = id, Name = name, Y = F(f.Y) },
            TriggerCurve t => t with { Id = id, Name = name, IdleY = F(t.IdleY), LoadY = F(t.LoadY) }, AutoCurve a => a with { Id = id, Name = name, MinY = F(a.MinY), MaxY = F(a.MaxY) }, _ => null,
        };
        if (made is null) { MessageBox.Show(W, "Curvas que combinam ou acompanham outras só funcionam em %.", "Curva em RPM", MessageBoxButton.OK, MessageBoxImage.Information); All(); return; }
        Set(P with { Nodes = [.. P.Nodes, made], Channels = [.. P.Channels.Select(x => x.Control == c.Control ? c with { Rpm = rpm, Curve = id } : x)] });
    }

    /// <summary>Lista de fontes, com botão para tirar cada uma.</summary>
    private static UIElement Many(string name, string note, string[] from, (string, string)[] all, Action<string[]> set, int least)
    {
        var l = new StackPanel();
        for (var i = 0; i < from.Length; i++)
        {
            var k = i;
            var out_ = Ui.Button(Ui.Icon("\uE711", 11), () => set([.. from.Where((_, j) => j != k)]), $"Tirar a fonte {k + 1}", "Bare"); (out_.Width, out_.Padding, out_.IsEnabled) = (32, new(0), from.Length > least);
            l.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 0, 4), Children = { Parts.Pick($"{name}, fonte {k + 1}", all, from[k], v => { var n = (string[])from.Clone(); n[k] = v; set(n); }, "Não está no PC"), out_ } });
        }
        Button add = null!; add = Ui.Button("Adicionar", () => Parts.List(add, [.. all.Where(a => !from.Contains(a.Item1))], null, v => set([.. from, v])), $"Adicionar em {name}");
        (add.HorizontalAlignment, add.IsEnabled) = (HorizontalAlignment.Right, all.Any(a => !from.Contains(a.Item1)) && from.Length < 16); l.Children.Add(add);
        return Line(name, note, l);
    }

    private void Piece(StackPanel s, Node n)
    {
        T Of<T>() where T : Node => (T)P.Nodes.First(x => x.Id == n.Id);
        var shown = Lang.Show(n.Name); var name = new TextBox { Width = 260, Text = shown, MaxLength = 60 }; AutomationProperties.SetName(name, "Nome");
        name.LostKeyboardFocus += (_, _) => { if (name.Text.Trim() is { Length: > 0 } t && P.Nodes.FirstOrDefault(x => x.Id == n.Id) is { } x && t != x.Name && t != shown) Put(x with { Name = t }, true); };
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (name.Text.Trim() is { Length: > 0 } t && t != shown) Put(Of<Node>() with { Name = t }, true); } };
        var users = Users(n.Id);
        var copy = Ui.Button("Duplicar", () => Add(Of<Node>() with { Id = Draft.NewId(), Name = Free(n.Name) })); var del = Ui.Button("Apagar", () => { _at = null; Set(P with { Nodes = [.. P.Nodes.Where(x => x.Id != n.Id)] }); });
        (del.IsEnabled, del.ToolTip, del.Margin) = (users.Length == 0, users.Length == 0 ? null : "Em uso por " + string.Join(", ", users), new(6, 0, 0, 0)); ToolTipService.SetShowOnDisabled(del, true);
        var top = new DockPanel(); var right = Ui.Across(copy, del); DockPanel.SetDock(right, Dock.Right); top.Children.Add(right); top.Children.Add(Ui.Across(name)); s.Children.Add(top);
        var now = Ui.Text("", 12.5, ink: "Ink2", margin: new(0, 8, 0, 10)); s.Children.Add(now);
        _live.Add(() => now.Text = $"{Say.Kind(n)} · {(Eval(n.Id) is { } v ? "agora " + (n.Temperature ? Say.C(v, 1) : IsRpm(n.Id) ? Time.N(v) + " RPM" : Time.N(v) + " %") : n is AutoCurve ? "só calcula quando está em uso" : "sem valor agora")}{(users.Length > 0 ? " · usada por " + string.Join(", ", users) : " · ninguém usa ainda")}");
        var unit = IsRpm(n.Id) ? "RPM" : "%"; var topY = TopOf(n.Id); var mostY = unit == "RPM" ? 30_000 : 100;

        CurveBoard Board(Plan shape, CurvePoint[] p, Func<CurvePoint[], Node> make, string? from, int most = 2)
        {
            var b = new CurveBoard { Form = shape, Top = topY, YUnit = unit, Most = most, Margin = new(0, 0, 0, 4) };
            AutomationProperties.SetName(b, $"Curva {n.Name}");
            b.Show(p);
            b.Changed += (q, done) => { Put(make(q), false, "arraste " + n.Id); if (done) { _d.EndGesture(); Refresh(); _table?.Invoke(); } };
            if (from is not null) _live.Add(() => b.Live(Eval(P.Nodes.FirstOrDefault(x => x.Id == n.Id)?.Sources.FirstOrDefault() ?? from), Eval(n.Id)));
            s.Children.Add(b);
            return b;
        }
        void From(string now, Func<string, Node> set) => s.Children.Add(Line("Temperatura", "", Parts.Pick("Temperatura que move a curva", Temps(n.Id), now, k => Put(set(k), true))));
        FrameworkElement C(string label, double v, Func<double, Node> set) => Parts.Temperature(label, v, -20, 125, x => Put(set(x), true));
        FrameworkElement Y(string label, double v, Func<double, Node> set) => Parts.Number(label, v, 0, mostY, unit, x => Put(set(x), true));
        void Holds(Hold? h, Func<Hold?, Node> set)
        {
            s.Children.Add(Sub("Contra vai e vem"));
            s.Children.Add(Line("Segurar a velocidade", "Só muda quando a temperatura anda o bastante, pelo tempo pedido", Ui.Switch("Segurar a velocidade", h is not null, on => Put(set(on ? new() : null), true))));
            if (h is null) return;
            Hold Now() => P.Nodes.First(x => x.Id == n.Id) switch { LinearCurve l => l.Hold!, GraphCurve g => g.Hold!, _ => h };
            s.Children.Add(Line("Para subir", "Graus a mais, por quantos segundos", Parts.Temperature("Graus para subir", h.UpC, 0, 30, v => Put(set(Now() with { UpC = v })), difference: true, width: 60), Parts.Number("Segundos para subir", h.UpS, 0, 120, "s", v => Put(set(Now() with { UpS = v })), 1, 60)));
            s.Children.Add(Line("Para descer", "Graus a menos, por quantos segundos", Parts.Temperature("Graus para descer", h.DownC, 0, 30, v => Put(set(Now() with { DownC = v })), difference: true, width: 60), Parts.Number("Segundos para descer", h.DownS, 0, 600, "s", v => Put(set(Now() with { DownS = v })), 1, 60)));
            s.Children.Add(Line("Livre nos extremos", "Abaixo do primeiro ponto e acima do último, muda na hora", Ui.Switch("Livre nos extremos", h.IgnoreAtEnds, on => Put(set(Now() with { IgnoreAtEnds = on })))));
        }
        _table = null;

        switch (n)
        {
            case GraphCurve g:
                var b = Board(Plan.Line, g.Points, p => Of<GraphCurve>() with { Points = p }, g.From, ThermalProfile.MaxPoints);
                s.Children.Add(Ui.Text("Arraste os pontos. Dois cliques criam, botão direito apaga. No teclado: setas, Page Up e Page Down, Insert e Delete.", 12, ink: "Ink2", margin: new(0, 0, 0, 6), wrap: true));
                From(g.From, k => Of<GraphCurve>() with { From = k });
                var pts = new WrapPanel { Margin = new(0, 10, 0, 10) }; s.Children.Add(pts); s.Children.Add(Ui.Rule());
                _table = () =>
                {
                    pts.Children.Clear(); var cur = Of<GraphCurve>();
                    for (var i = 0; i < cur.Points.Length; i++)
                    {
                        var k = i; void Move(CurvePoint p) { var q = (CurvePoint[])Of<GraphCurve>().Points.Clone(); if (k >= q.Length) return; q[k] = p; Put(Of<GraphCurve>() with { Points = q }); b.Show(q); }
                        var one = Ui.Across(Parts.Temperature($"Ponto {k + 1}, temperatura", cur.Points[k].C, k > 0 ? cur.Points[k - 1].C + .5 : -20, k + 1 < cur.Points.Length ? cur.Points[k + 1].C - .5 : 125, v => Move(Of<GraphCurve>().Points[k] with { C = v }), width: 56), Parts.Number($"Ponto {k + 1}, velocidade", cur.Points[k].Y, 0, mostY, unit, v => Move(Of<GraphCurve>().Points[k] with { Y = v }), 0, 56));
                        one.Margin = new(0, 0, 16, 6); pts.Children.Add(one);
                    }
                };
                _table();
                Holds(g.Hold, h => Of<GraphCurve>() with { Hold = h });
                break;
            case LinearCurve l:
                Board(Plan.Line, [new(l.T0, l.Y0), new(l.T1, l.Y1)], p => Of<LinearCurve>() with { T0 = p[0].C, Y0 = p[0].Y, T1 = p[1].C, Y1 = p[1].Y }, l.From); _table = All;
                From(l.From, k => Of<LinearCurve>() with { From = k });
                s.Children.Add(Line("Até", "", C("Temperatura mínima", l.T0, v => Of<LinearCurve>() with { T0 = v }), Y("Velocidade mínima", l.Y0, v => Of<LinearCurve>() with { Y0 = v })));
                s.Children.Add(Line("A partir de", "", C("Temperatura máxima", l.T1, v => Of<LinearCurve>() with { T1 = v }), Y("Velocidade máxima", l.Y1, v => Of<LinearCurve>() with { Y1 = v })));
                Holds(l.Hold, h => Of<LinearCurve>() with { Hold = h });
                break;
            case TriggerCurve t:
                Board(Plan.Step, [new(t.IdleC, t.IdleY), new(t.LoadC, t.LoadY)], p => Of<TriggerCurve>() with { IdleC = p[0].C, IdleY = p[0].Y, LoadC = p[1].C, LoadY = p[1].Y }, t.From); _table = All;
                From(t.From, k => Of<TriggerCurve>() with { From = k });
                s.Children.Add(Line("Em repouso", "Vale quando a temperatura cai até aqui", C("Temperatura de repouso", t.IdleC, v => Of<TriggerCurve>() with { IdleC = v }), Y("Velocidade em repouso", t.IdleY, v => Of<TriggerCurve>() with { IdleY = v })));
                s.Children.Add(Line("Em carga", "Vale quando a temperatura chega aqui. Entre as duas, fica como estava", C("Temperatura de carga", t.LoadC, v => Of<TriggerCurve>() with { LoadC = v }), Y("Velocidade em carga", t.LoadY, v => Of<TriggerCurve>() with { LoadY = v })));
                s.Children.Add(Line("Espera antes de trocar", "Segundos seguidos além da temperatura. Zero troca na hora", Parts.Number("Segundos antes de trocar", t.ResponseS, 0, 120, "s", v => Put(Of<TriggerCurve>() with { ResponseS = v }))));
                break;
            case AutoCurve a:
                Board(Plan.Band, [new(a.IdleC, a.MinY), new(a.LoadC, a.MaxY)], p => Of<AutoCurve>() with { IdleC = p[0].C, MinY = p[0].Y, LoadC = p[1].C, MaxY = p[1].Y }, null); _table = All;
                s.Children.Add(Ui.Text("Sobe um passo por vez enquanto a temperatura passa do limite de carga, e desce devagar quando sobra folga. Muito acima do limite, vai direto à máxima.", 12.5, ink: "Ink2", margin: new(0, 0, 0, 6), wrap: true));
                From(a.From, k => Of<AutoCurve>() with { From = k });
                s.Children.Add(Line("Repouso e carga", "A faixa de temperatura que ela tenta manter", C("Temperatura de repouso", a.IdleC, v => Of<AutoCurve>() with { IdleC = v }), C("Temperatura de carga", a.LoadC, v => Of<AutoCurve>() with { LoadC = v })));
                s.Children.Add(Line("Mínima e máxima", "", Y("Velocidade mínima", a.MinY, v => Of<AutoCurve>() with { MinY = v }), Y("Velocidade máxima", a.MaxY, v => Of<AutoCurve>() with { MaxY = v })));
                s.Children.Add(Line("Passo e espera", "Quanto muda por vez, e de quanto em quanto tempo", Parts.Number("Passo", a.Step, .5, 50, "%", v => Put(Of<AutoCurve>() with { Step = v }), 1), Parts.Number("Espera entre passos", a.ResponseS, 1, 120, "s", v => Put(Of<AutoCurve>() with { ResponseS = v }), 1)));
                s.Children.Add(Line("Folga", "Quantos graus abaixo da carga antes de começar a descer", Parts.Temperature("Folga antes de descer", a.DeadC, 0, 20, v => Put(Of<AutoCurve>() with { DeadC = v }), difference: true)));
                break;
            case FlatCurve f: s.Children.Add(Line("Velocidade", "", Y("Velocidade", f.Y, v => Of<FlatCurve>() with { Y = v }))); break;
            case MixCurve m:
                s.Children.Add(Line("Conta", "", Parts.Pick("Conta entre as curvas", [.. Enum.GetValues<MixOp>().Select(o => (o, Say.Op(o)))], m.Op, o => Put(Of<MixCurve>() with { Op = o }, true))));
                s.Children.Add(Many("Curvas", "Se uma ficar sem valor, o resultado também fica", m.From, Curves(n.Id), x => Put(Of<MixCurve>() with { From = x }, true), 1));
                break;
            case SyncCurve y:
                s.Children.Add(Line("Acompanha", "Usa a velocidade que a outra está mesmo recebendo", Parts.Pick("Ventoinha a acompanhar", [.. _inv.Controls.Select(c => (c.Key, Label(c.Key)))], y.Control, k => Put(Of<SyncCurve>() with { Control = k }, true))));
                s.Children.Add(Line("Diferença", y.Proportional ? "Em porcentagem da velocidade da outra" : "Pontos somados à velocidade da outra", Parts.Number("Diferença", y.Offset, -100, 100, "%", v => Put(Of<SyncCurve>() with { Offset = v }))));
                s.Children.Add(Line("Proporcional", "Com 10 %, a outra a 50 dá 55. Sem isto, dá 60", Ui.Switch("Diferença proporcional", y.Proportional, on => Put(Of<SyncCurve>() with { Proportional = on }, true))));
                break;
            case MixSensor m:
                s.Children.Add(Line("Conta", "", Parts.Pick("Conta entre os sensores", [.. Enum.GetValues<MixOp>().Select(o => (o, Say.Op(o)))], m.Op, o => Put(Of<MixSensor>() with { Op = o }, true))));
                s.Children.Add(Many("Sensores", "", m.From, Temps(n.Id), x => Put(Of<MixSensor>() with { From = x }, true), 1));
                s.Children.Add(Line("Aceitar falta", "Faz a conta com os que responderam. Sem isto, um sensor mudo deixa o resultado sem valor", Ui.Switch("Aceitar falta de um sensor", m.AllowPartial, on => Put(Of<MixSensor>() with { AllowPartial = on }))));
                break;
            case AverageSensor a:
                From(a.From, k => Of<AverageSensor>() with { From = k });
                s.Children.Add(Line("Janela", "Quanto maior, mais devagar reage", Parts.Number("Janela da média", a.WindowS, 2, 600, "s", v => Put(Of<AverageSensor>() with { WindowS = (int)v }))));
                s.Children.Add(Line("Leitura mínima", "Parte da janela que precisa ter leitura para a média valer", Parts.Number("Leitura mínima da janela", a.MinCover * 100, 10, 100, "%", v => Put(Of<AverageSensor>() with { MinCover = v / 100 }))));
                break;
            case OffsetSensor o:
                From(o.From, k => Of<OffsetSensor>() with { From = k });
                s.Children.Add(Line("Método", "", Parts.Pick("Método de ajuste do sensor", [(false, "Graus"), (true, "Proporcional")], o.Proportional,
                    proportional => Put(Of<OffsetSensor>() with { Proportional = proportional, Offset = 0 }, true))));
                s.Children.Add(o.Proportional
                    ? Line("Ajuste", "Porcentagem do valor em Celsius antes da conversão para exibição",
                        Parts.Number("Ajuste proporcional", o.Offset, -100, 100, "%", v => Put(Of<OffsetSensor>() with { Offset = v }), 1))
                    : Line("Ajuste", "", Parts.Temperature("Ajuste em graus", o.Offset, -50, 50, v => Put(Of<OffsetSensor>() with { Offset = v }), difference: true)));
                break;
            case FileSensor f:
                var file = new TextBox { Width = 200, Text = f.File, MaxLength = 80 }; AutomationProperties.SetName(file, "Nome do arquivo .sensor");
                file.LostKeyboardFocus += (_, _) => { if (file.Text.Trim() != Of<FileSensor>().File) Put(Of<FileSensor>() with { File = file.Text.Trim() }); };
                s.Children.Add(Line("Arquivo", @"Fica em C:\ProgramData\Lastro\sensores e tem só um número em °C. Outro programa escreve, o Lastro lê", file));
                s.Children.Add(Line("Vence em", "Arquivo mais velho que isto conta como sem leitura", Parts.Number("Validade do arquivo", f.StaleS, 2, 3600, "s", v => Put(Of<FileSensor>() with { StaleS = (int)v }))));
                break;
        }
    }
    /// <summary>Atualiza os números depois de um gesto no desenho.</summary>
    private Action? _table;
}
