using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Ventoinhas: quem manda em cada uma, o perfil e o que aconteceu. O botão que devolve tudo ao firmware está sempre à vista quando o Lastro comanda.</summary>
internal sealed class FansPage : Page
{
    private static readonly Col[] Saved = [new("Perfil", false), new("Versão", true, 70), new("Origem", false, 120), new("Guardado em", true, 130), new("Ativado em", true, 130), new("Estado", true, 90)];

    private readonly Border _strip = Parts.Strip(), _busy = Parts.Strip();
    private readonly StackPanel _tabs;
    private readonly Table _events = new() { None = "Nada aconteceu neste período" }, _saved = new() { None = "Nenhum perfil guardado. Crie um novo ou importe de outro programa" };
    private readonly ChartBlock _chart;
    private readonly Grid _past, _profiles;
    private readonly ContentControl _import = new() { Focusable = false };
    private readonly FrameworkElement _list;
    private readonly Editor _editor;
    private readonly ThermalSetup _setup;
    private bool _readingCal;
    private readonly Button _open, _duplicate, _mid, _quiet, _on, _out, _drop, _toFirmware;
    private readonly TextBlock _done = Ui.Text("", 12.5, ink: "Acc");
    private (string Key, double Pct)? _nudge;
    private readonly DispatcherTimer _send = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private const string Main = "Ventoinhas", Past = "Histórico", Calib = "Calibração";
    private string _part = Main;
    private View? _v; private ThermalLive? _h; private ProfileRow[] _rows = [];
    private CalibrationResult[] _cal = []; private CalibrationStatus? _calNow; private Inventory? _inv;
    private int _seq;

    public override double Least => _part == Past ? 660 : 580;
    public override Need Needs => Need.None;
    public override bool WantsHeat => true;

    public FansPage(MainWindow w) : base(w)
    {
        _toFirmware = Ui.Button("Devolver ao automático", () => Release(null), "As ventoinhas voltam a obedecer à placa-mãe e à placa de vídeo");
        var plot = new TimeChart { Unit = "RPM" }; plot.Selected += w.Select;
        _chart = new("Rotação", "Rotações por minuto · arraste para escolher um trecho", plot, Ui.Link("Comparar com temperaturas", () => W.Go("Temperaturas", "Sensores")));
        AutomationProperties.SetName(_events, "Acontecimentos de temperatura e ventoinha"); AutomationProperties.SetName(_saved, "Perfis guardados");
        _past = Ui.Rows((1, _chart), (0, Pad(Ui.Head("O que aconteceu"), 0, 16, 0, 6)), (1, _events)); _past.Margin = new(0, 0, 0, 12);

        _editor = new(this, w);
        _setup = new(this, w);
        _open = Ui.Button("Abrir", () => Use(Open)); _duplicate = Ui.Button("Duplicar", () => Use(r => Open(r, 1)));
        _on = Ui.Button("Ativar", () => Use(r => _ = Activate(r.Revision, r.Name))); _out = Ui.Button("Exportar", () => Use(Export)); _drop = Ui.Button("Excluir", () => Use(Erase));
        const string how = "Abre uma cópia com o meio das curvas mais baixo. Mínimos e topo ficam iguais, e nada vale até você salvar e ativar";
        _mid = Ui.Button("Versão equilibrada", () => Use(x => Open(x, Quieter.Balanced)), how); _quiet = Ui.Button("Versão silenciosa", () => Use(x => Open(x, Quieter.Silent)), how);
        var fresh = Ui.Button("Novo perfil", () => { if (_editor.CanLeave()) { _editor.Take(Draft.Blank(), null, "user"); Tab(Main); } });
        var file = Ui.Button("Importar", PickFile, "Um perfil exportado daqui ou a configuração de outro programa de ventoinhas");
        foreach (var b in new[] { _duplicate, _mid, _quiet, _on, _out, _drop, file }) b.Margin = new(6, 0, 0, 0);
        var tools = new DockPanel { Margin = new(0, 0, 0, 6) };
        var right = Ui.Across(fresh, file); DockPanel.SetDock(right, Dock.Right);
        tools.Children.Add(right); tools.Children.Add(Ui.Across(_open, _on, _duplicate, _mid, _quiet, _out, _drop));
        _saved.SelectionChanged += (_, _) => { if (!_saved.Refreshing) Buttons(); };
        _saved.Opened += _ => Use(Open);
        _list = Ui.Rows((0, tools), (1, _saved), (0, Ui.Text("Cada vez que você salva, nasce uma versão nova. As antigas continuam aqui para voltar atrás.", 12, ink: "Ink2", margin: new(0, 8, 0, 12), wrap: true)));
        _profiles = new Grid { Children = { _list, _import } };

        _tabs = Ui.Tabs("Ventoinhas", [Main, Past, "Perfis", Calib], _part, t =>
        {
            if (_part == Calib && t != _part) _setup.Leave();
            _part = t; Part();
        });
        _done.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetLiveSetting(_done, AutomationLiveSetting.Polite); DockPanel.SetDock(_done, Dock.Right);
        var bar = new DockPanel { Margin = new(0, 12, 0, 12) };
        bar.Children.Add(_done); bar.Children.Add(_tabs);
        Fill(Ui.Rows((0, _strip), (0, _busy), (0, bar), (0, Ui.Rule()), (1, Pad(new Grid { Children = { _editor, _past, _profiles, _setup } }, 0, 12, 0, 0))));
        _send.Tick += (_, _) => { _send.Stop(); if (_nudge is { } n && Row(n.Key)?.Mode == ChannelState.Manual) _ = Send(n.Key, n.Pct); };
        Part(); Buttons();
    }

    public override void Tab(string t) => Ui.Pick(_tabs, t switch { "Agora" or "Curvas" => Main, "Acontecimentos" => Past, "Configurar" => Calib, _ => t });
    public override bool Back()
    {
        if (_part == Calib) { _setup.Leave(); Tab(Main); return true; }
        if (_part == Main && _editor.Inside) { _editor.Pick(null); return true; }
        if (_import.Content is null || _part != "Perfis") return false;
        CloseImport(); return true;
    }
    public override void Leaving() { if (_part == Calib) _setup.Leave(); }
    internal bool SetupOperation => _setup.HasOperation;
    internal Task StopSetup() => _setup.Abort();
    internal void Setup(string control) { Tab(Calib); _setup.Choose(control); }
    internal bool IsHidden(string control) => NameSensor(control)?.Hidden == true;
    internal bool IsFavorite(string control) => NameSensor(control)?.Favorite == true;
    internal string? OtherFile() => OtherCurves.Current();
    internal void BringCurves() { if (OtherFile() is { } f) Import(f); else PickFile(); }
    internal Editor Edit => _editor;
    internal ThermalLive? Now => _h;
    internal CalibrationResult[] Calibrated => _cal;
    internal string? DefaultMeter(string control) => _inv?.Controls.FirstOrDefault(c => c.Key == control)?.Rpm;
    internal void RefreshUnits() { _editor.RefreshUnits(); _setup.Refresh(); }
    internal IEnumerable<SensorRow> Meters => (_h?.Sensors ?? []).Where(s => s is { Kind: SensorKind.Rpm, Present: true });
    internal bool CanTest(ControlRow c) => _h is { Control: null } && c.Blocked is null && c.Owner is ControlOwner.Firmware &&
        c.Mode is ChannelState.Observe or ChannelState.Firmware;
    internal IEnumerable<ControlDescriptor> OrganizedControls(IEnumerable<ControlDescriptor> controls) =>
        Arrangement.Ordered(controls.OrderByDescending(c => NameSensor(c.Key)?.Favorite == true).ThenBy(c => SayName(c.Key, c.Name)), UserPrefs.Now.FanOrder, c => c.Key);
    private string SayName(string key, string fallback) => Row(key) is { } c ? Say.Control(c) : fallback;
    private ControlRow? Row(string key) => _h?.Controls.FirstOrDefault(c => c.Key == key);
    private void Part()
    {
        foreach (var (e, n) in new (UIElement, string)[] { (_editor, Main), (_past, Past), (_profiles, "Perfis"), (_setup, Calib) }) e.Visibility = n == _part ? Visibility.Visible : Visibility.Collapsed;
        if (_part == Calib) _setup.Refresh();
        W.Refit();
        if (_v is { } v) Show(v);
    }
    internal async void Told(string s) { _done.Text = s; await Task.Delay(4000); if (_done.Text == s) _done.Text = ""; }

    // Leituras de agora -----------------------------------------------------------------------------------
    public override async void Heat(ThermalLive? h)
    {
        if (h is null)
        {
            _h = null;
            _strip.Tell("Leituras de agora indisponíveis. Veja o histórico no período.", "Warn");
            _editor.Live(); _setup.Refresh();
            return;
        }
        var first = _h is null || h.Epoch != _h.Epoch;
        var old = _h;
        _h = h;
        var changed = first || old!.Control != h.Control || old.Controls.Length != h.Controls.Length ||
            old.Controls.Zip(h.Controls).Any(p => p.First.Blocked != p.Second.Blocked || p.First.Owner != p.Second.Owner);
        Strip(h);
        if (_part == Main) { if (changed) _editor.RefreshUnits(); else _editor.Live(); }
        if (_part == Calib && changed) _setup.Refresh();
        if (_readingCal || !first && _calNow is not { Running: true } && _part is not (Main or Calib)) return;
        _readingCal = true;
        CalibrationNow? c = null;
        var reloaded = false;
        try
        {
            if (!await W.Ask(async p =>
            {
                c = await p.AskAsync<CalibrationNow>(Op.CalibrationNow);
                if (first || _inv is null || _calNow is { Running: true } && c.Status is { Running: false })
                {
                    var inventory = await p.AskAsync<Inventory>(Op.ThermalInventory);
                    _cal = await p.AskAsync<CalibrationResult[]>(Op.Calibrations);
                    _inv = inventory;
                    reloaded = true;
                }
            })) return;
        }
        finally { _readingCal = false; }
        var ended = _calNow is { Running: true } && c!.Status is { Running: false };
        var previous = _calNow;
        _calNow = c!.Status;
        Busy();
        if (_calNow != previous) _setup.Operation(_calNow);
        if (ended) Told(_calNow!.Error ?? (_calNow.Pairing is not null ? "Pareamento concluído" : "Calibração pronta"));
        if (!reloaded) return;
        if (_inv is { } i) _editor.Know(i);
        if (_part == Calib) _setup.Refresh();
        if (first && _v is { } v) Show(v);
    }
    private void Strip(ThermalLive h)
    {
        var ours = h.Controls.Count(c => c.Mode is ChannelState.Manual or ChannelState.Curve or ChannelState.Armed or ChannelState.Releasing);
        var fault = h.Controls.FirstOrDefault(c => c.Mode == ChannelState.Fault);
        var sim = h.Simulated ? "Placa simulada, nada aqui é deste PC. " : "";
        if (fault is not null) _strip.Tell($"{sim}{Say.Control(fault)}: {fault.Note ?? "falhou"}", "Crit", _toFirmware);
        else if (ours > 0) _strip.Tell($"{sim}O Lastro comanda {ours} de {h.Controls.Length} ventoinhas{(h.Profile is { } p && _rows.FirstOrDefault(r => r.Revision == p) is { } r ? $", pelo perfil {r.Name}" : "")}.", h.Simulated ? "Warn" : "Acc", _toFirmware);
        else if (h.Control is { } why) _strip.Tell($"{sim}{why}. {(why.Contains("está aberto", StringComparison.Ordinal) ? "Você pode montar e salvar tudo aqui. Para o Lastro assumir, feche o outro programa e clique em Ativar." : "Por enquanto, só leitura.")}", "Warn");
        else _strip.Tell(h.Simulated ? sim.Trim() : null, "Warn");
    }
    private void Busy()
    {
        if (_calNow is not { Running: true } c) { _busy.Tell(null); return; }
        var t = $"{(Row(c.Control) is { } r ? Say.Control(r) : "Ventoinha")} · {c.Step} · {Time.N(c.Done * 100)} %";
        if (_busy.Child is DockPanel d && d.Children.OfType<TextBlock>().LastOrDefault() is { } x) { x.Text = t; return; } // o botão Cancelar não perde o foco
        _busy.Tell(t, "Warn", Ui.Button("Cancelar", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.CalibrateCancel))) Told("Cancelando"); }, "Cancelar a calibração"));
    }
    private SensorRow? NameSensor(string key) => _h is { } h
        ? Row(key) is { NameId: { } id } ? h.Sensors.FirstOrDefault(s => s.Id == id) : h.Sensors.FirstOrDefault(s => s.Key == key)
        : null;
    private ControlRow[] OrderedRows(ThermalLive h) => Arrangement.Ordered(h.Controls.OrderByDescending(c => NameSensor(c.Key)?.Favorite == true)
        .ThenBy(Say.Control), UserPrefs.Now.FanOrder, c => c.Key);
    /// <summary>Tudo o que não é a escolha principal da ventoinha fica atrás dos três pontos do cartão.</summary>
    internal void FanMenu(UIElement at, string key)
    {
        if (_h is not { } live) return;
        var sensor = NameSensor(key);
        var shown = OrderedRows(live).Select(c => c.Key).Where(k => !IsHidden(k) || k == key).ToArray();
        var index = Array.IndexOf(shown, key);
        void Change(SensorRow s, bool favorite, bool hide) => EditName(new SensorEditRequest(s.Id, s.Alias, favorite, hide));
        Arrangement.Menu(at,
            ("Limites e proteção", true, () => _editor.Pick("@" + key)),
            ("Medir rotação e calibrar", true, () => Setup(key)),
            (sensor?.Favorite == true ? "Tirar dos favoritos" : "Marcar como favorita", sensor is not null, () => { if (sensor is { } s) Change(s, !s.Favorite, s.Hidden); }),
            ("Renomear", sensor is not null, () => { if (sensor is { } s) Rename(at, s); }),
            (sensor?.Hidden == true ? "Reexibir" : "Ocultar", sensor is not null, () => { if (sensor is { } s) Change(s, s.Favorite, !s.Hidden); }),
            ("Mover para antes", index > 0, () => Move(-1)),
            ("Mover para depois", index >= 0 && index < shown.Length - 1, () => Move(1)),
            ("Restaurar ordem padrão", UserPrefs.Now.FanOrder is { Length: > 0 }, () => SaveOrder(null)));

        void Move(int by)
        {
            if (_h is { } h) SaveOrder(Arrangement.Move(OrderedRows(h).Select(c => c.Key).ToArray(), shown, key, by));
        }
    }
    private void SaveOrder(string[]? keys)
    {
        if (!UserPrefs.Save(UserPrefs.Now with { FanOrder = keys })) { Told("Não deu para salvar a ordem"); return; }
        _editor.RefreshUnits();
    }
    private async void EditName(SensorEditRequest request)
    {
        if (!await W.Ask(p => p.AskAsync<bool>(Op.SensorEdit, request)) || _h is not { } h) return;
        _h = h with
        {
            Sensors = [.. h.Sensors.Select(x => x.Id == request.Id ? x with { Alias = request.Alias, Favorite = request.Favorite, Hidden = request.Hidden } : x)],
            Controls = [.. h.Controls.Select(x => x.NameId == request.Id ? x with { Alias = request.Alias } : x)],
        };
        _editor.RefreshUnits(); Told("Pronto");
    }
    private void Rename(UIElement at, SensorRow s) =>
        Parts.Prompt(at, "Nome desta ventoinha. Vazio volta ao original", s.Alias ?? "", "Salvar",
            n => EditName(new(s.Id, n.Length == 0 ? null : n, s.Favorite, s.Hidden)));

    // Teste de velocidade -------------------------------------------------------------------------
    /// <summary>Arrastando, manda no máximo cinco vezes por segundo, e só depois de a pessoa assumir.</summary>
    internal void Nudge(string key, double pct) { _nudge = (key, pct); if (Row(key)?.Mode == ChannelState.Manual && !_send.IsEnabled) _send.Start(); }
    internal void Hold(string key, double pct)
    {
        if (Row(key) is not { } c) return;
        if (c.Mode != ChannelState.Manual && !Parts.Sure(W, "Testar uma velocidade", $"{Say.Control(c)} recebe o pedido fixo de {pct:0} % até você devolver. A proteção térmica continua ativa. A leitura de rotação mostra a resposta da ventoinha.")) return;
        _ = Send(key, pct);
    }
    private async Task Send(string key, double pct) => await W.Ask(p => p.AskAsync<bool>(Op.ControlManual, new ManualRequest(key, Math.Round(pct))));
    internal async void Release(string? key)
    {
        if (!await W.Ask(p => p.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(key)))) return;
        Told("Devolução pedida. Confira nos cartões quem comanda.");
        if (_v is { } v) Show(v);
    }

    // Período ---------------------------------------------------------------------------------------
    public override async void Show(View v)
    {
        _v = v; var seq = ++_seq;
        if (_h is null) return;
        ThermalEventRow[] ev = []; ThermalSeriesReply? s = null;
        var fans = _h.Sensors.Where(x => x is { Kind: SensorKind.Rpm, Present: true, Hidden: false }).Take(6).ToArray();
        var part = _part;
        if (!await W.Ask(async p =>
        {
            if (part == Past) ev = await p.AskAsync<ThermalEventRow[]>(Op.ThermalEvents, new RangeRequest(v.Sel?.From ?? v.From, v.Sel?.To ?? v.To));
            _rows = await p.AskAsync<ProfileRow[]>(Op.ProfileList);
            if (part == Past && fans.Length > 0) s = await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([.. fans.Select(f => f.Id)], v.From, v.S.StepS, v.S.N));
        }) || seq != _seq) return;
        Profiles(); _editor.Started(_rows);
        if (part != Past) return;
        HeatPage.Events(_events, ev);
        _chart.Show(v, [.. (s?.Lines ?? []).Select(l => (L: l, I: Array.FindIndex(fans, f => f.Id == l.Id))).Where(x => x.I >= 0).OrderBy(x => x.I).Select(x => new Line(fans[x.I].Title, $"S{x.I + 1}", SensorLine.Unpack(x.L.Mean), Also: SensorLine.Unpack(x.L.Max), AlsoName: "máx."))]);
        _chart.Caption.Text = fans.Length == 0 ? "Nenhum medidor de rotação respondeu" : v.Gaps(0);
    }

    // Perfis ----------------------------------------------------------------------------------------------
    private void Profiles()
    {
        static Cell When(long? utc) => utc is { } u ? new(Day(u), u) : new("–");
        _saved.Show(Saved, _rows.Select(r => new Row(r.Revision, new(r.Name, r.Name, "Ink"), new(r.Revision.ToString(), r.Revision), new(r.Origin == "import" ? "Importado" : "Feito aqui", r.Origin), When(r.CreatedUtcMs), When(r.ApprovedUtcMs), r.Active ? new("Em uso", 1, "Acc") : new("", 0))), 1);
        Buttons();
    }
    private ProfileRow? Picked => (_saved.SelectedItem as Row)?.Tag is int i ? _rows.FirstOrDefault(r => r.Revision == i) : null;
    private void Use(Action<ProfileRow> f) { if (Picked is { } r) f(r); }
    private void Buttons()
    {
        _open.IsEnabled = _out.IsEnabled = _duplicate.IsEnabled = _mid.IsEnabled = _quiet.IsEnabled = Picked is not null;
        _drop.IsEnabled = Picked is { Active: false }; _on.IsEnabled = Picked is { Active: false } && _h is { Control: null };
    }
    internal void Open(ProfileRow r) => Open(r, null);
    /// <param name="keep">Nulo abre o próprio perfil. 1 é uma cópia igual; menos que isso, uma versão mais silenciosa.</param>
    private async void Open(ProfileRow r, double? keep)
    {
        string? j = null;
        if (!_editor.CanLeave() || !await W.Ask(async p => j = await p.AskAsync<string>(Op.ProfileGet, new RevisionRequest(r.Revision)))) return;
        var profile = ThermalProfile.FromJson(j!);
        if (keep is { } k)
        {
            var name = (profile.Name.Length > 45 ? profile.Name[..45].TrimEnd() : profile.Name) + k switch { Quieter.Balanced => " equilibrado", Quieter.Silent => " silencioso", _ => " (cópia)" };
            _editor.Take(Quieter.Of(profile, k, Draft.NewId(), name), null, "user");
        }
        else _editor.Take(profile, r.Revision, r.Origin);
        Tab(Main);
    }
    internal async Task<bool> Activate(int revision, string name)
    {
        ThermalProfile? t = null; ProfileCheck? c = null;
        if (!await W.Ask(async p => { var j = await p.AskAsync<string>(Op.ProfileGet, new RevisionRequest(revision)); t = ThermalProfile.FromJson(j); c = await p.AskAsync<ProfileCheck>(Op.ProfileCheck, j); })) return false;
        if (c!.Issues.FirstOrDefault(i => i.Fatal) is { } bad) { MessageBox.Show(W, $"{(bad.Path.Length > 0 ? bad.Path + ": " : "")}{bad.Text}\n\nAbra o perfil em Ventoinhas para corrigir.", "O perfil não pode ser ativado", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        var ours = t!.Channels.Where(x => x.Mode != ChannelMode.Firmware).ToArray();
        var l = string.Join("\n", ours.Take(12).Select(x => $"•  {(Row(x.Control) is { } r ? Say.Control(r) : x.Control)}: {(x.Mode == ChannelMode.Manual ? $"fixa em {x.ManualPct:0} %" : $"curva {t.Nodes.FirstOrDefault(n => n.Id == x.Curve)?.Name}")}"));
        // Quem já está no comando só troca a curva: sem pergunta de novo
        if (_h?.Profile is null && !Parts.Sure(W, $"Ativar {name}", ours.Length == 0 ? "Este perfil deixa todas as ventoinhas no automático." : $"O Lastro passa a comandar:\n\n{l}\n\nAs outras continuam no automático. Se uma leitura falhar ou esquentar demais, a ventoinha vai a 100 % ou volta ao automático.")) return false;
        if (!await W.Ask(p => p.AskAsync<bool>(Op.ProfileActivate, new RevisionRequest(revision)))) return false;
        Told($"{name} ativado");
        if (_v is { } v) Show(v);
        return true;
    }
    private async void Erase(ProfileRow r)
    {
        if (!Parts.Sure(W, "Excluir perfil", $"A versão {r.Revision} de {r.Name} será apagada. Não dá para desfazer.")) return;
        if (await W.Ask(p => p.AskAsync<bool>(Op.ProfileDelete, new RevisionRequest(r.Revision))) && _v is { } v) { Told("Perfil excluído"); Show(v); }
    }
    private async void Export(ProfileRow r)
    {
        string? j = null;
        if (!await W.Ask(async p => j = await p.AskAsync<string>(Op.ProfileGet, new RevisionRequest(r.Revision)))) return;
        var d = new Microsoft.Win32.SaveFileDialog { FileName = string.Concat(r.Name.Split(Path.GetInvalidFileNameChars())) + ".lastro-perfil.json", Filter = Lang.Show("Perfil do Lastro|*.json") };
        if (d.ShowDialog(W) != true) return;
        try { File.WriteAllText(d.FileName, j); Told("Salvo em " + Path.GetFileName(d.FileName)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Told("Não deu para salvar: " + e.Message); }
    }

    // Importação ------------------------------------------------------------------------------------------------
    internal void PickFile()
    {
        var known = OtherCurves.Folder;
        var d = new Microsoft.Win32.OpenFileDialog { Filter = Lang.Show("Perfil ou configuração|*.json"), Title = Lang.Show("Escolher perfil do Lastro ou configuração de outro programa") };
        if (Directory.Exists(known)) d.InitialDirectory = known;
        if (d.ShowDialog(W) == true) Import(d.FileName);
    }
    internal async void Import(string file)
    {
        byte[] b;
        try { if (new FileInfo(file).Length > CurveImport.MaxBytes) throw new InvalidDataException("O arquivo passa de 2 MB."); b = File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Told("Não deu para ler: " + e.Message); return; }
        if (_inv is null && !await W.Ask(async p => _inv = await p.AskAsync<Inventory>(Op.ThermalInventory))) return;
        try
        {
            var text = Encoding.UTF8.GetString(b).TrimStart('﻿');
            if (text.Contains("\"FanControl\"", StringComparison.Ordinal)) { Review(CurveImport.Read(b, _inv!), b); return; }
            var own = ThermalProfile.FromJson(text);
            if (!_editor.CanLeave()) return;
            _editor.Take(own with { Id = Draft.NewId() }, null, "import"); Tab(Main); Told("Perfil aberto. Confira e salve");
        }
        catch (InvalidDataException e) { MessageBox.Show(W, e.Message, "Não dá para importar", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void CloseImport() { _import.Content = null; _list.Visibility = Visibility.Visible; }

    /// <summary>O que veio, o que virou e o que ficou de fora, antes de qualquer coisa valer.</summary>
    private void Review(ImportResult r, byte[] original)
    {
        Tab("Perfis"); _list.Visibility = Visibility.Collapsed;
        var t = new Table(); AutomationProperties.SetName(t, "Correspondência entre o arquivo e este PC");
        t.Show([new("No arquivo", false), new("Tipo", false, 110), new("Neste PC", false), new("Situação", true, 120)], r.Matches.Select(m => new Row(m.Theirs, new(m.Name.Length > 0 ? m.Name : m.Theirs, m.Name, "Ink"), new(m.Kind, m.Kind), new(m.Ours is { } o ? Ours(o) : "–", m.Ours),
            m.How switch { MatchKind.Same => new("Igual", 2, "Acc"), MatchKind.Guess => new("Confira", 1, "Warn"), _ => new("Não achado", 0, "Crit") })), 3, false);
        var names = true;
        var words = new StackPanel { Width = 320 };
        words.Children.Add(Ui.Head("O que veio"));
        foreach (var (n, x) in new[] { ("Versão do arquivo", r.Version), ("Curvas e sensores criados", r.Profile.Nodes.Length.ToString()), ("Ventoinhas ligadas lá", r.Profile.Channels.Count(c => c.Mode != ChannelMode.Firmware).ToString()), ("Nomes dados por você", r.Names.Count.ToString()) }) words.Children.Add(Ui.Fact(n, x));
        if (r.Names.Count > 0) words.Children.Add(SettingsPage.Line("Usar os nomes de lá", "Só onde ainda não há um nome seu", Ui.Switch("Usar os nomes do arquivo", true, x => names = x)));
        foreach (var n in r.Notes) words.Children.Add(Ui.Text("•  " + n, 12.5, margin: new(0, 8, 0, 0), wrap: true));
        if (r.Unknown.Count > 0) words.Children.Add(Ui.Text($"O Lastro não conhece {r.Unknown.Count} {(r.Unknown.Count == 1 ? "campo" : "campos")} deste arquivo, e nada deles foi trazido: {string.Join(", ", r.Unknown.Take(12))}{(r.Unknown.Count > 12 ? "…" : "")}", 12.5, ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
        words.Children.Add(Ui.Text("O arquivo original não é alterado, e o Lastro guarda uma cópia dele. Nada passa a valer agora: você confere tudo na próxima tela e só depois ativa.", 12.5, ink: "Ink2", margin: new(0, 12, 0, 12), wrap: true));
        var go = Ui.Button("Usar esta configuração", async () =>
        {
            if (!_editor.CanLeave()) return;
            Copy(r.Sha256, original);
            if (names) await Names(r.Names);
            _editor.Take(r.Profile, null, "import"); CloseImport(); Tab(Main);
        });
        go.SetResourceReference(StyleProperty, "Main");
        var no = Ui.Button("Cancelar", CloseImport); no.Margin = new(6, 0, 0, 0);
        words.Children.Add(Ui.Across(go, no));
        _import.Content = Pad(Ui.Columns((1, t), (0, Ui.VRule()), (0, new ScrollViewer { Content = words, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false })), 0, 0, 0, 12);
    }
    private string Ours(string key) => Row(key) is { } c ? Say.Control(c) : _h?.Sensors.FirstOrDefault(s => s.Key == key) is { } s ? Say.Full(s, _h.Sensors) : key;
    private static void Copy(string sha, byte[] b)
    {
        try
        {
            var d = Path.Combine(Path.GetDirectoryName(UserPrefs.File)!, "importados"); Directory.CreateDirectory(d);
            var f = Path.Combine(d, $"importado-{sha[..16]}.json");
            if (!File.Exists(f)) File.WriteAllBytes(f, b);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a cópia é comodidade: o original continua no lugar */ }
    }
    private async Task Names(IReadOnlyDictionary<string, string> names)
    {
        foreach (var (key, name) in names)
        {
            var c = Row(key);
            if (_h?.Sensors.FirstOrDefault(s => c is null ? s.Key == key : s.Id == c.NameId) is { Alias: null } s && name != s.Name && !await W.Ask(p => p.AskAsync<bool>(Op.SensorEdit, new SensorEditRequest(s.Id, name.Length > 60 ? name[..60] : name, s.Favorite, s.Hidden)))) return;
        }
    }
}
