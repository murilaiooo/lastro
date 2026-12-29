using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Cartões do mesmo tamanho, em quantas colunas couberem.</summary>
internal sealed class Cards : Panel
{
    private readonly double _least; private readonly bool _even; private double[] _rows = [];
    public int Columns { get; private set; } = 1;
    /// <param name="least">Menor largura de um cartão.</param>
    /// <param name="even">Usa menos colunas quando o número de linhas não muda: 5 cartões ficam 3 e 2, e não 4 e 1.</param>
    public Cards(double least = 264, bool even = false) { (_least, _even) = (least, even); VerticalAlignment = VerticalAlignment.Top; Margin = new(0, 0, -12, 0); }
    /// <summary>Cartões da mesma linha têm a mesma altura. Linhas diferentes, não: uma ficha comprida não estica as outras.</summary>
    protected override Size MeasureOverride(Size s)
    {
        var l = InternalChildren.Cast<UIElement>().Where(x => x.Visibility != Visibility.Collapsed).ToArray(); var n = l.Length; if (n == 0) { _rows = []; return new(0, 0); }
        var w = double.IsFinite(s.Width) ? s.Width : _least * Math.Min(n, 4); var c = Math.Clamp((int)(w / _least), 1, 6);
        if (_even && n < c) c = Math.Max(2, n); // poucos cartões dividem a largura toda
        if (_even && n > c) while (c > 1 && (n + c - 2) / (c - 1) == (n + c - 1) / c) c--;
        Columns = c; _rows = new double[(n + c - 1) / c];
        for (var i = 0; i < n; i++) { l[i].Measure(new(w / c, double.PositiveInfinity)); _rows[i / c] = Math.Max(_rows[i / c], l[i].DesiredSize.Height); }
        return new(w, _rows.Sum());
    }
    protected override Size ArrangeOverride(Size s)
    {
        var l = InternalChildren.Cast<UIElement>().Where(x => x.Visibility != Visibility.Collapsed).ToArray(); var w = s.Width / Columns; double y = 0;
        for (var i = 0; i < l.Length && i / Columns < _rows.Length; i++) { if (i > 0 && i % Columns == 0) y += _rows[i / Columns - 1]; l[i].Arrange(new(i % Columns * w, y, w, _rows[i / Columns])); }
        return s;
    }
}

/// <summary>A tela inicial das ventoinhas: um cartão por ventoinha, em que se escolhe quem decide a velocidade, e um por curva.</summary>
internal sealed partial class Editor
{
    private const string Auto = "@auto", Fixed = "@fixa", Fresh = "@nova";
    private bool _hidden;

    private void Home(StackPanel s)
    {
        if (_inv.Controls.Count == 0) { s.Children.Add(Ui.Text("O Lastro não achou neste PC uma ventoinha que saiba comandar. Ele conhece as das placas GeForce e os chips mais comuns das placas-mãe ASUS, ASRock, Gigabyte e MSI. Aqui, quem cuida delas continua sendo a própria placa. Você pode ajudar a incluir a sua em Configurações, Sobre.", ink: "Ink2", wrap: true)); return; }
        var controls = _page.OrganizedControls(Whole.Controls).ToArray();
        // Conector vazio não disputa lugar com ventoinha de verdade
        if (UserPrefs.Now.FanOrder is not { Length: > 0 }) controls = [.. controls.OrderBy(d => d.Rpm is null && ChannelOf(d) is { Paired: null, Mode: ChannelMode.Firmware })];
        if (P.Channels.All(c => c.Mode == ChannelMode.Firmware)) s.Children.Add(Start());

        var fans = new Cards();
        foreach (var d in controls.Where(d => _hidden || !_page.IsHidden(d.Key))) fans.Children.Add(FanCard(d));
        s.Children.Add(fans);
        var away = controls.Count(d => _page.IsHidden(d.Key));
        if (away > 0) s.Children.Add(Ui.Link(_hidden ? "Esconder as ocultas" : $"Mostrar {away} {(away == 1 ? "oculta" : "ocultas")}", () => { _hidden = !_hidden; All(); }));
        foreach (var m in _page.Meters.Where(m => !m.Hidden && _inv.Controls.All(c => c.Rpm != m.Key) && P.Channels.All(c => c.Paired != m.Key)))
        {
            var t = Ui.Text("", 12.5, ink: "Ink2", margin: new(0, 2, 0, 4)); s.Children.Add(t);
            _live.Add(() => t.Text = $"{m.Title}: {Say.V(SensorKind.Rpm, _page.Now?.Sensors.FirstOrDefault(x => x.Key == m.Key)?.Value)}, só leitura");
        }

        Button curve = null!; curve = Ui.Button("Nova curva", () => Parts.List(curve, NewCurves(), null, f => Add(f())));
        s.Children.Add(Section("Curvas", "Quanto mais quente, mais rápido. Uma curva pode servir a várias ventoinhas.", curve));
        var curves = P.Nodes.Where(n => !n.Temperature).ToArray();
        if (curves.Length == 0) s.Children.Add(Ui.Text("Nenhuma curva ainda. Escolha um modelo pronto ou crie a sua.", ink: "Ink2", margin: new(0, 0, 0, 12)));
        else { var g = new Cards(); foreach (var n in curves) g.Children.Add(CurveCard(n)); s.Children.Add(g); }

        Button sensor = null!; sensor = Ui.Button("Novo sensor", () => Parts.List(sensor, NewSensors(), null, f => Add(f())));
        s.Children.Add(Section("Sensores criados", "Opcional. Junta ou suaviza temperaturas para usar em uma curva.", sensor));
        var made = P.Nodes.Where(n => n.Temperature).ToArray();
        if (made.Length > 0) { var g = new Cards(); foreach (var n in made) g.Children.Add(SensorCard(n)); s.Children.Add(g); }
    }

    private static DockPanel Section(string title, string note, Button? action = null)
    {
        var d = new DockPanel { Margin = new(0, 8, 0, 10) };
        if (action is not null) { action.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(action, Dock.Right); d.Children.Add(action); }
        d.Children.Add(Ui.Stack(Ui.Head(title), Ui.Text(note, 12.5, ink: "Ink2", margin: new(0, 2, 12, 0), wrap: true)));
        return d;
    }

    // Começo ------------------------------------------------------------------------------------
    private static readonly (StarterKind Kind, string Name, string Note)[] Ready =
        [(StarterKind.Standard, "Padrão", "Segue o que o seu processador e a sua placa de vídeo aguentam. Serve para a maioria dos PCs."), (StarterKind.Quiet, "Silencioso", "Menos ruído no dia a dia. Só acelera de verdade quando esquenta."), (StarterKind.Balanced, "Equilibrado", "Meio-termo entre ruído e temperatura. Bom para começar."), (StarterKind.Cool, "Refrigerado", "Temperatura mais baixa, com mais ruído.")];

    /// <summary>Enquanto nenhuma ventoinha foi configurada, a tela pergunta o que a pessoa quer em vez de mostrar campos.</summary>
    private Border Start()
    {
        var options = new Cards();
        foreach (var (kind, name, note) in Ready) options.Children.Add(Big(name, note, () => Template(kind)));
        if (_page.OtherFile() is not null) options.Children.Add(Big("Trazer de outro programa", "Usa as curvas e os nomes que você já configurou lá.", _page.BringCurves));
        var b = new Border { CornerRadius = new(5), BorderThickness = new(1), Padding = new(16, 14, 16, 4), Margin = new(0, 0, 0, 14), Child = Ui.Stack(Ui.Head("Como você quer as ventoinhas?"),
            Ui.Text("Escolha um ponto de partida. Dá para ajustar tudo depois, e nada muda no PC até você ativar.", 12.5, ink: "Ink2", margin: new(0, 2, 0, 12), wrap: true), options) };
        b.SetResourceReference(Border.BorderBrushProperty, "Edge");
        return b;

        static Button Big(string name, string note, Action go)
        {
            var x = Ui.Button(Ui.Stack(Ui.Text(name, 14.5, true), Ui.Text(note, 12.5, ink: "Ink2", margin: new(0, 3, 0, 0), wrap: true)), go);
            (x.Height, x.MinHeight, x.Padding, x.Margin, x.HorizontalContentAlignment) = (double.NaN, 82, new(14, 12, 14, 12), new(0, 0, 12, 12), HorizontalAlignment.Left);
            AutomationProperties.SetName(x, $"{name}. {note}");
            return x;
        }
    }
    internal void Template(StarterKind kind)
    {
        if (!CanLeave()) return;
        if (Starter.Make(Whole, kind, Draft.NewId()) is not { } p) { _page.Told("Falta a temperatura do processador ou um medidor de rotação para montar este modelo"); return; }
        Take(p, null, "user");
        _page.Told($"Modelo {p.Name} montado. Confira e ative");
    }

    // Cartão de ventoinha ------------------------------------------------------------------------
    private static Border Card(UIElement child)
    {
        var b = new Border { CornerRadius = new(5), BorderThickness = new(1), Padding = new(14, 10, 14, 12), Margin = new(0, 0, 12, 12), Child = child };
        b.SetResourceReference(Border.BorderBrushProperty, "Edge");
        return b;
    }

    private Border FanCard(ControlDescriptor d)
    {
        var c = ChannelOf(d); var name = Label(d.Key);
        var top = new DockPanel { Margin = new(0, 0, -8, 0) };
        Button more = null!; more = Ui.Button(Ui.Icon("\uE712"), () => _page.FanMenu(more, d.Key), $"Opções de {name}", "Bare"); (more.Width, more.Padding) = (32, new(0));
        DockPanel.SetDock(more, Dock.Right); top.Children.Add(more);
        var title = Ui.Text((_page.IsFavorite(d.Key) ? "★ " : "") + name, 14.5, true); (title.VerticalAlignment, title.ToolTip) = (VerticalAlignment.Center, name); top.Children.Add(title);

        TextBlock rpm = Ui.Text("–", 22), pct = Ui.Text("", 13, ink: "Ink2", margin: new(10, 0, 0, 3)), who = Ui.Text("", 12.5, ink: "Acc", margin: new(8, 0, 0, 3));
        pct.VerticalAlignment = who.VerticalAlignment = VerticalAlignment.Bottom; who.HorizontalAlignment = HorizontalAlignment.Right;
        var numbers = new DockPanel { Margin = new(0, 0, 0, 8) }; DockPanel.SetDock(who, Dock.Right); numbers.Children.Add(who); numbers.Children.Add(Ui.Across(rpm, pct));

        var curves = Curves();
        (string, string)[] options = [(Auto, AutoName(d)), (Fixed, "Velocidade fixa"), .. curves.Select(x => (x.Item1, "Curva " + x.Item2)), (Fresh, "Criar uma curva…")];
        var now = c.Mode switch { ChannelMode.Firmware => Auto, ChannelMode.Manual => Fixed, _ => c.Curve };
        var pick = Parts.Pick($"O que decide a velocidade de {name}", options, now, v => Decide(d, v), "Escolha uma curva", 200);
        (pick.HorizontalAlignment, pick.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
        // Texto à esquerda e seta à direita, como toda lista
        if (pick.Content is StackPanel { Children.Count: 2 } old) { var (t, a) = ((TextBlock)old.Children[0], (FrameworkElement)old.Children[1]); t.HorizontalAlignment = HorizontalAlignment.Left; old.Children.Clear(); DockPanel.SetDock(a, Dock.Right); pick.Content = new DockPanel { Children = { a, t } }; }

        var foot = Ui.Text("", 12.5, ink: "Ink2", wrap: true); foot.VerticalAlignment = VerticalAlignment.Center;
        var below = new Grid { MinHeight = 34, Margin = new(0, 6, 0, 0) };
        if (c.Mode == ChannelMode.Manual)
        {
            var value = Ui.Text($"{c.ManualPct:0} %"); (value.Width, value.TextAlignment, value.VerticalAlignment) = (48, TextAlignment.Right, VerticalAlignment.Center); DockPanel.SetDock(value, Dock.Right);
            var slide = new Slider { Minimum = Math.Max(c.MinPct, d.MinPct), Maximum = Math.Max(c.MaxPct, c.MinPct + 1), SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true, Value = c.ManualPct };
            AutomationProperties.SetName(slide, $"Velocidade fixa de {name}, por cento");
            slide.ValueChanged += (_, _) => { value.Text = $"{slide.Value:0} %"; Set(With(ChannelOf(d) with { ManualPct = Math.Round(slide.Value) }), false, "fixa " + d.Key); };
            slide.LostMouseCapture += (_, _) => _d.EndGesture(); slide.LostKeyboardFocus += (_, _) => _d.EndGesture();
            below.Children.Add(new DockPanel { Children = { value, slide } });
        }
        else below.Children.Add(foot);

        _live.Add(() =>
        {
            var r = _page.Now?.Controls.FirstOrDefault(x => x.Key == d.Key);
            rpm.Text = r?.RpmNow is { } n ? n == 0 ? "Parada" : Time.N(n) + " RPM" : c.IgnoreTachometer || r?.Rpm is null && c.Paired is null ? "Sem medidor" : "–";
            pct.Text = r?.DutyPct is { } p ? Time.N(p) + " %" : "";
            var ours = r?.Mode is ChannelState.Curve or ChannelState.Manual;
            who.Text = r?.Mode switch { ChannelState.Curve or ChannelState.Manual => "Lastro", ChannelState.Armed => "Conferindo", ChannelState.Releasing => "Devolvendo", ChannelState.Fault => "Falha", _ => "" };
            who.SetResourceReference(TextBlock.ForegroundProperty, r is null ? "Ink2" : Say.ModeInk(r.Mode));
            var warn = (_page.Now is { Control: null } ? r?.Blocked : null) ?? (r?.Mode is ChannelState.Fault or ChannelState.Armed or ChannelState.Releasing ? r.Note : null);
            foot.Text = warn ?? (c.Mode == ChannelMode.Firmware ? "O Lastro só mostra a rotação." : c.Curve is { } id ? Why(id) is { } w ? $"{w} pede {Asks(c, id)}" : "Sem leitura agora" : "");
            foot.SetResourceReference(TextBlock.ForegroundProperty, warn is null ? "Ink2" : "Warn");
        });
        return Card(Ui.Stack(top, numbers, pick, below));
    }
    private static string AutoName(ControlDescriptor d) => SensorGroup.Of(d.Key) == "gpu" ? "Automático da placa de vídeo" : SensorGroup.Laptop(d.Key) ? "Automático do notebook" : "Automático da placa-mãe";
    private string Asks(Channel c, string curve) => Eval(curve) is not { } y ? "–" : c.Rpm ? Time.N(y) + " RPM" : $"{Math.Clamp(y + c.OffsetPct, c.AllowZero ? 0 : c.MinPct, c.MaxPct):0} %";
    /// <summary>A temperatura que está mandando na curva agora, com nome. Numa combinação, a da curva que venceu.</summary>
    private string? Why(string id, int depth = 0)
    {
        if (depth > 20 || P.Nodes.FirstOrDefault(n => n.Id == id) is not { } n) return null;
        if (n is FlatCurve) return "A velocidade fixa";
        if (n is SyncCurve s) return "Acompanhar " + Label(s.Control);
        if (n is MixCurve m)
        {
            var parts = m.From.Select(f => (Id: f, Y: Eval(f))).Where(x => x.Y is not null).ToArray();
            return parts.Length == 0 ? null : Why((m.Op == MixOp.Min ? parts.MinBy(x => x.Y) : parts.MaxBy(x => x.Y)).Id, depth + 1);
        }
        return n.Sources.FirstOrDefault() is { } from && Eval(from) is { } t ? $"{Heat(from)} a {Say.C(t)}" : null;
    }
    private string Heat(string key) => NameOf(key) ?? _page.Now?.Sensors.FirstOrDefault(x => x.Key == key)?.Title ?? "Sensor fora do PC";
    private ThermalProfile With(Channel c) => P with { Channels = P.Channels.Any(x => x.Control == c.Control) ? [.. P.Channels.Select(x => x.Control == c.Control ? c : x)] : [.. P.Channels, c] };

    private void Decide(ControlDescriptor d, string how)
    {
        var c = ChannelOf(d);
        if (how == Auto) Put(c with { Mode = ChannelMode.Firmware }, true);
        else if (how == Fixed) Put(c with { Mode = ChannelMode.Manual, ManualPct = Math.Clamp(Math.Round(_page.Now?.Controls.FirstOrDefault(x => x.Key == d.Key)?.DutyPct is > 0 and { } p ? p : c.ManualPct), Math.Max(c.MinPct, d.MinPct), c.MaxPct) }, true);
        else if (how == Fresh)
        {
            var made = FirstCurve(d);
            _at = made.Id;
            Set(P with { Nodes = [.. P.Nodes, made], Channels = [.. P.Channels.Where(x => x.Control != d.Key), c with { Mode = ChannelMode.Curve, Curve = made.Id, Rpm = false }] });
        }
        // Curva em RPM e curva em % não se misturam: a unidade segue a de quem já usa a curva
        else Put(c with { Mode = ChannelMode.Curve, Curve = how, Rpm = IsRpm(how) && _page.Calibrated.Any(x => x.Control == d.Key) }, true);
    }
    private GraphCurve FirstCurve(ControlDescriptor d)
    {
        var gpu = SensorGroup.Of(d.Key) == "gpu";
        var from = _page.Now?.Sensors.FirstOrDefault(x => x is { Kind: SensorKind.Temperature, Present: true } && SensorGroup.Of(x.Key) == (gpu ? "gpu" : "cpu"))?.Key ?? FirstTemp;
        return new(Draft.NewId(), Free(Label(d.Key)), from, [new(35, 30), new(50, 40), new(65, 60), new(80, 100)], new());
    }

    // Cartões de curva e de sensor -----------------------------------------------------------------
    private Button Open(string id, string name, UIElement content)
    {
        var b = Ui.Button(content, () => Pick(id)); AutomationProperties.SetName(b, "Editar " + name);
        (b.Height, b.Padding, b.Margin, b.HorizontalContentAlignment) = (double.NaN, new(14, 10, 14, 10), new(0, 0, 12, 12), HorizontalAlignment.Stretch);
        return b;
    }
    private Button CurveCard(Node n)
    {
        var value = Ui.Text("", 14.5, true, margin: new(10, 0, 0, 0)); DockPanel.SetDock(value, Dock.Right);
        var from = Ui.Text("", 12.5, ink: "Ink2", margin: new(0, 2, 0, 6));
        var users = P.Channels.Where(c => c.Mode == ChannelMode.Curve && c.Curve == n.Id).Select(c => Label(c.Control)).Concat(P.Nodes.Where(x => x.Sources.Contains(n.Id)).Select(x => x.Name)).ToArray();
        var used = Ui.Text(users.Length == 0 ? "Ninguém usa ainda" : "Usada por " + string.Join(", ", users), 12, ink: "Ink2", margin: new(0, 6, 0, 0)); used.ToolTip = used.Text;
        CurvePoint[] points = n switch { GraphCurve g => g.Points, LinearCurve l => [new(l.T0, l.Y0), new(l.T1, l.Y1)], TriggerCurve t => [new(t.IdleC, t.IdleY), new(t.LoadC, t.LoadY)], AutoCurve a => [new(a.IdleC, a.MinY), new(a.LoadC, a.MaxY)], _ => [] };
        FrameworkElement draw;
        if (points.Length > 0)
        {
            var b = new CurveBoard { Fixed = true, Bare = true, Height = 92, Focusable = false, IsHitTestVisible = false, Top = TopOf(n.Id), YUnit = IsRpm(n.Id) ? "RPM" : "%", Form = n switch { TriggerCurve => Plan.Step, AutoCurve => Plan.Band, _ => Plan.Line } };
            b.Show(points); draw = b;
            _live.Add(() => b.Live(n.Sources.FirstOrDefault() is { } s ? Eval(s) : null, Eval(n.Id)));
        }
        else
        {
            var t = Ui.Text(n switch { MixCurve m => $"{Say.Op(m.Op)} entre {string.Join(", ", m.From.Select(x => NameOf(x) ?? "?"))}", SyncCurve y => "Acompanha " + Label(y.Control), _ => "Sempre a mesma velocidade" }, wrap: true); t.VerticalAlignment = VerticalAlignment.Center;
            draw = new Grid { Height = 92, Children = { t } };
        }
        _live.Add(() =>
        {
            value.Text = Eval(n.Id) is { } v ? IsRpm(n.Id) ? Time.N(v) + " RPM" : $"{v:0} %" : "";
            from.Text = n.Sources.FirstOrDefault() is { } s && n is not (MixCurve or SyncCurve) ? $"Segue {Heat(s)}{(Eval(s) is { } c ? ", " + Say.C(c) : "")}" : Say.Kind(n);
        });
        return Open(n.Id, "a curva " + n.Name, Ui.Stack(new DockPanel { Children = { value, Ui.Text(n.Name, 14.5, true) } }, from, draw, used));
    }
    private Button SensorCard(Node n)
    {
        var value = Ui.Text("", 14.5, true, margin: new(10, 0, 0, 0)); DockPanel.SetDock(value, Dock.Right);
        _live.Add(() => value.Text = Say.C(Eval(n.Id)));
        var note = Ui.Text(n switch { MixSensor m => $"{Say.Op(m.Op)} entre {string.Join(", ", m.From.Select(Heat))}", OffsetSensor { Offset: 0 } o => Heat(o.From), OffsetSensor o => $"{Heat(o.From)} {(o.Offset < 0 ? "−" : "+")} {(o.Proportional ? $"{Math.Abs(o.Offset):0.#} %" : $"{Math.Abs(Say.Scale(o.Offset, true)):0.#} {Say.CUnit}")}", AverageSensor a => $"Média de {a.WindowS} s de {Heat(a.From)}", _ => Say.Kind(n) }, 12.5, ink: "Ink2", margin: new(0, 2, 0, 0)); note.ToolTip = note.Text;
        return Open(n.Id, "o sensor " + n.Name, Ui.Stack(new DockPanel { Children = { value, Ui.Text(n.Name, 14.5, true) } }, note));
    }

    // Medição e teste, dentro de uma ventoinha --------------------------------------------------------
    private void Try(StackPanel s, ControlDescriptor d)
    {
        if (_page.Now?.Controls.FirstOrDefault(x => x.Key == d.Key) is not { } r) return;
        s.Children.Add(Sub("Testar e medir"));
        if (r.Blocked is null && _page.Now is { Control: null })
        {
            var value = Ui.Text(""); (value.Width, value.VerticalAlignment, value.TextAlignment) = (48, VerticalAlignment.Center, TextAlignment.Right);
            var slide = new Slider { Minimum = r.CanZero ? 0 : r.MinPct, Maximum = r.MaxPct, SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 150, Value = Math.Round(r.AskedPct ?? Math.Max(r.DutyPct ?? 50, Math.Max(20, r.MinPct))) };
            AutomationProperties.SetName(slide, $"Velocidade de teste de {Label(d.Key)}, por cento"); value.Text = $"{slide.Value:0} %";
            slide.ValueChanged += (_, _) => { value.Text = $"{slide.Value:0} %"; _page.Nudge(d.Key, slide.Value); };
            var go = Ui.Button("Testar", () => _page.Hold(d.Key, slide.Value), "Manda esta velocidade agora"); var back = Ui.Button("Devolver", () => _page.Release(d.Key), "Devolve esta ventoinha ao automático");
            go.Margin = new(8, 0, 0, 0); back.Margin = new(6, 0, 0, 0);
            s.Children.Add(Line("Testar", "Vale na hora", slide, value, go, back));
        }
        var cal = _page.Calibrated.FirstOrDefault(x => x.Control == d.Key);
        s.Children.Add(Line("Calibração", cal is null ? "Opcional. Mede a rotação em cada velocidade e onde a ventoinha para. Leva até 8 minutos" : "Rotação medida em cada velocidade", Ui.Button(cal is null ? "Calibrar" : "Medir de novo", () => _page.Setup(d.Key))));
        if (cal is null) return;
        var b = new CurveBoard { Fixed = true, PercentX = true, YUnit = "RPM", Top = Math.Max(500, Math.Ceiling(cal.MaxRpm / 500) * 500), Height = 150, Focusable = false, Margin = new(0, 8, 0, 4) };
        b.Show(cal.Points); AutomationProperties.SetName(b, "Rotação medida em cada velocidade"); s.Children.Add(b);
        foreach (var (n, t) in new[] { ("Máxima", Time.N(cal.MaxRpm) + " RPM"), ("Para abaixo de", cal.StopPct is { } x ? Time.N(x) + " %" : "Não observado"), ("Volta a girar em", cal.StartPct is { } y ? Time.N(y) + " %" : "–") }) s.Children.Add(Ui.Fact(n, t));
    }
}

/// <summary>Onde outro programa de ventoinhas guarda a configuração em uso. Só leitura.</summary>
internal static class OtherCurves
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "FanControl", "Configurations");
    public static string? Current()
    {
        try
        {
            var cache = Path.Combine(Folder, "CACHE");
            if (!File.Exists(cache) || new FileInfo(cache).Length > 1_000_000) return null;
            using var j = JsonDocument.Parse(File.ReadAllText(cache));
            string? Text(string n) => j.RootElement.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            if (Text("CurrentConfigFileName") is not { } name || Path.GetFileName(name) != name) return null;
            var folder = Text("CustomConfigFolder") ?? Folder;
            // Só pasta deste PC: caminho de rede não é aberto sozinho
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            var file = Path.Combine(folder, name);
            return File.Exists(file) ? file : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException) { return null; }
    }
}
