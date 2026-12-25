using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Como a térmica é dita na tela. Um lugar só para nome, unidade, estado e motivo.</summary>
internal static class Say
{
    /// <summary>Máxima e média de cada peça num trecho (C1, C2). Só o que foi medido nele. Nulo se o serviço não respondeu.</summary>
    public static async Task<(bool Simulated, List<(string Name, string Text)> Facts)?> Heat(MainWindow w, long from, long to)
    {
        ThermalLive? h = null; SensorStat[] st = [];
        if (!await w.Ask(async p =>
        {
            h = await p.AskAsync<ThermalLive>(Lastro.Contracts.Op.ThermalLive);
            var ids = h.Sensors.Where(x => x is { Kind: SensorKind.Temperature or SensorKind.Rpm, Hidden: false }).Take(200).Select(x => x.Id).ToArray();
            if (ids.Length > 0) st = await p.AskAsync<SensorStat[]>(Lastro.Contracts.Op.ThermalStats, new ThermalStatsRequest(ids, from, to));
        })) return null;
        var all = st.Select(x => (S: h!.Sensors.First(y => y.Id == x.Id), V: x)).ToArray(); var l = new List<(string, string)>();
        foreach (var (g, n) in new[] { ("cpu", "Processador"), ("gpu", "Placa de vídeo"), ("nvme", "SSD"), ("board", "Placa-mãe") })
            if (all.Where(x => x.S.Kind == SensorKind.Temperature && x.S.Key.Length > 0 && SensorGroup.Of(x.S.Key) == g && !SensorGroup.Unsure(x.S.Name) && !(g == "board" && x.S.Name.StartsWith("Processador", StringComparison.Ordinal))).OrderByDescending(x => x.V.Max).FirstOrDefault() is { S: not null } top) l.Add((n, $"{C(top.V.Max)} e {C(top.V.Mean)}"));
        if (all.Where(x => x.S.Kind == SensorKind.Rpm).OrderByDescending(x => x.V.Max).FirstOrDefault() is { S: not null, V.Max: > 0 } fan) l.Add(("Ventoinha mais rápida", $"{Time.N(fan.V.Max)} RPM"));
        return (h!.Simulated, l);
    }
    public static string Degrees => TemperatureDisplay.Name(UserPrefs.Now.Fahrenheit);
    public static string CUnit => TemperatureDisplay.Unit(UserPrefs.Now.Fahrenheit);
    public static string Unit(SensorKind k) => k switch { SensorKind.Temperature => CUnit, SensorKind.Rpm => "RPM", SensorKind.Voltage => "V", _ => "%" };
    public static string V(SensorKind k, double? v) => v is not { } x || !double.IsFinite(x) ? "–" : k switch { SensorKind.Temperature => C(x, 1), SensorKind.Rpm => x == 0 ? "Parada" : Time.N(x) + " RPM", SensorKind.Voltage => Time.N(x, 2) + " V", _ => Time.N(x) + " %" };
    public static string C(double? v, int digits = 0) => TemperatureDisplay.Format(v, UserPrefs.Now.Fahrenheit, digits);
    public static double Scale(double c, bool difference = false) => TemperatureDisplay.ToDisplay(c, UserPrefs.Now.Fahrenheit, difference);
    public static float[] DegreesOf(float[] c) => UserPrefs.Now.Fahrenheit ? Array.ConvertAll(c, value => (float)Scale(value)) : c;
    public static string Pct(double? v) => v is { } x ? Time.N(x) + " %" : "–";
    public static string Why(Quality q) => q switch
    {
        Quality.Missing => "Sem resposta", Quality.Stale => "Leitura velha", Quality.Invalid => "Valor impossível", Quality.Timeout => "Não respondeu a tempo", Quality.AccessDenied => "Sem permissão", Quality.Asleep => "Em repouso",
        Quality.Disconnected => "Não está mais no PC", Quality.NotSupported => "A peça não informa", Quality.Paused => "Gravação pausada", _ => "",
    };
    public static string Mode(ChannelState s) => s switch { ChannelState.Unavailable => "Indisponível", ChannelState.Firmware => "Firmware", ChannelState.Observe => "Só leitura", ChannelState.Armed => "Conferindo", ChannelState.Manual => "Manual", ChannelState.Curve => "Curva", ChannelState.Fault => "Falha", _ => "Devolvendo" };
    public static string ModeInk(ChannelState s) => s switch { ChannelState.Manual or ChannelState.Curve => "Acc", ChannelState.Fault => "Crit", ChannelState.Armed or ChannelState.Releasing => "Warn", _ => "Ink2" };
    public static string Kind(Node n) => n switch
    {
        MixSensor => "Combina sensores", AverageSensor => "Média no tempo", OffsetSensor => "Sensor com ajuste", FileSensor => "Arquivo .sensor", LinearCurve => "Linear", GraphCurve => "Gráfico", MixCurve => "Combina curvas", TriggerCurve => "Gatilho", FlatCurve => "Fixa", SyncCurve => "Acompanha outra", _ => "Automática",
    };
    public static string Op(MixOp o) => o switch { MixOp.Max => "A maior", MixOp.Min => "A menor", MixOp.Average => "Média", MixOp.Sum => "Soma", _ => "Primeira menos as outras" };
    /// <summary>Nome curto da peça, para caber ao lado do sensor.</summary>
    public static string Piece(SensorRow s) => s.Hardware.Length > 34 ? s.Hardware[..33].TrimEnd() + "…" : s.Hardware;
    /// <summary>Com a peça junto só quando dois sensores têm o mesmo nome.</summary>
    public static string Full(SensorRow s, IEnumerable<SensorRow> all) => s.Alias ?? (all.Count(x => x.Kind == s.Kind && x.Title == s.Title) > 1 || s.Name.Length < 5 ? $"{s.Name} · {Piece(s)}" : s.Name);
    public static string Control(ControlRow c) => c.Alias ?? (SensorGroup.Of(c.Key) == "gpu" ? c.Name.Replace("Ventoinha ", "Placa de vídeo ", StringComparison.Ordinal) : c.Name);
    public static string Event(string kind) => kind switch { "perfil" => "Perfil", "calibracao" => "Calibração", "alerta" => "Alerta", "limpeza" or "cota" => "Espaço", "emergencia" => "Emergência", "devolucao" => "Devolução", "assumiu" => "Comando", "parada" => "Ventoinha parada", "peca" => "Peça", _ => kind.Length == 0 ? "" : char.ToUpper(kind[0]) + kind[1..] };
}

internal static class Parts
{
    /// <summary>Campo com nome em cima, num balão perto do botão. Enter confirma, Esc desiste.</summary>
    public static void Prompt(UIElement at, string label, string value, string action, Action<string> apply, int max = 60)
    {
        var shown = Lang.Show(value); var t = new TextBox { Width = 260, Text = shown, MaxLength = max };
        AutomationProperties.SetName(t, label);
        var pop = new Popup { PlacementTarget = at, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true };
        void Go() { pop.IsOpen = false; apply(t.Text.Trim() is var typed && typed == shown ? value : typed); }
        var go = Ui.Button(action, Go); go.Margin = new(10, 0, 0, 0); go.SetResourceReference(FrameworkElement.StyleProperty, "Main");
        var box = new Border { Padding = new(14), CornerRadius = new(6), BorderThickness = new(1), Child = Ui.Stack(Ui.Text(label, 12, true, "Ink2", new(0, 0, 0, 4)), Ui.Across(t, go)) };
        box.SetResourceReference(Border.BackgroundProperty, "Plot"); box.SetResourceReference(Border.BorderBrushProperty, "Ctl");
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } else if (e.Key == Key.Escape) { e.Handled = true; pop.IsOpen = false; at.Focus(); } };
        box.SetResourceReference(FrameworkElement.LayoutTransformProperty, "Zoom");
        pop.Child = box;
        pop.Opened += (_, _) => { t.Focus(); t.SelectAll(); };
        pop.IsOpen = true;
    }

    /// <summary>Número com unidade. Vale ao sair do campo ou com Enter. Fora da faixa, volta ao que era e diz qual é a faixa.</summary>
    public static FrameworkElement Number(string label, double value, double min, double max, string unit, Action<double> set, int digits = 0, double width = 72)
    {
        var format = digits == 0 ? "0" : "0." + new string('#', digits);
        var t = new TextBox { Width = width, Text = value.ToString(format, Time.Pt), TextAlignment = TextAlignment.Right, ToolTip = $"{Lang.Show(label)}{(Lang.English ? ", from" : " de")} {min.ToString(format, Time.Pt)} {(Lang.English ? "to" : "a")} {max.ToString(format, Time.Pt)}{(unit.Length > 0 ? " " + unit : "")}" };
        AutomationProperties.SetName(t, label);
        AutomationProperties.SetHelpText(t, (string)t.ToolTip);
        void Read()
        {
            if (t.Text == value.ToString(format, Time.Pt)) return;
            var ok = Time.Read(t.Text, out var v) && v >= min && v <= max;
            if (!ok) { t.Text = value.ToString(format, Time.Pt); t.SetResourceReference(Control.ForegroundProperty, "Crit"); return; }
            t.SetResourceReference(Control.ForegroundProperty, "Ink");
            v = Math.Clamp(Math.Round(v, digits), min, max);
            if (v == value) return;
            value = v;
            set(v);
        }
        t.LostKeyboardFocus += (_, _) => Read();
        t.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Read(); }
            else if (e.Key is Key.Up or Key.Down && double.TryParse(t.Text, System.Globalization.NumberStyles.Float, Time.Pt, out var v)) { e.Handled = true; t.Text = Math.Clamp(v + (e.Key == Key.Up ? 1 : -1) * (digits > 0 ? .5 : 1), min, max).ToString(format, Time.Pt); Read(); }
        };
        t.PreviewKeyDown += (_, e) => { if (e.Key is Key.Up or Key.Down) { e.Handled = true; t.RaiseEvent(new KeyEventArgs(e.KeyboardDevice, e.InputSource, e.Timestamp, e.Key) { RoutedEvent = Keyboard.KeyDownEvent }); } };
        if (unit.Length == 0) return t;
        var u = Ui.Text(unit, ink: "Ink2", margin: new(8, 0, 0, 0)); (u.VerticalAlignment, u.MinWidth) = (VerticalAlignment.Center, 24);
        return Ui.Across(t, u);
    }

    public static FrameworkElement Temperature(string label, double value, double min, double max, Action<double> set, bool difference = false, int digits = 1, double width = 72)
    {
        var fahrenheit = UserPrefs.Now.Fahrenheit;
        return Number(label, Say.Scale(value, difference), Say.Scale(min, difference), Say.Scale(max, difference), Say.CUnit,
            display => set(Math.Clamp(Math.Round(TemperatureDisplay.ToCelsius(display, fahrenheit, difference), 6), min, max)), digits, width);
    }

    /// <summary>Lista com nomes que podem se repetir: quem decide é a posição.</summary>
    public static Button Pick<T>(string label, IReadOnlyList<(T Value, string Text)> options, T? now, Action<T> set, string empty = "Escolher", double max = 300)
    {
        var i = options.ToList().FindIndex(o => Equals(o.Value, now));
        var text = Ui.Text(i >= 0 ? options[i].Text : empty); text.MaxWidth = max;
        var arrow = Ui.Icon("", 10); arrow.Margin = new(10, 1, 0, 0);
        Button b = null!;
        b = Ui.Button(Ui.Across(text, arrow), () => List(b, options, now, set), label);
        AutomationProperties.SetItemStatus(b, text.Text);
        b.IsEnabled = options.Count > 0;
        return b;
    }
    public static void List<T>(UIElement at, IReadOnlyList<(T Value, string Text)> options, T? now, Action<T> set)
    {
        var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom, VerticalOffset = 4, MaxHeight = 420 };
        foreach (var (v, t) in options) { var item = new MenuItem { Header = t, IsChecked = Equals(v, now) }; item.Click += (_, _) => set(v); m.Items.Add(item); }
        m.IsOpen = true;
    }

    public static bool Sure(Window w, string title, string text) => MessageBox.Show(w, text, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    /// <summary>Faixa com uma frase. Some quando não há o que dizer.</summary>
    public static Border Strip() { var b = new Border { Padding = new(12, 9, 12, 9), CornerRadius = new(5), BorderThickness = new(1), Visibility = Visibility.Collapsed, Margin = new(0, 12, 0, 0) }; return b; }
    private sealed record StripContent(string Text, string Ink, UIElement? Action);
    public static void Tell(this Border b, string? text, string ink = "Edge", UIElement? action = null)
    {
        if (b.Tag is StripContent previous && previous.Text == text && previous.Ink == ink && previous.Action == action) return;
        b.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is null) { b.Child = null; b.Tag = null; return; }
        b.Tag = new StripContent(text, ink, action);
        b.SetResourceReference(Border.BorderBrushProperty, ink);
        var d = new DockPanel();
        if (action is FrameworkElement a) { (a.Parent as Panel)?.Children.Remove(a); a.Margin = new(16, 0, 0, 0); a.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(a, Dock.Right); d.Children.Add(a); }
        if (ink != "Edge") { var i = Ui.Icon(ink == "Acc" ? "" : "", 14, ink); i.Margin = new(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); d.Children.Add(i); }
        var t = Ui.Text(text, wrap: true); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t);
        b.Child = d;
    }
    public static string Csv(double? x) => x is { } y && double.IsFinite(y) ? y.ToString("0.###", Time.Pt) : "";
    public static string CsvText(string s) => (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' ? "'" : "") is var p && (s.Contains(';') || s.Contains('"') || s.Contains('\n')) ? $"\"{p}{s.Replace("\"", "\"\"")}\"" : p + s; // planilha não executa o nome de um sensor
}

internal enum Plan { Line, Step, Band, Flat }

/// <summary>
/// Curva que se edita com o mouse ou com o teclado. Setas movem o ponto, Shift anda de 5 em 5, Page Up e Page Down trocam de ponto, Insert cria e Delete apaga.
/// </summary>
internal sealed class CurveBoard : Drawn
{
    private CurvePoint[] _p = [];
    private int _at = -1, _drag = -1, _hover = -1;
    private double _x0 = 20, _x1 = 100;
    private bool _moved;
    private Point _pointerOrigin;
    private CurvePoint _pointOrigin = new(0, 0);
    private bool? _verticalDrag;
    public Plan Form { get; init; }
    public bool Fixed { get; init; }
    /// <summary>Só o desenho e o ponto de agora, sem números nos eixos: para cartões.</summary>
    public bool Bare { get; init; }
    public string XUnit => PercentX ? "%" : Say.CUnit;
    public bool PercentX { get; init; }
    public double Top { get; set; } = 100;
    public string YUnit { get; set; } = "%";
    public int Most { get; init; } = ThermalProfile.MaxPoints;
    /// <summary>Temperatura de agora na fonte da curva, e o que ela dá.</summary>
    public (double C, double Y)? Now { get; private set; }
    /// <summary>O segundo valor diz se o gesto acabou.</summary>
    public event Action<CurvePoint[], bool>? Changed;
    private double Snap => Top > 100 ? 25 : 1;
    private bool Precise => Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
    private double SnapX => Precise ? .1 : 1;
    private double SnapY => Precise ? Top > 100 ? 5 : .1 : Snap;

    public CurveBoard() { Height = 280; Focusable = true; FocusVisualStyle = null; ClipToBounds = true; }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
    protected override HitTestResult HitTestCore(PointHitTestParameters h) => new PointHitTestResult(this, h.HitPoint);

    public void Show(CurvePoint[] p) { _p = p; if (_at >= p.Length) _at = p.Length - 1; if (_drag < 0) Range(); Describe(); InvalidateVisual(); }
    public void Live(double? c, double? y) { var n = c is { } a && y is { } b ? (a, b) : ((double, double)?)null; if (n == Now) return; Now = n; InvalidateVisual(); }
    private void Range()
    {
        if (PercentX) { (_x0, _x1) = (0, 100); return; }
        double lo = _p.Length > 0 ? _p.Min(p => p.C) : 20, hi = _p.Length > 0 ? _p.Max(p => p.C) : 100;
        (_x0, _x1) = (Math.Min(20, Math.Floor(lo / 10) * 10), Math.Max(100, Math.Ceiling(hi / 10) * 10));
    }
    private double DisplayX(double x) => PercentX ? x : Say.Scale(x);
    private void Describe() => AutomationProperties.SetHelpText(this, (Fixed ? "" : "Setas movem o ponto. Ctrl dá precisão. Shift fixa um eixo ao arrastar. Page Up e Page Down trocam de ponto. ") + string.Join(", ", _p.Select(p => $"{DisplayX(p.C):0.#} {XUnit} dá {p.Y:0.#} {YUnit}")));

    private double L => Bare ? 4 : 52;
    private double R => Bare ? 4 : 14;
    private double T0 => Bare ? 6 : 10;
    private double B0 => Bare ? 6 : 26;
    private double Wide => Math.Max(1, ActualWidth - L - R);
    private double High => Math.Max(1, ActualHeight - T0 - B0);
    private double X(double c) => L + (c - _x0) / (_x1 - _x0) * Wide;
    private double Y(double y) => T0 + (1 - Math.Clamp(y / Top, 0, 1)) * High;
    private double C(double x) => _x0 + (x - L) / Wide * (_x1 - _x0);
    private double P(double y) => (1 - (y - T0) / High) * Top;

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 120) return;
        Brush rule = B("Rule"), ink = B("Acc");
        for (var i = 0; i <= 4; i++)
        {
            var y = Y(Top * i / 4); H(dc, rule, y, L, L + Wide);
            if (Bare) continue;
            var t = T(Time.N(Top * i / 4) + (i == 4 ? " " + YUnit : "")); dc.DrawText(t, new(Math.Max(0, L - 9 - t.Width), y - t.Height / 2));
        }
        var each = Wide < 420 ? 20 : 10;
        if (!Bare) for (var c = _x0; c <= _x1; c += each) { V(dc, rule, X(c), T0, T0 + High); var t = T(DisplayX(c).ToString("0") + (c + each > _x1 ? " " + XUnit : "")); dc.DrawText(t, new(Math.Min(X(c) - t.Width / 2, ActualWidth - t.Width), T0 + High + 7)); }
        if (_p.Length == 0) return;
        double left = L, right = L + Wide;
        var pen = new Pen(ink, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var a = _p[0]; var z = _p[^1];
        if (Form == Plan.Step)
        {
            // Entre as duas temperaturas vale o que já estava valendo
            dc.PushOpacity(Theme.Dark ? .2 : .12); dc.DrawRectangle(ink, null, new(X(a.C), Math.Min(Y(a.Y), Y(z.Y)), Math.Max(0, X(z.C) - X(a.C)), Math.Abs(Y(a.Y) - Y(z.Y)))); dc.Pop();
            dc.DrawLine(pen, new(left, Y(a.Y)), new(X(z.C), Y(a.Y))); dc.DrawLine(pen, new(X(a.C), Y(z.Y)), new(right, Y(z.Y)));
            dc.DrawLine(pen, new(X(z.C), Y(a.Y)), new(X(z.C), Y(z.Y))); dc.DrawLine(pen, new(X(a.C), Y(z.Y)), new(X(a.C), Y(a.Y)));
        }
        else if (Form == Plan.Band)
        {
            dc.PushOpacity(Theme.Dark ? .2 : .12); dc.DrawRectangle(ink, null, new(X(a.C), Y(z.Y), Math.Max(0, X(z.C) - X(a.C)), Math.Max(0, Y(a.Y) - Y(z.Y)))); dc.Pop();
            var dash = new Pen(ink, 1.5) { DashStyle = new([4, 3], 0) };
            dc.DrawLine(dash, new(left, Y(a.Y)), new(right, Y(a.Y))); dc.DrawLine(dash, new(left, Y(z.Y)), new(right, Y(z.Y)));
        }
        else
        {
            var g = new StreamGeometry(); var fill = new StreamGeometry();
            foreach (var (s, area) in new[] { (g, false), (fill, true) })
                using (var c = s.Open())
                {
                    c.BeginFigure(new(left, area ? T0 + High : Y(a.Y)), area, area);
                    if (area) c.LineTo(new(left, Y(a.Y)), false, false);
                    foreach (var p in _p) c.LineTo(new(X(p.C), Y(p.Y)), true, true);
                    c.LineTo(new(right, Y(z.Y)), true, true);
                    if (area) c.LineTo(new(right, T0 + High), false, false);
                }
            g.Freeze(); fill.Freeze();
            // Reta entre os pontos, porque é assim que a velocidade é calculada. Só a cor segue os outros gráficos
            dc.DrawGeometry(Fade("Acc", .36, T0, T0 + High), null, fill);
            dc.DrawGeometry(null, pen, g);
        }
        if (Now is { } n && n.C >= _x0 && n.C <= _x1)
        {
            V(dc, B("Ink2"), X(n.C), T0, T0 + High);
            dc.DrawEllipse(B("Plot"), null, new(X(n.C) + .5, Y(n.Y)), 7, 7); dc.DrawEllipse(B("Ink"), null, new(X(n.C) + .5, Y(n.Y)), 4.5, 4.5);
            if (!Bare) Label(dc, $"Agora {DisplayX(n.C):0} {XUnit}, {Time.N(n.Y)} {YUnit}", X(n.C), T0 + High - 12, false);
        }
        if (!Fixed)
            for (var i = 0; i < _p.Length; i++)
            {
                var c = new Point(X(_p[i].C), Y(_p[i].Y)); var on = i == _at || i == _drag || i == _hover;
                if (i == _at && IsKeyboardFocused) dc.DrawEllipse(null, new Pen(B("Focus"), 2), c, 11, 11);
                dc.DrawEllipse(on ? ink : B("Plot"), new Pen(ink, 2), c, on ? 7 : 5.5, on ? 7 : 5.5);
            }
        if (!Fixed && (_drag >= 0 ? _drag : _hover >= 0 ? _hover : IsKeyboardFocused ? _at : -1) is >= 0 and var k && k < _p.Length) Label(dc, $"{DisplayX(_p[k].C):0.#} {XUnit}, {Time.N(_p[k].Y)} {YUnit}", X(_p[k].C), Y(_p[k].Y), true);
        if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(B("Focus"), 2), new(1, 1, ActualWidth - 2, ActualHeight - 2), 4, 4);
    }

    private void Label(DrawingContext dc, string s, double x, double y, bool above)
    {
        var t = T(s, "Ink", 12, true); double w = t.Width + 14, h = t.Height + 6;
        var bx = Math.Max(2, x + 12 + w > ActualWidth ? x - 12 - w : x + 12); var by = Math.Clamp(above ? y - h - 8 : y - h, 2, Math.Max(2, ActualHeight - h - B0));
        dc.DrawRoundedRectangle(B("Back"), new Pen(B("Ctl"), 1), new(Math.Round(bx) + .5, Math.Round(by) + .5, Math.Round(w), Math.Round(h)), 4, 4);
        dc.DrawText(t, new(bx + 7, by + 3));
    }

    private int Hit(Point m) { var i = -1; var best = 18.0; for (var k = 0; k < _p.Length; k++) { var d = (new Point(X(_p[k].C), Y(_p[k].Y)) - m).Length; if (d < best) (best, i) = (d, k); } return i; }

    /// <summary>Onde está um ponto, e um arraste dele só na altura. Para a gravação das telas.</summary>
    internal Point Spot(int i) => new(X(_p[i].C), Y(_p[i].Y));
    internal void Demo(int i, double up, bool done) => Put(i, _p[i].C, _p[i].Y + up, done, moveX: false);
    private void Put(int i, double c, double y, bool done, bool moveX = true, bool moveY = true)
    {
        double lo = i > 0 ? _p[i - 1].C + .5 : _x0, hi = i + 1 < _p.Length ? _p[i + 1].C - .5 : _x1;
        var cx = moveX && Form != Plan.Flat && hi >= lo ? Math.Clamp(Math.Round(Math.Round(c / SnapX) * SnapX, 2), lo, hi) : c;
        var cy = moveY ? Math.Clamp(Math.Round(Math.Round(y / SnapY) * SnapY, 2), 0, Top) : y;
        if (moveY && Form == Plan.Band)
            cy = i == 0 ? Math.Clamp(cy, 0, Math.Max(0, _p[^1].Y - SnapY)) : Math.Clamp(cy, Math.Min(Top, _p[0].Y + SnapY), Top);
        var n = new CurvePoint(moveX && (Form == Plan.Flat || hi < lo) ? _p[i].C : cx, cy);
        if (n == _p[i]) return;
        var l = (CurvePoint[])_p.Clone(); l[i] = n; _p = l;
        Describe(); InvalidateVisual();
        Changed?.Invoke(_p, done);
    }
    private void Add(double c, double? y = null)
    {
        c = Math.Clamp(Math.Round(Math.Round(c / SnapX) * SnapX, 2), _x0, _x1);
        if (Form != Plan.Line || Most <= _p.Length || _p.Any(p => Math.Abs(p.C - c) < .5)) return;
        var n = new CurvePoint(c, Math.Clamp(Math.Round(Math.Round((y ?? CurveMath.Graph(_p, c)) / SnapY) * SnapY, 2), 0, Top));
        _p = [.. _p.Append(n).OrderBy(p => p.C)]; _at = Array.IndexOf(_p, n);
        Describe(); InvalidateVisual(); Changed?.Invoke(_p, true);
        Tell($"Ponto criado em {DisplayX(n.C):0.#} {XUnit}, {n.Y:0.#} {YUnit}");
    }
    private void Cut(int i)
    {
        if (Form != Plan.Line || Most <= 2 || _p.Length <= 2 || i < 0) return;
        _p = [.. _p.Where((_, k) => k != i)]; _at = Math.Min(i, _p.Length - 1); _hover = -1;
        Describe(); InvalidateVisual(); Changed?.Invoke(_p, true); Tell("Ponto apagado");
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var m = e.GetPosition(this);
        if (_drag >= 0)
        {
            _moved = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                _verticalDrag ??= Math.Abs(m.Y - _pointerOrigin.Y) > Math.Abs(m.X - _pointerOrigin.X);
                if (_verticalDrag == true) Put(_drag, _pointOrigin.C, P(m.Y), false, moveX: false);
                else Put(_drag, C(m.X), _pointOrigin.Y, false, moveY: false);
            }
            else { _verticalDrag = null; Put(_drag, C(m.X), P(m.Y), false); }
            return;
        }
        var h = Fixed ? -1 : Hit(m);
        Cursor = h >= 0 ? Cursors.Hand : null;
        if (h != _hover) { _hover = h; InvalidateVisual(); }
    }
    protected override void OnMouseLeave(MouseEventArgs e) { if (_drag < 0 && _hover >= 0) { _hover = -1; InvalidateVisual(); } }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Fixed) return;
        Focus(); e.Handled = true;
        var m = e.GetPosition(this); var i = Hit(m);
        if (i < 0) { if (e.ClickCount == 2) Add(C(m.X), P(m.Y)); return; }
        (_at, _drag, _moved) = (i, i, false);
        (_pointerOrigin, _pointOrigin, _verticalDrag) = (m, _p[i], null);
        CaptureMouse(); InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (_drag < 0) return; FinishDrag(); ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_drag >= 0) FinishDrag(); }
    private void FinishDrag() { _drag = -1; if (_moved) Changed?.Invoke(_p, true); Range(); InvalidateVisual(); }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (!Fixed && Hit(e.GetPosition(this)) is >= 0 and var i) { e.Handled = true; Cut(i); } }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Fixed || _p.Length == 0) return;
        if (_at < 0) _at = 0;
        var by = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1; var p = _p[_at];
        switch (e.Key)
        {
            case Key.Left: Put(_at, p.C - by * SnapX, p.Y, true, moveY: false); break;
            case Key.Right: Put(_at, p.C + by * SnapX, p.Y, true, moveY: false); break;
            case Key.Up: Put(_at, p.C, p.Y + by * SnapY, true, moveX: false); break;
            case Key.Down: Put(_at, p.C, p.Y - by * SnapY, true, moveX: false); break;
            case Key.PageUp when Keyboard.Modifiers == 0: _at = Math.Max(0, _at - 1); InvalidateVisual(); break;
            case Key.PageDown when Keyboard.Modifiers == 0: _at = Math.Min(_p.Length - 1, _at + 1); InvalidateVisual(); break;
            case Key.Insert: Add(_at + 1 < _p.Length ? (p.C + _p[_at + 1].C) / 2 : p.C + 5); break;
            case Key.Delete: Cut(_at); break;
            default: return;
        }
        e.Handled = true;
        if (e.Key is not (Key.Insert or Key.Delete)) Tell($"Ponto {_at + 1} de {_p.Length}: {DisplayX(_p[_at].C):0.#} {XUnit}, {_p[_at].Y:0.#} {YUnit}");
    }
    private void Tell(string s) => System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, s, "curva");
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { if (_at < 0) _at = 0; InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}
