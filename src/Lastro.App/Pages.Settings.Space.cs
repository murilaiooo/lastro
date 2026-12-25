using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Quanto o histórico de temperaturas pode ocupar, e o que cabe nisso. Toda previsão diz que é estimativa e de onde veio.</summary>
internal sealed class SpacePart : Grid
{
    private static readonly (long? Value, string Text)[] Sizes = [(100_000_000, "100 MB"), (250_000_000, "250 MB"), (500_000_000, "500 MB"), (1_000_000_000, "1 GB"), (5_000_000_000, "5 GB"), (null, "Sem limite")];
    private static readonly Col[] Cols = [new("Guardar", false), new("Previsto", true, 88), new("Se gravar mais", true, 112), new("Limite sugerido", true, 116)];
    private readonly MainWindow W; private readonly Action<string, string> _tell;
    private ThermalStorage? _s; private bool _asking;
    private Grid? _layout;
    private FrameworkElement? _left, _right, _divider;
    private bool _stacked;
    public bool Stacked => _stacked;

    public SpacePart(MainWindow w, Action<string, string> tell)
    {
        (W, _tell) = (w, tell);
        Children.Add(Ui.Text("Lendo o que está guardado.", ink: "Ink2"));
        SizeChanged += (_, e) => { if (e.WidthChanged && (e.NewSize.Width < 780) != _stacked) ArrangeColumns(); };
    }

    public async void Load()
    {
        if (_asking) return;
        _asking = true;
        if (await W.Ask(async p => _s = await p.AskAsync<ThermalStorage>(Op.ThermalStorage)) && !IsKeyboardFocusWithin) Build();
        _asking = false;
    }

    private static string Mb(double b) => b < 1e6 ? "< 1 MB" : b < 1e8 ? Time.N(b / 1e6, 1) + " MB" : Time.Bytes(b);
    private static double[] Caps(QuotaPolicy p) => [.. Enumerable.Range(0, 4).Select(i => p.Days(i) is { } d ? d : double.PositiveInfinity)];

    private void Build()
    {
        if (_s is not { } s) return;
        var p = s.Policy; var r = s.Rate;
        static UIElement Line(string n, string note, params UIElement[] e) => SettingsPage.Line(n, note, e);

        // Quanto já usa
        var used = new Gauge { Height = 10 }; used.Show(s.Used, p.QuotaBytes, s.PinnedCost);
        var state = s.QuotaBlocked ? p.Action == QuotaAction.PauseHistory ? ("O histórico de temperaturas parou: o limite foi atingido.", "Crit") : ("O limite está tomado por trechos protegidos.", "Crit") : s.VolumeLow ? ("O disco está quase cheio. O detalhe novo não é guardado até haver espaço.", "Crit") : ((string, string)?)null;
        var head = Ui.Stack(Ui.Text(p.QuotaBytes is { } q ? $"{Mb(s.Used)} de {Time.Bytes(q)}" : $"{Mb(s.Used)}, sem limite", 22, true), Ui.Text(s.PinnedCost > 0 ? $"{Mb(s.PinnedCost)} em trechos protegidos, que nunca saem sozinhos" : "Só temperaturas e ventoinhas. O resto do histórico do Lastro não entra nesta conta", 12.5, ink: "Ink2", margin: new(0, 2, 0, 10), wrap: true), used);
        head.Margin = new(0, 0, 0, 10);
        if (state is { } bad) head.Children.Add(Ui.Text(bad.Item1, ink: bad.Item2, margin: new(0, 10, 0, 0), wrap: true));
        if (s.Waiting is { } wait)
        {
            var undo = Ui.Button("Manter como está", async () => { if (await W.Ask(x => x.AskAsync<bool>(Op.ThermalPolicyCancel))) { _tell("Mudança cancelada", "Acc"); Load(); } });
            head.Children.Add(SettingsPage.Line($"Passa a {(wait.QuotaBytes is { } wq ? Time.Bytes(wq) : "sem limite")} em {(s.WaitingUtcMs is { } at ? Time.Local(at).ToString(Time.F("d 'de' MMMM, HH:mm"), Time.Pt) : "breve")}", "Até lá nada é apagado por causa desta mudança", undo));
        }

        // Escolhas
        var pick = Parts.Pick("Limite de espaço", [.. Sizes.Select(x => (x.Value ?? -1, x.Text)), (-2L, "Outro tamanho…")], p.QuotaBytes ?? -1, v =>
        {
            if (v == -2) Parts.Prompt(this, "Limite em MB, de 20 a 100.000", ((p.QuotaBytes ?? 250_000_000) / 1_000_000).ToString(), "Usar", t => { if (long.TryParse(t, out var mb) && mb is >= 20 and <= 100_000) Try(p with { Mode = QuotaMode.Size, QuotaBytes = mb * 1_000_000 }); else _tell("Use um número de 20 a 100.000", "Crit"); }, 7);
            else Try(p with { Mode = v < 0 ? QuotaMode.Unlimited : QuotaMode.Size, QuotaBytes = v < 0 ? null : v });
        }, Time.Bytes(p.QuotaBytes ?? 0));
        double Fixed() => s.FixedCost + s.PinnedCost;
        long Suggest(double days) => Math.Max(QuotaPolicy.Smallest, QuotaMath.Recommend(QuotaMath.Forecast(days * r.Duty, Fixed(), r.PerDayHigh, Caps(p))));
        int[] goals = [7, 30, 90, 180, 365, 730];
        var goal = Parts.Pick("Dias que você quer guardar", [.. goals.Select(d => (d, $"{(d < 365 ? $"{d} dias" : d == 365 ? "1 ano" : "2 anos")}, {Time.Bytes(Suggest(d))}"))], p.Mode == QuotaMode.Horizon ? p.HorizonDays : 0, d => Try(p with { Mode = QuotaMode.Horizon, HorizonDays = d, QuotaBytes = Suggest(d) }), "Escolher");
        Button Days(string label, int tier, (int, string)[] o, Func<int, QuotaPolicy> set) => Parts.Pick(label, [.. o], p.Days(tier) ?? 0, d => Try(set(d)), $"{p.Days(tier)} dias");
        var left = new StackPanel();
        foreach (var e in new[]
        {
            head, Ui.Rule(),
            Line("Limite de espaço", "Ao chegar perto, os registros mais antigos saem sozinhos", pick), Line("Ou diga por quanto tempo", "O Lastro escolhe o limite pela previsão ao lado, com folga", goal),
            Line("Quando encher", p.Action == QuotaAction.PauseHistory ? "As temperaturas param de ser guardadas. A proteção e as curvas continuam" : "Trechos protegidos nunca entram na limpeza", Parts.Pick("O que fazer quando encher", [(QuotaAction.EvictOldest, "Apagar o mais antigo"), (QuotaAction.PauseHistory, "Parar de guardar")], p.Action, a => Try(p with { Action = a }))),
            Line("O que sai primeiro", "Resumos ocupam pouco e contam anos. Leituras ocupam muito e contam dias", Parts.Pick("O que sai primeiro", [(EvictOrder.KeepSummary, "As leituras, depois os resumos"), (EvictOrder.KeepRecent, "O mais antigo de tudo")], p.Order, o => Try(p with { Order = o }))),
            Line("Leituras completas", "Cada valor lido", Days("Guardar leituras completas por", 0, [(3, "3 dias"), (7, "7 dias"), (14, "14 dias"), (30, "30 dias")], d => p with { RawDays = d })),
            Line("Resumo por minuto", "Mínima, média e máxima", Days("Guardar o resumo por minuto por", 1, [(30, "30 dias"), (90, "90 dias"), (180, "6 meses"), (365, "1 ano")], d => p with { MinuteDays = d, HourDays = Math.Max(p.HourDays, d) })),
            Line("Resumo por hora", "", Days("Guardar o resumo por hora por", 2, [(365, "1 ano"), (1095, "3 anos"), (1825, "5 anos"), (3650, "10 anos")], d => p with { HourDays = d })),
            Line("Resumo por dia", "", Days("Guardar o resumo por dia por", 3, [(0, "Para sempre"), (1825, "5 anos"), (3650, "10 anos")], d => p with { DayDays = d == 0 ? null : d })),
        }) left.Children.Add(e);

        // Previsão
        var right = new StackPanel();
        right.Children.Add(Ui.Head("Previsão"));
        right.Children.Add(Ui.Text(r.Confidence switch { Confidence.Calibrated => $"Estimativa pela gravação deste PC, em {Time.N(r.OnDays, 1)} dias ligados, com {r.Sensors} sensores.", Confidence.Provisional => $"Estimativa provisória: só {Time.N(r.OnDays, 1)} dias ligados medidos até agora, com {r.Sensors} sensores.", _ => $"Estimativa inicial para {r.Sensors} sensores, antes de medir este PC. Fica mais certa depois de um dia ligado." } + $" O PC fica ligado {Time.N(r.Duty * 24, 0)} h por dia.", 12.5, ink: "Ink2", margin: new(0, 2, 0, 8), wrap: true));
        var t = new Table(); AutomationProperties.SetName(t, "Espaço previsto por tempo guardado");
        t.Show(Cols, new[] { 7, 30, 90, 365 }.Select(d => { double f = QuotaMath.Forecast(d * r.Duty, Fixed(), r.PerDay, Caps(p)), h = QuotaMath.Forecast(d * r.Duty, Fixed(), r.PerDayHigh, Caps(p)); return new Row(d, new(d == 365 ? "1 ano" : $"{d} dias", d, "Ink"), new(Mb(f), f, "Ink"), new(Mb(h), h), new(Time.Bytes(Suggest(d)), (double)Suggest(d))); }));
        t.Height = 34 * 5 + 2; right.Children.Add(t);
        if (p.QuotaBytes is { } lim)
        {
            var days = QuotaMath.Horizon(lim, Fixed(), r.PerDay, Caps(p)) / Math.Max(.01, r.Duty);
            var reach = QuotaMath.Reach(lim, Fixed(), r.PerDay, Caps(p), p.Order);
            string[] what = ["leituras", "minutos", "horas", "dias"];
            right.Children.Add(Ui.Text(double.IsInfinity(days) || days > 3650 ? $"Com {Time.Bytes(lim)}, tudo cabe nos prazos ao lado por mais de 10 anos." : $"Com {Time.Bytes(lim)}, o histórico completo cabe por cerca de {(days >= 730 ? $"{days / 365:0} anos" : $"{Math.Max(1, days):0} dias")}. Depois disso: {string.Join(", ", reach.Select((x, i) => $"{what[i]} de {(x >= 730 ? $"{Math.Min(99, x / 365):0} anos" : $"{Math.Max(0, x):0} dias")}"))}.", margin: new(0, 12, 0, 16), wrap: true));
        }
        right.Children.Add(Ui.Text("Agora no disco", 13, true, margin: new(0, 8, 0, 4)));
        string Since(int i) => s.OldestUtcMs[i] is { } u ? $"{Mb(s.Cost[i])}, desde {Time.Local(u).ToString(Time.F("d MMM yyyy"), Time.Pt)}" : "Nada ainda";
        foreach (var (n, v) in new[] { ("Leituras", Since(0)), ("Minutos", Since(1)), ("Horas", Since(2)), ("Dias", Since(3)), ("Leituras recentes, quando houver 7 dias", "Cerca de " + Mb(s.JournalBytes)), ("Banco inteiro do Lastro", Time.Bytes(s.DbBytes)), ("Cópias de segurança", Time.Bytes(s.BackupBytes)), ("Livre no disco", Time.Bytes(s.VolumeFree)) }) right.Children.Add(Ui.Fact(n, v));
        if (s.LastClean is { } c) right.Children.Add(Ui.Text($"Última limpeza, {Time.Local(c.UtcMs).ToString(Time.F("d MMM, HH:mm"), Time.Pt)}: {c.Detail}", 12.5, ink: "Ink2", margin: new(0, 10, 0, 0), wrap: true));

        Children.Clear();
        (_left, _right, _divider) = (left, right, Ui.VRule(24, 24));
        Children.Add(_layout = new() { Children = { _left, _divider, _right } });
        ArrangeColumns();
    }

    private void ArrangeColumns()
    {
        if (_layout is null || _left is null || _right is null || _divider is null) return;
        _stacked = ActualWidth is > 0 and < 780;
        _layout.ColumnDefinitions.Clear();
        _layout.RowDefinitions.Clear();
        if (_stacked)
        {
            _layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
            _layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
            SetColumn(_right, 0); SetRow(_right, 1);
            _right.Margin = new(0, 24, 0, 0);
            _divider.Visibility = Visibility.Collapsed;
        }
        else
        {
            _layout.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            _layout.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            _layout.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            SetColumn(_divider, 1); SetColumn(_right, 2); SetRow(_right, 0);
            _right.Margin = default;
            _divider.Visibility = Visibility.Visible;
        }
        W.Refit();
    }

    /// <summary>Antes de diminuir, diz quanto sai. E a mudança que apaga espera um dia, para poder voltar atrás.</summary>
    private async void Try(QuotaPolicy n)
    {
        if (_s is not { } s || n == s.Policy) return;
        if (!n.Valid) { _tell("Os resumos precisam durar pelo menos tanto quanto as leituras", "Crit"); return; }
        if (n.Shrinks(s.Policy))
        {
            QuotaPreview? v = null;
            if (!await W.Ask(async p => v = await p.AskAsync<QuotaPreview>(Op.ThermalPreview, n))) return;
            if (v!.Blocked && n.QuotaBytes is not null) { MessageBox.Show(W, $"Os trechos protegidos não cabem nesse limite. O menor que funciona agora é {Time.Bytes(v.MinimumBytes)}.", "Limite pequeno demais", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (!Parts.Sure(W, "Guardar menos", (v.FreedBytes > 0 ? $"Cerca de {Mb(v.FreedBytes)} do histórico mais antigo serão apagados." : "Nada precisa ser apagado agora, mas o histórico vai alcançar menos tempo.") + "\n\nA mudança vale daqui a 24 horas. Até lá dá para cancelar. O que for apagado não volta, a não ser por uma cópia de segurança.")) return;
        }
        if (await W.Ask(p => p.AskAsync<bool>(Op.ThermalPolicy, n))) { _tell(n.Shrinks(s.Policy) ? "Vale daqui a 24 horas" : "Salvo no gravador", "Acc"); _s = null; Focusable = false; await W.Ask(async p => _s = await p.AskAsync<ThermalStorage>(Op.ThermalStorage)); Build(); }
    }
}

/// <summary>Barra do que está usado, com a parte protegida marcada.</summary>
internal sealed class Gauge : Drawn
{
    private double _used, _pinned;
    private bool _none;
    public void Show(long used, long? limit, long pinned)
    {
        (_none, _used, _pinned) = (limit is null, limit is { } l ? Math.Clamp((double)used / l, 0, 1) : 0, limit is { } m ? Math.Clamp((double)pinned / m, 0, 1) : 0);
        AutomationProperties.SetName(this, limit is null ? "Sem limite de espaço" : $"{_used * 100:0} por cento do limite em uso"); InvalidateVisual();
    }
    protected override void OnRender(System.Windows.Media.DrawingContext dc)
    {
        dc.DrawRoundedRectangle(B("Rule"), null, new(0, 0, ActualWidth, ActualHeight), 4, 4);
        if (_none) return;
        dc.DrawRoundedRectangle(B(_used > .97 ? "Warn" : "Acc"), null, new(0, 0, Math.Max(4, ActualWidth * _used), ActualHeight), 4, 4);
        if (_pinned > 0) dc.DrawRoundedRectangle(B("Ink2"), null, new(0, 0, Math.Max(4, ActualWidth * _pinned), ActualHeight), 4, 4);
    }
}
