using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>Tudo de quem joga num lugar só: o PC está pronto?, os números por cima do jogo e as últimas partidas. O resto fica fechado em Avançado.</summary>
internal sealed class GamesHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3); private readonly Button _go; private readonly StackPanel _tweaks = new(), _over = new(), _played = new(), _pad = new(); private readonly Cards _now = new(230, true) { Margin = new(-12, 18, -12, 0) };
    private readonly GameScene _scene; private readonly StackPanel _screen = new(), _power = new(), _heat = new();
    private (string, string)? _said; private long _asked; private readonly System.Windows.Threading.DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(3) }; private string _near = "?", _state = "";
    public GamesHome(MainWindow w) : base(w)
    {
        _go = Ui.Button("Preparar para jogar", Prepare, "Liga de uma vez os ajustes de jogo recomendados", "Main"); (_go.Height, _go.Padding, _go.VerticalAlignment, _go.Margin) = (38, new(18, 0, 18, 0), VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(_go, Dock.Right); AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        _scene = new(c => Save(o => o with { Corner = c })); foreach (var x in new[] { _screen, _pad, _heat, _power }) { x.Margin = new(12, 0, 12, 8); _now.Children.Add(x); }
        _over.VerticalAlignment = VerticalAlignment.Center; var show = Pair(_scene, _over, 820);
        var tools = Ui.Stack(_tweaks, Title("Medir e mudar a aparência"), Ui.Rule(),
            SettingsPage.Line("Medir o desempenho", $"Com o jogo aberto, aperte {OverlayPrefs.BenchHotkey}. Serve para comparar antes e depois de uma mudança", Ui.Button("Ver medições", () => W.Go("Partidas", "Medições"))),
            SettingsPage.Line("Aparência dos números", "Tamanho, cores, letra e ordem", Ui.Button("Abrir", () => W.Go("Configurações", "Números no jogo"), "Abrir todos os ajustes dos números por cima do jogo")),
            SettingsPage.Line("Regras para cada jogo", "Mais força para o PC quando o jogo abre, e de volta ao normal quando fecha", Ui.Button("Abrir", () => W.Go("Energia por programa"), "Abrir as regras por programa")),
            SettingsPage.Line("Placa de vídeo no Windows", "Escolher qual placa cada jogo usa, em PCs com mais de uma", Ui.Button("Abrir", () => StartupHome.Open("ms-settings:display-advancedgraphics"), "Abrir os ajustes de elementos gráficos do Windows")));
        foreach (var x in new UIElement[] { Band(107, ["AGpu", "ATime"], new DockPanel { Children = { _go, Ui.Stack(_title, _sub) } }), _now, Title("Números por cima do jogo"), show, _played, Fold("Avançado", "Cada ajuste de jogo separado, medição de desempenho e regras", tools) }) Body.Children.Add(x);
        _tick.Tick += (_, _) => { Near(); if (State() != _state) Draw(); }; Loaded += (_, _) => { Tweaker.Changed -= Changed; Tweaker.Changed += Changed; Draw(); Over(); Near(); Played(); _tick.Start(); }; Unloaded += (_, _) => { Tweaker.Changed -= Changed; _tick.Stop(); _said = null; };
    }
    private void Changed() => Dispatcher.BeginInvoke(Draw);
    private static Tweak[] Left => [.. Tweaker.Left().Where(t => t.Group == Tweaks.Games)];
    private static string State() => $"{Screen.Rate()} {Screen.OnBattery}";
    private async void Prepare()
    {
        var l = Left; if (l.Length == 0) return; var r = await Tweaker.TurnOn(l);
        _said = r.Failed.Length == 0 ? ("Pronto para jogar", "Os ajustes de jogo estão ligados. Para voltar atrás, abra Avançado aqui embaixo.") : ("Nada mudou", (r.Why ?? "O Windows não aceitou a mudança") + "."); Draw();
    }
    /// <summary>Um assunto em um número grande, com uma frase que diz se está bom.</summary>
    private static void Dial(StackPanel to, string name, string ink, string value, string says, string tone, double? part, Button? act = null)
    {
        to.Children.Clear(); var v = Ui.Text(value, 34); v.LineHeight = 42; to.Children.Add(Area(name, ink)); to.Children.Add(v);
        if (part is { } p) { var b = Bar(p, ink, 6); b.Margin = new(0, 6, 0, 8); to.Children.Add(b); }
        to.Children.Add(Ui.Text(says, 13.5, ink: tone, wrap: true)); if (act is null) return; (act.HorizontalAlignment, act.Margin) = (HorizontalAlignment.Left, new(0, 10, 0, 0)); to.Children.Add(act);
    }
    private void Draw()
    {
        _state = State(); var todo = Left; var left = todo.Length; var (now, best) = Screen.Rate(); var slow = best > now + 1; var battery = Screen.OnBattery; var busy = Tweaker.Working;
        (_title.Text, _sub.Text) = busy ? ("Preparando o PC", "Leva alguns segundos.") : _said ?? (left > 0 ? ("Vamos deixar o PC pronto para jogar?", "O botão liga: " + string.Join(", ", todo.Select(t => Lang.Show(t.Name))) + ".")
            : slow ? ("Falta só a tela", "Ela pode mostrar o jogo mais liso do que está mostrando agora.") : battery ? ("Falta só a tomada", "Na bateria o notebook usa menos força no jogo.") : ("Pronto para jogar", "Está tudo certo. É só abrir o jogo."));
        (_go.Visibility, _go.IsEnabled) = (left > 0 ? Visibility.Visible : Visibility.Collapsed, !busy);
        Dial(_screen, "Tela", "ATime", now == 0 ? "–" : $"{now} Hz", now == 0 ? "O Windows não informou" : slow ? $"Aceita até {best} Hz. Quanto mais, mais liso fica o jogo" : "No máximo que ela aceita", slow ? "Warn" : "Ink2", now == 0 ? null : (double)now / best,
            slow ? Ui.Button($"Mudar para {best} Hz", () => StartupHome.Open("ms-settings:display-advanced"), "Abrir os ajustes de tela do Windows para trocar os Hz") : null);
        _power.Visibility = Screen.HasBattery ? Visibility.Visible : Visibility.Collapsed; if (Screen.HasBattery) Dial(_power, "Energia", "APower", battery ? "Na bateria" : "Na tomada", battery ? "Ligue na tomada para jogar melhor" : "Com toda a força", battery ? "Warn" : "Ink2", null);
        _tweaks.Children.Clear(); _tweaks.Children.Add(Title("Ajustes para jogos")); _tweaks.Children.Add(Ui.Rule()); foreach (var t in Tweaks.All.Where(t => t.Group == Tweaks.Games)) _tweaks.Children.Add(OptimizeHome.Row(t, busy, One));
    }
    public override void Live(LiveReply? l)
    {
        var (word, ink) = l?.GpuAsleep == true ? ("Descansando até o jogo abrir", "Ink2") : Lastro.Core.Thermal.ComfortScale.Of(Lastro.Core.Thermal.Part.Gpu, l?.GpuC) switch { Lastro.Core.Thermal.Comfort.Normal => ("Temperatura boa", "Ink2"), Lastro.Core.Thermal.Comfort.Hot => ("Está quente", "Warn"), Lastro.Core.Thermal.Comfort.VeryHot => ("Está quente demais", "Crit"), _ => ("Sem leitura agora", "Ink2") };
        Dial(_heat, "Placa de vídeo", "AGpu", l?.GpuC is { } c ? Say.C(c) : "–", word, ink, l?.GpuC is { } t ? (t - 20) / 80 : null);
    }
    private async void One(Tweak t, bool on) { _said = null; var r = on ? await Tweaker.TurnOn([t]) : await Tweaker.TurnOff([t]); if (r.Failed.Length == 0 && t.Later) _said = (on ? "Ajuste feito" : "Ajuste desfeito", "Vale quando você ligar o PC de novo."); Draw(); }

    private static readonly (string Name, string What, string[] Items)[] Sets = [("Só o FPS", "Um número só: quantas imagens por segundo o jogo mostra", ["fps"]), ("Essencial", "FPS, temperaturas e quanto o PC está trabalhando", OverlayPrefs.DefaultItems), ("Tudo", "Todos os números que o Lastro mede", OverlayPrefs.AllItems)];
    private void Save(Func<OverlayPrefs, OverlayPrefs> f) { UserPrefs.Save(UserPrefs.Now with { Overlay = f(UserPrefs.Now.OverlayNow).Valid() }); Over(); }
    private void Over()
    {
        var o = UserPrefs.Now.OverlayNow; var mine = Sets.FirstOrDefault(s => s.Items.SequenceEqual(o.Shown)); _scene.InvalidateVisual(); _over.Children.Clear();
        var on = Ui.Switch("Mostrar durante o jogo", o.On, x => Save(y => y with { On = x })); DockPanel.SetDock(on, Dock.Right); on.VerticalAlignment = VerticalAlignment.Center;
        _over.Children.Add(new DockPanel { Children = { on, Ui.Text("Mostrar durante o jogo", 15.5, wrap: true) } }); _over.Children.Add(Soft($"Aparece sozinho quando um jogo abre. {OverlayPrefs.Hotkey} liga e desliga na hora.", 4));
        if (!o.On) return; var chips = new WrapPanel { Margin = new(0, 16, 0, 0) }; AutomationProperties.SetName(chips, "O que mostrar");
        foreach (var s in Sets) { var r = new RadioButton { Content = s.Name, IsChecked = s.Name == mine.Name, GroupName = "O que mostrar", Margin = new(0, 0, 8, 8) }; r.SetResourceReference(StyleProperty, "Chip"); r.Click += (_, _) => { Save(y => y with { Items = s.Items }); _over.Children.OfType<WrapPanel>().First().Children.OfType<RadioButton>().First(b => b.IsChecked == true).Focus(); }; chips.Children.Add(r); }
        _over.Children.Add(chips); _over.Children.Add(Soft(mine.What ?? "Do jeito que você montou em Aparência dos números", 2));
        var corner = Ui.Picker("Canto dos números", OverlayPrefs.Corners, () => UserPrefs.Now.OverlayNow.Corner, x => Save(y => y with { Corner = x })); var where = Ui.Text("Canto da tela", 14, margin: new(0, 0, 12, 0)); where.VerticalAlignment = VerticalAlignment.Center;
        var line = Ui.Across(where, corner); line.Margin = new(0, 14, 0, 0); _over.Children.Add(line); _over.Children.Add(Soft("Ou clique no canto do desenho.", 6));
    }

    private async void Near()
    {
        var (pads, power) = await Task.Run(() => (Pads.List(), Machine.Sample ? [] : Wireless.Now(out _).Where(b => b.Kind == "controle").ToArray())); var key = string.Join('|', pads.Select(p => p.Slot + p.Name)) + string.Join('|', power.Select(b => b.Full)); if (key == _near) return; _near = key;
        _pad.Children.Clear(); _pad.Children.Add(Area("Controle", "AMem")); var p = pads.FirstOrDefault(); var b = pads.Length == 1 && power.Length == 1 ? power[0] : null;
        var pic = new PadView(p?.Sony == true, []) { Height = 92, Width = 150, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 6, 0, 6), Opacity = p is null ? .45 : 1 }; _pad.Children.Add(pic);
        _pad.Children.Add(Ui.Text(p is null ? "Nenhum controle ligado" : pads.Length > 1 ? $"{pads.Length} controles ligados" : b is null || p.Sony ? p.Name : b.Name, 13.5, ink: p is null ? "Ink2" : "Ink", wrap: true)); if (b is not null) _pad.Children.Add(Soft("Bateria: " + b.Full, 2));
        var act = p is null ? Ui.Button("Conectar", () => StartupHome.Open("ms-settings:bluetooth"), "Abrir o Bluetooth do Windows para conectar um controle") : Ui.Button("Testar", () => { PadHome.Pick = p.Slot; W.Go("Controle de videogame"); }, "Testar os botões do controle"); (act.HorizontalAlignment, act.Margin) = (HorizontalAlignment.Left, new(0, 10, 0, 0)); _pad.Children.Add(act);
    }

    private async void Played()
    {
        if (Environment.TickCount64 - _asked < 60_000 && _asked != 0) return; _asked = Environment.TickCount64; var to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); GameRow[] g = [];
        if (!await W.Ask(async p => g = await p.AskAsync<GameRow[]>(Op.Games, new RangeRequest(to - 30 * 86_400_000L, to)))) return;
        var all = Ui.Link("Ver partidas", () => W.Go("Partidas")); all.VerticalAlignment = VerticalAlignment.Bottom; all.Margin = new(0, 0, 0, 8); DockPanel.SetDock(all, Dock.Right); _played.Children.Clear(); _played.Children.Add(new DockPanel { Children = { all, Title("O que você jogou nos últimos 30 dias") } });
        var l = g.GroupBy(x => x.AppId).Select(x => (x.OrderByDescending(y => y.FromUtcMs).First().Name, Ms: x.Sum(y => y.PlayedMs), Fps: x.Where(y => y.AvgFps is not null).ToArray(), Hot: x.Max(y => y.GpuCMax))).OrderByDescending(x => x.Ms).Take(6).ToArray(); var c = new Cards(300, true) { Margin = new(0, 0, -28, 0) }; _played.Children.Add(c);
        foreach (var x in l)
        {
            var fps = x.Fps.Length == 0 ? null : (double?)(x.Fps.Sum(y => y.AvgFps!.Value * y.PlayedMs) / x.Fps.Sum(y => y.PlayedMs)); var name = Ui.Text(x.Name, 14.5); name.ToolTip = x.Name; var time = Ui.Text(Time.Ms(x.Ms), 24); time.LineHeight = 32; var bar = Bar((double)x.Ms / l[0].Ms, "AGpu", 6); bar.Margin = new(0, 6, 0, 8);
            var facts = new List<string>(); if (fps is { } f) facts.Add($"{Time.N(f)} FPS em média"); if (x.Hot is { } h) facts.Add($"placa de vídeo até {Say.C(h)}"); var s = Ui.Stack(name, time, bar, Soft(facts.Count == 0 ? "Sem medição de FPS" : string.Join(", ", facts.Select(Lang.Show)))); s.Margin = new(0, 0, 28, 18); c.Children.Add(s);
        }
        if (l.Length == 0) _played.Children.Add(Soft("Nenhum jogo ainda. Jogue por um minuto ou mais e ele aparece aqui."));
    }

    private static class Screen
    {
        public static (int Now, int Best) Rate()
        {
            if (Machine.Sample) return (60, 144);
            var m = new Mode { Size = (ushort)Marshal.SizeOf<Mode>() }; if (!EnumDisplaySettingsW(null, -1, ref m)) return (0, 0); int now = (int)m.Hz, best = now; var (w, h) = (m.W, m.H);
            for (var i = 0; EnumDisplaySettingsW(null, i, ref m); i++) if (m.W == w && m.H == h) best = Math.Max(best, (int)m.Hz);
            return now <= 1 ? (0, 0) : (now, best);
        }
        public static bool HasBattery => Machine.Sample ? Machine.Laptop : GetSystemPowerStatus(out var s) && s.Flag is not 255 && (s.Flag & 128) == 0;
        public static bool OnBattery => HasBattery && !Machine.Sample && GetSystemPowerStatus(out var s) && s.Line == 0;
        [StructLayout(LayoutKind.Sequential)] private struct Power { public byte Line, Flag, Percent, Saver; public int Left, Full; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct Mode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public ushort Spec, Driver, Size, Extra; public uint Fields; public int X, Y; public uint Turn, Fixed; public short Color, Duplex, YRes, Tt, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public ushort LogPixels; public uint Bits, W, H, Flags, Hz, A, B, C, D, E, F, G, I;
        }
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string? device, int which, ref Mode m);
        [DllImport("kernel32")] private static extern bool GetSystemPowerStatus(out Power p);
    }
}

/// <summary>Teste do controle: o desenho acende o que é apertado, a folga das alavancas é medida e a vibração é provada.</summary>
internal sealed class PadHome : SimplePage
{
    public static int? Pick;
    private readonly TextBlock _title = Ui.Text("Procurando o controle", 26), _sub = Soft("", 3), _left = Ui.Text("", 14), _right = Ui.Text("", 14), _trig = Ui.Text("", 14), _seenText = Ui.Text("", 14), _drift = Soft("", 8); private readonly StackPanel _test = new(), _which = new(); private readonly Button _measure, _shake;
    private readonly HashSet<string> _seen = []; private Pad? _pad; private PadView? _view2; private PadState? _last; private List<(double, double)>? _l, _r; private bool _busy, _live; private long _looked; private string _list = "?";
    public PadHome(MainWindow w) : base(w)
    {
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite); AutomationProperties.SetLiveSetting(_drift, AutomationLiveSetting.Polite); _measure = Ui.Button("Medir a folga", Measure, "Medir a folga das alavancas soltas"); _shake = Ui.Button("Testar vibração", async () => { if (_pad is { } p) { _shake!.IsEnabled = false; await Pads.Shake(p); _shake.IsEnabled = true; } });
        foreach (var x in new UIElement[] { Band(113, ["ATime", "AGpu"], _title, _sub), _which, _test }) Body.Children.Add(x);
        Loaded += (_, _) => { if (!_live) { _live = true; CompositionTarget.Rendering += Frame; } }; Unloaded += (_, _) => { _live = false; CompositionTarget.Rendering -= Frame; };
    }
    private async void Look()
    {
        _busy = true; var l = await Task.Run(Pads.List); _busy = false; var key = string.Join('|', l.Select(p => p.Slot + p.Name)); if (key == _list) return; _list = key;
        var next = l.FirstOrDefault(p => p.Slot == Pick) ?? l.FirstOrDefault(); _which.Children.Clear();
        if (l.Length > 1) { var pick = Ui.Picker("Controle", [.. l.Select(p => p.Name)], () => _pad?.Name ?? "", n => { Pick = l.First(p => p.Name == n).Slot; Use(l.First(p => p.Name == n)); }); (pick.HorizontalAlignment, pick.Margin) = (HorizontalAlignment.Left, new(0, 16, 0, 0)); _which.Children.Add(pick); }
        Use(next);
    }
    private void Use(Pad? p)
    {
        (_pad, _last, _l, _r) = (p, null, null, null); _seen.Clear(); _drift.Text = ""; _test.Children.Clear(); _view2 = null;
        if (p is null) { (_title.Text, _sub.Text) = ("Nenhum controle ligado", "Conecte pelo cabo, pelo receptor ou por Bluetooth. Ele aparece aqui sozinho."); return; }
        (_title.Text, _sub.Text) = (p.Name, "Aperte cada botão e gire as alavancas. O que funciona acende no desenho.");
        _measure.IsEnabled = true; _shake.Visibility = p.Xbox ? Visibility.Visible : Visibility.Collapsed; if (_measure.Parent is Panel a) a.Children.Clear(); foreach (var t in new FrameworkElement[] { _left, _right, _trig, _seenText, _drift }) if (t.Parent is Panel q) q.Children.Remove(t);
        FrameworkElement Fact(string name, TextBlock v) { v.VerticalAlignment = VerticalAlignment.Center; return SettingsPage.Line(name, "", v); }
        var facts = Ui.Stack(Fact("Alavanca esquerda", _left), Fact("Alavanca direita", _right)); if (p.Xbox || p.Sony) facts.Children.Add(Fact("Gatilhos", _trig)); facts.Children.Add(Fact("Botões que já responderam", _seenText)); _shake.Margin = new(10, 0, 0, 0); var acts = Ui.Across(_measure, _shake); acts.Margin = new(0, 16, 0, 0); facts.Children.Add(acts); facts.Children.Add(_drift);
        if (p.Xbox || p.Sony) { _view2 = new(p.Sony, _seen); facts.Width = 330; var wrap = new WrapPanel { Margin = new(0, 18, 0, 0) }; _view2.Width = 400; _view2.Margin = new(0, 0, 32, 12); wrap.Children.Add(_view2); wrap.Children.Add(facts); _test.Children.Add(wrap); }
        else { facts.Margin = new(0, 18, 0, 0); _test.Children.Add(facts); }
        _test.Children.Add(Soft("O teste só lê o controle. Um botão que não acende em nenhuma tentativa costuma estar gasto ou sujo.", 14));
    }
    private void Frame(object? s, EventArgs e)
    {
        var now = Environment.TickCount64; if (!_busy && now - _looked > 2000) { _looked = now; Look(); }
        if (_pad is not { } p || Pads.Now(p) is not { } n) return;
        for (var i = 0; i < n.Names.Length; i++) if (n.Is(i)) _seen.Add(n.Names[i]);
        _l?.Add((n.LeftX, n.LeftY)); _r?.Add((n.RightX, n.RightY)); if (n == _last) return; _last = n; _view2?.Put(n);
        static string At(double x, double y) => $"{Time.N(Math.Min(1, Math.Sqrt(x * x + y * y)) * 100)} %"; Put(_left, At(n.LeftX, n.LeftY)); Put(_right, At(n.RightX, n.RightY)); Put(_trig, $"{Time.N(n.LeftTrigger * 100)} %  ·  {Time.N(n.RightTrigger * 100)} %"); Put(_seenText, $"{_seen.Count} de {n.Names.Length}");
        static void Put(TextBlock t, string v) { if (t.Text != v) t.Text = v; }
    }
    private async void Measure()
    {
        _measure.IsEnabled = false; Pads.Still = true; _drift.Text = "Solte as duas alavancas e não encoste no controle."; await Task.Delay(1500); var who = _pad; (_l, _r) = ([], []); await Task.Delay(2500); var (l, r) = (_l, _r); (_l, _r) = (null, null); (Pads.Still, _measure.IsEnabled) = (false, true);
        if (l is not { Count: > 5 } || r is null || who != _pad) { _drift.Text = "Não deu para medir. Tente de novo."; return; }
        double a = Gamepad.Drift(l), b = Gamepad.Drift(r); var worst = Math.Max(a, b);
        _drift.Text = $"Esquerda {Time.N(a)} %, direita {Time.N(b)} %. " + (worst < 10 ? "Está normal." : worst < Gamepad.Dead ? "Há uma folga pequena, que a maioria dos jogos ignora." : "A folga é grande: o personagem ou a câmera pode andar sozinho. Aumente a zona morta no jogo.");
    }
}
