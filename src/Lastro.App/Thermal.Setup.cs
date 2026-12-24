using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Configuração guiada. Associações ficam no rascunho e só mudam um perfil quando a pessoa confirma.</summary>
internal sealed class ThermalSetup : Grid
{
    private static readonly string[] Steps = ["Inventário", "Modo de uso", "Pareamento", "Calibração", "Revisão"];
    private readonly FansPage _page;
    private readonly MainWindow _window;
    /// <summary>Linha de nome e valor não atravessa a janela inteira.</summary>
    private static Grid Column(UIElement e)
    {
        var g = new Grid { Children = { e } };
        g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MaxWidth = 860 });
        return g;
    }
    private readonly StackPanel _steps = new(), _content = new();
    private readonly TextBlock _status = Ui.Text("", 12.5, ink: "Ink2", wrap: true);
    private readonly Button _back, _next, _cancel;
    private readonly Dictionary<string, ThermalSetupPair> _pairs = new(UserPrefs.Now.ThermalSetupPairs ?? [], StringComparer.Ordinal);
    private int _step = UserPrefs.Now.ThermalSetupStep;
    private bool _allowTests, _refreshing, _accepted, _pairing;
    private string? _selected, _job;
    private CalibrationStatus? _last;
    private Task<bool>? _start;
    private Task? _cancelTask;
    public bool HasOperation => _job is not null;

    public ThermalSetup(FansPage page, MainWindow window)
    {
        (_page, _window) = (page, window);
        _back = Ui.Button("Voltar", () => SetStep(_step - 1, fromKeyboard: true));
        _next = Ui.Button("Continuar", Next);
        _next.SetResourceReference(FrameworkElement.StyleProperty, "Main");
        _cancel = Ui.Button("Cancelar configuração", Cancel);
        foreach (var b in new[] { _next, _cancel }) b.Margin = new(8, 0, 0, 0);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        var body = new ScrollViewer { Content = Column(_content), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var footer = Ui.Stack(Ui.Rule(), _status, Ui.Across(_back, _next, _cancel));
        _status.Margin = new(0, 8, 0, 8);
        Children.Add(Ui.Rows((0, _steps), (0, Ui.Rule()), (1, body), (0, footer)));
        Refresh();
    }

    public void Choose(string key)
    {
        _selected = key; _allowTests = true; // veio pedir a medição desta ventoinha; cada uma ainda pede confirmação
        SetStep(2, fromKeyboard: true);
    }

    public void Refresh()
    {
        _steps.Children.Clear();
        _steps.Children.Add(Ui.Text(_step < Steps.Length ? $"Etapa {_step + 1} de {Steps.Length} · {Steps[_step]}" : "Configuração concluída", 18, true, margin: new(0, 0, 0, 10)));
        _content.Children.Clear();
        _content.Margin = new(0, 12, 12, 14);
        _back.Visibility = _step is > 0 and < 5 ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Visibility = _step < 5 ? Visibility.Visible : Visibility.Collapsed;
        _next.Content = _step switch { 2 or 3 => "Continuar", 4 => "Concluir", 5 => "Abrir perfis", _ => "Continuar" };
        _back.IsEnabled = _next.IsEnabled = !HasOperation && !_refreshing;
        if (_step == 0 && _page.Now is null) _next.Content = "Continuar sem inventário";
        switch (_step)
        {
            case 0: Inventory(); break;
            case 1: Mode(); break;
            case 2: Pair(); break;
            case 3: Calibration(); break;
            case 4: Review(); break;
            default:
                Note("As leituras disponíveis aparecem em Temperaturas. O firmware continua decidindo a velocidade nas ventoinhas que já estavam sob controle dele.");
                _content.Children.Add(Action("Reabrir assistente", () => SetStep(0, fromKeyboard: true)));
                break;
        }
    }

    private void Inventory()
    {
        _content.Children.Add(Ui.Head("Peças encontradas"));
        if (_page.Now is { } h)
        {
            _content.Children.Add(Ui.Fact("Sensores de temperatura", h.Sensors.Count(s => s.Kind == SensorKind.Temperature && s.Present).ToString(Time.Pt)));
            _content.Children.Add(Ui.Fact("Medidores de rotação", _page.Meters.Count().ToString(Time.Pt)));
            _content.Children.Add(Ui.Fact("Controles identificados", h.Controls.Length.ToString(Time.Pt)));
            if (h.Simulated) Note("Placa simulada. Este inventário é de demonstração.", "Warn");
            foreach (var source in h.Sources)
                _content.Children.Add(SettingsPage.Line(source.Name, source.Detail, Ui.Text(source.Ok ? "Disponível" : "Indisponível", ink: source.Ok ? "Acc" : "Warn")));
        }
        else Note("Aguardando o inventário do gravador. É possível continuar em observação.", "Warn");
        var refresh = Action(_refreshing ? "Atualizando…" : "Atualizar inventário", Scan);
        refresh.IsEnabled = !_refreshing;
        _content.Children.Add(refresh);
    }

    private void Mode()
    {
        var h = _page.Now;
        _content.Children.Add(Ui.Head("Escolha como usar"));
        Note(h?.Control ?? (h is null ? "O gravador precisa responder para verificar conflitos e permissões." : "O gravador permite verificar os canais elegíveis que estão com o firmware."));
        var eligible = h?.Controls.Any(_page.CanTest) == true;
        var check = new CheckBox { Content = "Habilitar etapas de medição nesta sessão do assistente", IsChecked = _allowTests && eligible, IsEnabled = eligible, Margin = new(0, 12, 0, 6) };
        check.SetResourceReference(Control.ForegroundProperty, "Ink");
        check.Checked += (_, _) => _allowTests = true;
        check.Unchecked += (_, _) => _allowTests = false;
        _content.Children.Add(check);
        Note("Mantenha a opção desmarcada para acompanhar temperaturas e rotação. Cada medição exige confirmação e depende da autorização do gravador.");
        if (!eligible) Note("Medições indisponíveis. Você pode revisar os pares informados pelas peças e montar um perfil em modo firmware.", "Warn");
    }

    private ControlRow? PickControl()
    {
        var controls = _page.Now?.Controls ?? [];
        if (controls.Length == 0) { Note("Nenhum controle apareceu no inventário."); return null; }
        var c = controls.FirstOrDefault(x => x.Key == _selected) ?? controls[0];
        _selected = c.Key;
        var pick = Parts.Pick("Ventoinha a configurar", controls.Select(x => (x.Key, $"{Say.Control(x)} · {x.Hardware}")).ToArray(),
            _selected, key => { _selected = key; Refresh(); });
        pick.IsEnabled = !HasOperation;
        _content.Children.Add(pick);
        return c;
    }

    private void Pair()
    {
        if (PickControl() is not { } c) return;
        Note("Escolha qual medidor acompanha esta ventoinha. A medição assistida compara a resposta dos medidores enquanto a velocidade varia em patamares supervisionados.");
        var meters = _page.Meters.ToArray();
        var selected = Meter(c);
        _content.Children.Add(Ui.Fact("Medidor escolhido", meters.FirstOrDefault(x => x.Key == selected)?.Title ?? "Sem medidor"));
        if (_last is { Control: var key, Pairing: { } result } && key == c.Key)
        {
            foreach (var candidate in result.Candidates)
            {
                var button = Ui.Button("Confirmar este par", () => ConfirmPair(c, new(candidate.Key)), $"Confirmar {candidate.Name} como medidor de {Say.Control(c)}");
                _content.Children.Add(SettingsPage.Line(candidate.Name, $"Variação observada: {Time.N(candidate.DeltaRpm)} RPM", button));
            }
            if (result.Candidates.Length == 0) Note("A medição não encontrou resposta consistente em nenhum medidor.", "Warn");
        }
        var options = meters.Select(m => (new ThermalSetupPair(m.Key), Say.Full(m, meters)))
            .Prepend((new ThermalSetupPair(null), "Usar o medidor informado pela peça"))
            .Prepend((new ThermalSetupPair(null, true), "Sem medidor de rotação")).ToArray();
        var manual = Parts.Pick("Escolher manualmente o medidor", options, _pairs.GetValueOrDefault(c.Key), x => ConfirmPair(c, x), "Escolher manualmente");
        manual.IsEnabled = !HasOperation;
        _content.Children.Add(manual);
        var start = Action("Detectar medidor", () => Start(c, pair: true));
        start.IsEnabled = !HasOperation && _allowTests && _page.CanTest(c) && meters.Any(s => s.Source == c.Source);
        _content.Children.Add(start);
        if (!start.IsEnabled && !HasOperation) Note("Para medir, confirme o modo de uso e deixe a ventoinha sob gestão do firmware.", "Ink2");
    }

    private void Calibration()
    {
        if (PickControl() is not { } c) return;
        var meter = Meter(c);
        Note(meter is { } k ? $"Medidor: {_page.Meters.FirstOrDefault(x => x.Key == k)?.Title ?? k}." : "Volte ao pareamento para escolher um medidor.");
        var cal = _page.Calibrated.FirstOrDefault(r => r.Control == c.Key && (r.RpmSensor == meter || r.Format == 1 && meter == c.Rpm));
        if (cal is not null)
        {
            _content.Children.Add(Ui.Fact("Pico medido", Say.V(SensorKind.Rpm, cal.MaxRpm)));
            _content.Children.Add(Ui.Fact("Patamares", cal.Points.Length.ToString(Time.Pt)));
            if (cal.Unstable is { } bands)
                Note(bands.Length == 0 ? "Sem instabilidade detectada nos patamares medidos." : "Faixas instáveis: " + string.Join(", ", bands.Select(b => $"{b.FromPct:0.#}–{b.ToPct:0.#} %")));
        }
        var start = Action(cal is null ? "Iniciar calibração" : "Recalibrar", () => Start(c, pair: false));
        start.IsEnabled = !HasOperation && _allowTests && _page.CanTest(c) && _page.Meters.Any(m => m.Key == meter);
        _content.Children.Add(start);
        Note("Etapa opcional. Faça a medição com o PC em repouso. O gravador guarda o resultado quando a coleta termina com sucesso.");
    }

    private void Review()
    {
        _content.Children.Add(Ui.Head("Associações para o rascunho"));
        if (_pairs.Count == 0) Note("Nenhum par personalizado escolhido. Os pares já informados pelos componentes continuam disponíveis.");
        foreach (var (control, pair) in _pairs)
        {
            var c = _page.Now?.Controls.FirstOrDefault(x => x.Key == control);
            var name = c is null ? "Ventoinha indisponível" : Say.Control(c);
            var remove = Ui.Button("Remover", () => { _pairs.Remove(control); SaveProgress(); Refresh(); }, "Remover associação para " + name);
            var note = pair.IgnoreTachometer ? "Sem medidor de rotação" : pair.Sensor is null ? "Medidor informado pela peça" :
                _page.Meters.FirstOrDefault(x => x.Key == pair.Sensor)?.Title ?? "Medidor indisponível";
            _content.Children.Add(SettingsPage.Line(name, note, remove));
        }
        Note("Concluir leva os pares ao editor de curvas. Eles passam a fazer parte do perfil quando você o salva. Para comandar ventoinhas, a ativação continua sendo uma ação separada.");
        _next.Content = _pairs.Count > 0 ? "Levar ao rascunho" : "Concluir";
    }

    private async void Scan()
    {
        if (_refreshing || HasOperation) return;
        _refreshing = true; Refresh(); Tell("Atualizando o inventário…");
        var refreshed = false;
        if (await _window.Ask(async p => refreshed = await p.AskAsync<bool>(Op.ThermalRefresh)))
            Tell(refreshed ? "Inventário atualizado" : "A atualização ainda está pendente");
        else Tell("O gravador não confirmou a atualização");
        _refreshing = false; Refresh();
    }

    private string? Meter(ControlRow c) => _pairs.GetValueOrDefault(c.Key) is { } pair
        ? pair.IgnoreTachometer ? null : pair.Sensor ?? _page.DefaultMeter(c.Key)
        : c.Rpm;

    private void ConfirmPair(ControlRow c, ThermalSetupPair pair)
    {
        if (HasOperation) return;
        _pairs[c.Key] = pair;
        SaveProgress();
        Refresh(); Tell("Par escolhido para revisão");
    }

    private async void Start(ControlRow c, bool pair)
    {
        if (HasOperation || !_allowTests || !_page.CanTest(c)) return;
        var title = pair ? "Detectar medidor de rotação" : "Calibrar ventoinha";
        if (!Parts.Sure(_window, title, $"{Say.Control(c)} receberá comandos temporários. Deixe o PC em repouso e acompanhe a medição.\n\nSe a leitura falhar ou a temperatura subir, o gravador encerra a medição e solicita a devolução ao firmware.")) return;
        _job = c.Key; _pairing = pair; _last = null; _accepted = false;
        var meter = Meter(c);
        var accepted = false;
        _start = _window.Ask(async p => accepted = pair
            ? await p.AskAsync<bool>(Op.PairDetect, new PairRequest(c.Key))
            : await p.AskAsync<bool>(Op.Calibrate, new CalibrateRequest(c.Key, meter)));
        Refresh(); Tell("Enviando pedido ao gravador…");
        await _start;
        _accepted = accepted && HasOperation;
        if (_accepted) { Tell("Medição iniciada"); return; }
        _job = null; Refresh(); Tell("O gravador recusou a medição");
    }

    public void Operation(CalibrationStatus? status)
    {
        if (!_accepted || status is null || status.Control != _job) return;
        if (status.Running)
        {
            Tell($"{status.Step} · {Time.N(100 * status.Done)} %");
            return;
        }
        _job = null; _accepted = false;
        _last = status;
        Refresh();
        Tell(status.Error ?? (_pairing ? "Confira os medidores encontrados" : "Calibração concluída"));
    }

    public void Leave() { _allowTests = false; if (HasOperation) _ = Abort(); }
    public Task Abort() => _cancelTask ??= AbortRemote();

    private async Task AbortRemote()
    {
        if (_start is { } pending) await pending;
        if (HasOperation)
        {
            var canceled = false;
            await _window.Ask(async p => canceled = await p.AskAsync<bool>(Op.CalibrateCancel));
            Tell(canceled ? "Pedido de cancelamento recebido" : "O gravador não confirmou o cancelamento. Confira o estado da medição.");
        }
        _job = null; _accepted = false;
        Refresh();
        await Task.Yield();
        _cancelTask = null;
    }

    private async void Cancel()
    {
        if (HasOperation)
        {
            await Abort();
            return;
        }
        _pairs.Clear(); _last = null; _selected = null; _allowTests = false;
        SetStep(0, fromKeyboard: false);
        _page.Tab("Ventoinhas");
    }

    private void Next()
    {
        if (HasOperation) return;
        if (_step == 5) { _page.Tab("Perfis"); return; }
        if (_step < 4) { SetStep(_step + 1, fromKeyboard: true); return; }
        var paired = _pairs.Count > 0;
        if (paired && !_page.Edit.ApplyPairings(_pairs)) { Tell("Atualize o inventário ou remova as associações indisponíveis."); return; }
        _pairs.Clear();
        SetStep(5, fromKeyboard: !paired);
        if (paired) _page.Tab("Ventoinhas");
    }

    private void SetStep(int i, bool fromKeyboard)
    {
        _step = Math.Clamp(i, 0, Steps.Length);
        SaveProgress();
        Refresh();
        if (fromKeyboard) _next.Focus();
    }

    private void SaveProgress()
    {
        if (!UserPrefs.Save(UserPrefs.Now with { ThermalSetupStep = _step, ThermalSetupPairs = new(_pairs, StringComparer.Ordinal) }))
            Tell("Não deu para salvar o progresso neste perfil do Windows.");
    }
    private void Tell(string text) => _status.Text = text;
    private void Note(string text, string ink = "Ink2") => _content.Children.Add(Ui.Text(text, ink: ink, margin: new(0, 8, 0, 8), wrap: true));
    private static Button Action(string title, Action run)
    {
        var button = Ui.Button(title, run);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new(0, 8, 0, 0);
        return button;
    }
}
