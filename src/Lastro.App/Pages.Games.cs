using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>Tudo de quem joga num lugar só: o que falta acertar, ajustes, números por cima do jogo, controle e as partidas.</summary>
internal sealed class GamesHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3); private readonly Button _go; private readonly StackPanel _check = new(), _tweaks = new(), _over = new(), _pads = new(), _played = new();
    private (string, string)? _said; private long _asked; private readonly System.Windows.Threading.DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(3) }; private string _near = "?";
    public GamesHome(MainWindow w) : base(w)
    {
        _go = Ui.Button("Preparar para jogar", Prepare, "Ligar os ajustes de jogo recomendados", "Main"); (_go.Height, _go.Padding, _go.VerticalAlignment, _go.Margin) = (38, new(18, 0, 18, 0), VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(_go, Dock.Right); AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        foreach (var x in new UIElement[] { Band(107, ["AGpu", "ATime"], new DockPanel { Children = { _go, Ui.Stack(_title, _sub) } }), _check, _pads, _over, _tweaks, _played }) Body.Children.Add(x);
        _tick.Tick += (_, _) => Near(); Loaded += (_, _) => { Tweaker.Changed -= Changed; Tweaker.Changed += Changed; Draw(); Near(); Played(); _tick.Start(); }; Unloaded += (_, _) => { Tweaker.Changed -= Changed; _tick.Stop(); _said = null; };
    }
    private void Changed() => Dispatcher.BeginInvoke(Draw);
    private static Tweak[] Left => [.. Tweaker.Left().Where(t => t.Group == Tweaks.Games)];
    private async void Prepare()
    {
        var l = Left; if (l.Length == 0) return; var r = await Tweaker.TurnOn(l);
        _said = r.Failed.Length == 0 ? ("Pronto para jogar", "Os ajustes recomendados estão ligados. Dá para desfazer nesta tela ou na aba Otimizar.") : ("Nada mudou", (r.Why ?? "O Windows não aceitou a mudança") + "."); Draw();
    }
    private void Draw()
    {
        var left = Left.Length; var (now, best) = Screen.Rate(); var slow = best > now + 1; var battery = Screen.OnBattery; var n = left + (slow ? 1 : 0) + (battery ? 1 : 0); var busy = Tweaker.Working;
        (_title.Text, _sub.Text) = busy ? ("Preparando o Windows", "Leva alguns segundos.") : _said ?? (n == 0 ? ("Pronto para jogar", "Tela, energia e ajustes de jogo estão como deveriam.") : (n == 1 ? "1 coisa para acertar" : $"{n} coisas para acertar", "O que está abaixo costuma atrapalhar o jogo sem ninguém perceber."));
        (_go.Visibility, _go.IsEnabled) = (left > 0 ? Visibility.Visible : Visibility.Collapsed, !busy);
        _check.Children.Clear(); _check.Children.Add(Title("O PC agora")); _check.Children.Add(Ui.Rule());
        _check.Children.Add(SettingsPage.Line("Tela principal", now == 0 ? "O Windows não informou" : slow ? $"Está em {now} Hz e aceita {best} Hz. Mais Hz deixa o movimento mais suave" : $"Em {now} Hz, o máximo dela nesta resolução", [Mark(!slow), Ui.Button("Abrir", () => StartupHome.Open("ms-settings:display-advanced"), "Abrir os ajustes avançados de tela do Windows")]));
        if (Screen.HasBattery) _check.Children.Add(SettingsPage.Line("Energia", battery ? "Na bateria o notebook rende menos. Ligue na tomada para jogar" : "Ligado na tomada", Mark(!battery)));
        _check.Children.Add(SettingsPage.Line("Placa de vídeo no Windows", "Qual placa cada jogo usa e o agendamento pela placa de vídeo", Ui.Button("Abrir", () => StartupHome.Open("ms-settings:display-advancedgraphics"), "Abrir os ajustes de elementos gráficos do Windows")));
        _tweaks.Children.Clear(); _tweaks.Children.Add(Title("Ajustes para jogos")); _tweaks.Children.Add(Ui.Rule()); foreach (var t in Tweaks.All.Where(t => t.Group == Tweaks.Games)) _tweaks.Children.Add(OptimizeHome.Row(t, busy, One));
        Over();
    }
    private async void One(Tweak t, bool on) { _said = null; var r = on ? await Tweaker.TurnOn([t]) : await Tweaker.TurnOff([t]); if (r.Failed.Length > 0) _said = ("Nada mudou", (r.Why ?? "O Windows não aceitou a mudança") + "."); Draw(); }
    private static TextBlock Mark(bool ok) { var t = Ui.Text(ok ? "Certo" : "Acertar", 13.5, ink: ok ? "Acc" : "Warn", margin: new(0, 0, 14, 0)); t.VerticalAlignment = VerticalAlignment.Center; return t; }

    private static readonly (string Name, string[] Items)[] Sets = [("Só os quadros", ["fps"]), ("Essencial", OverlayPrefs.DefaultItems), ("Tudo", OverlayPrefs.AllItems)];
    private void Over()
    {
        var o = UserPrefs.Now.OverlayNow; void Save(Func<OverlayPrefs, OverlayPrefs> f) { UserPrefs.Save(UserPrefs.Now with { Overlay = f(UserPrefs.Now.OverlayNow).Valid() }); Over(); }
        string Set() => Sets.FirstOrDefault(s => s.Items.SequenceEqual(UserPrefs.Now.OverlayNow.Shown)).Name ?? "Do seu jeito";
        _over.Children.Clear(); _over.Children.Add(Title("Números por cima do jogo")); _over.Children.Add(Ui.Rule());
        _over.Children.Add(SettingsPage.Line("Mostrar durante o jogo", $"Quadros por segundo e temperaturas, sem entrar no jogo. Atalho: {OverlayPrefs.Hotkey}", Ui.Switch("Mostrar durante o jogo", o.On, x => Save(y => y with { On = x }))));
        if (o.On) { _over.Children.Add(SettingsPage.Line("O que mostrar", "", Ui.Picker("O que mostrar", [.. Sets.Select(s => s.Name)], Set, n => Save(y => y with { Items = Sets.First(s => s.Name == n).Items })))); _over.Children.Add(SettingsPage.Line("Canto", "Da tela onde o jogo está", Ui.Picker("Canto dos números", OverlayPrefs.Corners, () => UserPrefs.Now.OverlayNow.Corner, x => Save(y => y with { Corner = x })))); }
        _over.Children.Add(SettingsPage.Line("Medir o desempenho", $"Com o jogo aberto, aperte {OverlayPrefs.BenchHotkey}. Serve para comparar antes e depois de um ajuste", Ui.Button("Ver medições", () => W.Go("Partidas", "Medições"))));
        _over.Children.Add(SettingsPage.Line("Aparência dos números", "Tamanho, cores, fonte, ordem e gravação de tela", Ui.Button("Abrir", () => W.Go("Configurações", "Overlay"), "Abrir todos os ajustes dos números por cima do jogo")));
    }

    private async void Near()
    {
        var (pads, power) = await Task.Run(() => (Pads.List(), Machine.Sample ? [] : Wireless.Now(out _).Where(b => b.Kind == "controle").ToArray())); var key = string.Join('|', pads.Select(p => p.Slot + p.Name)) + string.Join('|', power.Select(b => b.Full)); if (key == _near) return; _near = key;
        _pads.Children.Clear(); _pads.Children.Add(Title("Controle de videogame")); _pads.Children.Add(Ui.Rule());
        if (pads.Length == 0) { _pads.Children.Add(SettingsPage.Line("Nenhum controle ligado", "Conecte pelo cabo, pelo receptor ou por Bluetooth. Ele aparece aqui sozinho", Ui.Button("Bluetooth", () => StartupHome.Open("ms-settings:bluetooth"), "Abrir o Bluetooth do Windows"))); return; }
        for (var i = 0; i < pads.Length; i++) { var p = pads[i]; var b = pads.Length == 1 && power.Length == 1 ? power[0] : null; _pads.Children.Add(SettingsPage.Line(b is null || p.Sony ? p.Name : b.Name, b is null ? "Ligado" : "Bateria: " + b.Full, Ui.Button("Testar", () => { PadHome.Pick = p.Slot; W.Go("Controle de videogame"); }, "Testar o controle"))); }
    }

    private async void Played()
    {
        if (Environment.TickCount64 - _asked < 60_000 && _asked != 0) return; _asked = Environment.TickCount64; var to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); GameRow[] g = [];
        if (!await W.Ask(async p => g = await p.AskAsync<GameRow[]>(Op.Games, new RangeRequest(to - 30 * 86_400_000L, to)))) return;
        _played.Children.Clear(); _played.Children.Add(Title("Jogos dos últimos 30 dias")); _played.Children.Add(Ui.Rule());
        foreach (var x in g.GroupBy(x => x.AppId).Select(x => (x.OrderByDescending(y => y.FromUtcMs).First().Name, Ms: x.Sum(y => y.PlayedMs), Fps: x.Where(y => y.AvgFps is not null).ToArray(), Hot: x.Max(y => y.GpuCMax))).OrderByDescending(x => x.Ms).Take(6))
        {
            var fps = x.Fps.Length == 0 ? null : (double?)(x.Fps.Sum(y => y.AvgFps!.Value * y.PlayedMs) / x.Fps.Sum(y => y.PlayedMs)); var l = new List<string>(); if (fps is { } f) l.Add($"{Time.N(f)} quadros por segundo em média"); if (x.Hot is { } h) l.Add($"placa de vídeo até {Say.C(h)}");
            var time = Ui.Text(Time.Ms(x.Ms), 14); time.VerticalAlignment = VerticalAlignment.Center; _played.Children.Add(SettingsPage.Line(x.Name, l.Count == 0 ? "Sem medição de quadros" : string.Join(", ", l.Select(Lang.Show)), time));
        }
        if (g.Length == 0) _played.Children.Add(Soft("Nenhum jogo ainda. Jogue por um minuto ou mais e ele aparece aqui.", 10));
        var all = Ui.Button("Ver partidas", () => W.Go("Partidas")); var rules = Ui.Button("Regras para cada jogo", () => W.Go("Energia por programa"), "Energia e prioridade que valem enquanto o jogo está aberto"); foreach (var b in new[] { all, rules }) b.Margin = new(0, 14, 10, 0); _played.Children.Add(new WrapPanel { Children = { all, rules } });
        _played.Children.Add(Soft("Numa regra, o plano de energia muda quando o jogo abre e volta quando ele fecha.", 8));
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
