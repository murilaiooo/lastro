using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <summary>Luzes da placa-mãe e do que está ligado nela: escolhe, vê na ventoinha desenhada e aplica.</summary>
internal sealed class LightsHome : SimplePage
{
    private static readonly (string Name, byte R, byte G, byte B)[] Inks = [("Branco", 255, 255, 255), ("Vermelho", 255, 0, 0), ("Laranja", 255, 80, 0), ("Amarelo", 255, 200, 0), ("Verde", 0, 255, 0), ("Ciano", 0, 255, 255), ("Azul", 0, 0, 255), ("Roxo", 130, 0, 255), ("Rosa", 255, 0, 110)];
    private static readonly string[] Forces = ["Suave", "Normal", "Forte"];
    private static string[] Speeds => ["Devagar", Lang.English ? "Medium" : "Média", "Rápida"];
    private static readonly string[] Places = ["Tudo", "Conector JRAINBOW1", "Conector JRAINBOW2"];
    private readonly Stage _fan = new(); private readonly StackPanel _s = new(), _form = new(), _act = new(); private readonly WrapPanel _effects = new(), _native = new(), _songs = new(), _row = new(), _low = new(); private readonly StackPanel _plain = new(); private readonly Border _spill = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, Height = 220 };
    private readonly TextBlock _now = Ui.Text("", 13.5, ink: "Ink2"), _name = Ui.Text("", 40, wrap: true), _look = Ui.Text("", 14.5, ink: "Ink2", margin: new(0, 4, 0, 0), wrap: true), _said = Ui.Text("", 13.5, margin: new(0, 10, 0, 0), wrap: true);
    private LightBook _book = LightBook.Load(); private LightSetup _pick = new(); private LightSetup? _lit; private int _board; private bool _found, _busy, _more, _exact, _build;
    public LightsHome(MainWindow w) : base(w)
    {
        AutomationProperties.SetLiveSetting(_said, AutomationLiveSetting.Polite); Body.Children.Add(_s);
        Loaded += (_, _) => { if (!_found) Find(); }; IsVisibleChanged += (_, _) => Hear(); _fan.Sound = () => _sound;
    }
    public override void Tab(string name) { if (name == "Minhas ventoinhas" && _found) { _build = true; Draw(); Show(); return; } if (name is "Cor fixa" or "Batida" && _found) { Change(_pick with { Effect = LedBoard.Effects.First(x => x.Name == name).Id, Rainbow = name != "Cor fixa", Speed = 1 }); return; } if (name != "Avançado") return; (_exact, _more) = (true, true); if (_found) { Effects(); Draw(); } }
    private async void Find()
    {
        _s.Children.Clear(); _s.Children.Add(Ui.Text("Lendo as luzes", 26));
        if (Machine.Sample) (_found, _board, _pick) = (true, 100, _lit = new(LightArt.Neon, 255, 0, 110));
        else if (await Task.Run(BoardLights.Read) is { } r)
        {
            (_found, _book) = (true, LightBook.Load());
            _lit = _pick = _book.Now is { } mine && LedBoard.Effect(mine.Effect)?.Live == true ? mine : LedBoard.Read(r) ?? new();
            _lit = _pick = _pick with { Lights = _board = LedBoard.Lights(r) };
        }
        _s.Children.Clear();
        if (!_found)
        {
            _s.Children.Add(Ui.Text("O Lastro ainda não sabe controlar as luzes deste PC", 26));
            _s.Children.Add(Soft("Cada placa-mãe tem o seu jeito de falar com as luzes. Até agora só um modelo foi conferido, a MSI MAG B650 TOMAHAWK WIFI. Em outro, escrever sem saber poderia estragar algo, então o Lastro não mexe.", 3));
            var again = Ui.Button("Procurar de novo", Find); (again.HorizontalAlignment, again.Margin) = (HorizontalAlignment.Left, new(0, 14, 0, 0)); _s.Children.Add(again); return;
        }
        if (LedBoard.Effect(_pick.Effect) is { Basic: false } && !LightArt.Sings(_pick.Effect)) _more = true;
        _fan.Row = _book.Row ?? new(); _fan.Spots = _book.Spots;
        if (_pick.Effect == LightArt.Locate) _pick = _was = _pick with { Effect = LightArt.Neon, Rainbow = true }; // fechado no meio da procura
        // O palco usa as cores do tema escuro nos dois temas
        var words = new StackPanel { Children = { _now, _name, _look, _act, _said }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Width = 280, Margin = new(28, 0, 0, 0) };
        var stage = new Grid { Height = 384, Margin = new(0, 4, 0, 0), Children = { _fan, words, _row } }; Theme.OnlyDark(stage.Resources);
        _fan.Lit += c => { var glow = new LinearGradientBrush(Color.FromArgb((byte)(Math.Max(c.R, Math.Max(c.G, c.B)) * .3), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90); glow.Freeze(); _spill.Background = glow; };
        _spill.OpacityMask = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0), GradientStops = { new(Colors.Transparent, 0), new(Colors.Black, .3), new(Colors.Black, .7), new(Colors.Transparent, 1) } };
        AutomationProperties.SetName(_effects, "Efeito"); _effects.Margin = new(0, 14, 0, 0);
        // O palco fica baixo, e o espaço é dos desenhos e dos controles
        void Tall() => stage.Height = Math.Clamp(_view.ActualHeight * .38, 270, 340);
        // Os controles ficam dentro do palco quando há largura. Na janela estreita, descem
        void Seat(bool inside)
        {
            _fan.Side = inside ? 330 : 0; var home = inside ? (Panel)stage : _low; if (_row.Parent is Panel now && now != home) { now.Children.Remove(_row); home.Children.Add(_row); }
            (_row.Width, _row.HorizontalAlignment, _row.VerticalAlignment, _row.Margin) = inside ? (290, HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 14, 0)) : (double.NaN, HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(0));
        }
        Seat(true); stage.SizeChanged += (_, e) => Seat(e.NewSize.Width >= 1100); _view.SizeChanged += (_, _) => Tall(); Tall();
        _s.Children.Add(stage); _s.Children.Add(new Grid { Children = { _spill, Ui.Stack(_low, _effects, _plain, _form) } });
        if (_view.ActualHeight >= 700) _more = true; // cabe tudo: a pessoa vê os desenhos sem procurar
        Effects(); Draw();
    }
    /// <summary>Quantas luzes a placa percorria antes do Lastro. Todo efeito escolhido começa nesse ritmo.</summary>
    private int Original => Math.Max(_book.Before is { } b ? LedBoard.Lights(b) : 0, _board);
    private void Change(LightSetup s, bool draw = true) { _pick = s; _said.Text = ""; if (draw) Draw(); else Preview(); }
    /// <summary>A cor escolhida, no jeito de cada efeito. O que não aceita cor mostra as dele.</summary>
    private static LightSetup As(LightSetup s, LightEffect e) => s with { Effect = e.Id, Speed = LightArt.Sings(e.Id) && !LightArt.Sings(s.Effect) ? 1 : s.Speed, Rainbow = e.Rainbow && (LightArt.Is(e.Id) || s.Rainbow || !e.Color) };
    private void Preview()
    {
        var e = LedBoard.Effect(_pick.Effect)!; _fan.Setup = _pick; Hear(); _name.Text = e.Name; _name.FontSize = e.Name.Length > 15 ? 30 : 40; _look.Text = e.Look + "."; _now.Text = _pick == _lit ? "Aceso no PC" : "Prévia, ainda não aplicada";
        foreach (var r in _effects.Children.OfType<RadioButton>().Concat(_native.Children.OfType<RadioButton>()).Concat(_songs.Children.OfType<RadioButton>())) if (r.Tag is int id && r.Content is Panel p) { ((MiniFan)p.Children[0]).Setup = id == _pick.Effect ? _pick : As(_pick, LedBoard.Effect(id)!); r.IsChecked = id == _pick.Effect; }
    }
    private volatile bool _hear; private volatile SoundFrame? _sound; private Thread? _ear;
    /// <summary>Com o efeito Música na tela, o desenho segue o som de verdade. Fora dela, ninguém ouve nada.</summary>
    private void Hear()
    {
        _hear = !Machine.Sample && IsVisible && LightArt.Sings(_pick.Effect); if (!_hear || _ear is { IsAlive: true }) return;
        _ear = new(() => { using var l = new SoundListener(); while (_hear) _sound = l.Wait(15); _sound = null; }) { IsBackground = true, Name = "Som" }; _ear.Start();
    }
    private static TextBlock Small(string s) => Ui.Text(s, 14.5, true, margin: new(0, 18, 0, 8));
    private void Effects()
    {
        _effects.Children.Clear(); _native.Children.Clear(); _songs.Children.Clear(); _plain.Children.Clear();
        _plain.Children.Add(Small("Música")); _plain.Children.Add(Soft("Seguem o som que está tocando no PC.", 0)); _plain.Children.Add(_songs); _songs.Margin = new(0, 10, 0, 0);
        if (_more) { _plain.Children.Add(Small("Originais da placa")); _plain.Children.Add(Soft("Repetem a mesma luz em cada fio, sem formar desenho. Em troca, funcionam com o Lastro fechado e podem ficar gravados para quando o PC liga.", 0)); _plain.Children.Add(_native); _native.Margin = new(0, 10, 0, 0); }
        foreach (var x in LedBoard.Effects.Where(x => x.Basic || _more || LightArt.Sings(x.Id)))
        {
            var t = Ui.Text(x.Id == LedBoard.Temperature ? "Temperatura" : x.Name, 13, wrap: true); (t.TextAlignment, t.HorizontalAlignment, t.Margin) = (TextAlignment.Center, HorizontalAlignment.Center, new(0, 6, 0, 0));
            var r = new RadioButton { Tag = x.Id, GroupName = "Efeito", ToolTip = x.Look, Content = Ui.Stack(new MiniFan(As(_pick, x)) { Width = 76, Height = 76 }, t), Width = 120, Margin = new(0, 0, 6, 6) };
            Theme.OnlyDark(((Panel)r.Content).Resources); AutomationProperties.SetName(r, x.Name + ". " + x.Look); r.SetResourceReference(StyleProperty, "Tile"); var id = x.Id; r.Checked += (_, _) => { if (_pick.Effect != id) Change(As(_pick, x) with { Lights = Original }); }; (LedBoard.Native(id) ? _native : LightArt.Sings(id) ? _songs : _effects).Children.Add(r);
        }
        var more = Ui.Button(_more ? "Mostrar menos" : $"Mais {LedBoard.Effects.Count(x => !x.Basic && !LightArt.Sings(x.Id))}", () => { _more = !_more; Effects(); Preview(); }, _more ? "Mostrar só os principais efeitos" : "Mostrar todos os efeitos"); (more.VerticalAlignment, more.Margin) = (VerticalAlignment.Center, new(4, 0, 0, 8)); _effects.Children.Add(more);
    }
    private void Draw()
    {
        var focus = Keyboard.FocusedElement is Button { Tag: string on } && IsKeyboardFocusWithin ? on : null;
        Preview(); _form.Children.Clear(); _act.Children.Clear(); var e = LedBoard.Effect(_pick.Effect)!; var row = _row; row.Children.Clear();
        void Part(string name, FrameworkElement x) { var h = Ui.Text(name, 14.5, true, margin: new(0, 12, 0, 8)); x.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(new StackPanel { Children = { h, x }, Margin = new(0, 0, 44, 0) }); }
        if (e.Color)
        {
            // Uma fita de luz: cada pedaço é uma cor, e o escolhido acende
            var strip = new WrapPanel { MaxWidth = 272 }; AutomationProperties.SetName(strip, "Cor");
            if (e.Rainbow) strip.Children.Add(Lamp(LightArt.Is(e.Id) ? "Cores do desenho" : "Arco-íris", null, _pick.Rainbow, () => Change(_pick with { Rainbow = true })));
            foreach (var c in Inks) strip.Children.Add(Lamp(c.Name, Color.FromRgb(c.R, c.G, c.B), !_pick.Rainbow && (_pick.R, _pick.G, _pick.B) == (c.R, c.G, c.B), () => Change(_pick with { R = c.R, G = c.G, B = c.B, Rainbow = false })));
            Part("Cor", new Border { Child = strip, Background = Disc.Solid(8, 9, 11), CornerRadius = new(8), Padding = new(6) });
            if (focus is not null) strip.Children.OfType<Button>().FirstOrDefault(x => focus.Equals(x.Tag))?.Focus();
        }
        if (LightArt.Sings(e.Id)) { var tabs = Ui.Tabs("Força das batidas", Forces, Forces[Math.Clamp(_pick.Speed, 0, 2)], x => Change(_pick with { Speed = Array.IndexOf(Forces, x) }, false)); tabs.Height = 46; foreach (FrameworkElement x in tabs.Children) x.VerticalAlignment = VerticalAlignment.Center; Part("Força", tabs); }
        if (e.Speed) { var tabs = Ui.Tabs("Velocidade das luzes", Speeds, Speeds[Math.Clamp(_pick.Speed, 0, 2)], x => Change(_pick with { Speed = Array.IndexOf(Speeds, x) }, false)); tabs.Height = 46; foreach (FrameworkElement x in tabs.Children) x.VerticalAlignment = VerticalAlignment.Center; Part("Velocidade", tabs); }
        if (e.Id != 0)
        {
            var pct = Ui.Text($"{_pick.Bright * 10} %", 14.5); (pct.Margin, pct.VerticalAlignment, pct.Width) = (new(14, 0, 0, 0), VerticalAlignment.Center, 46);
            var bright = new Slider { Minimum = 1, Maximum = 10, SmallChange = 1, LargeChange = 2, TickFrequency = 1, IsSnapToTickEnabled = true, Value = Math.Max(1, _pick.Bright), Width = 180, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(bright, "Brilho");
            bright.ValueChanged += (_, _) => { pct.Text = $"{bright.Value * 10:0} %"; Change(_pick with { Bright = (int)bright.Value }, false); };
            var both = Ui.Across(bright, pct); both.Height = 46; Part("Brilho", both);
        }
        var go = Ui.Button("Aplicar no PC", () => Do(() => Send(_pick), "Pronto. A placa confirmou. Vale até o PC desligar."), style: "Main"); (go.Height, go.Padding, go.HorizontalAlignment, go.Margin, go.IsEnabled) = (38, new(22, 0, 22, 0), HorizontalAlignment.Left, new(0, 20, 0, 0), !_busy); _act.Children.Add(go);
        if (_pick == _lit && !e.Live)
        {
            // Quem repõe a luz quando o PC liga é a memória da placa: não depende de nenhum programa aberto
            var keep = Ui.Button("Manter ao ligar o PC", () => { if (Parts.Sure(W, "Manter ao ligar o PC", "O efeito escolhido fica gravado na placa-mãe e volta sozinho quando o PC liga, sem precisar de nenhum programa aberto.\n\nEla aguenta um número limitado de gravações: use só quando decidir.")) Do(() => Send(_pick, true), "Pronto. Gravado na placa."); }, "Gravar o efeito de agora na memória da placa");
            (keep.HorizontalAlignment, keep.Margin, keep.IsEnabled) = (HorizontalAlignment.Left, new(0, 10, 0, 0), !_busy); _act.Children.Add(keep);
        }
        if (LightArt.Sings(e.Id)) _form.Children.Add(Soft("Este efeito pisca com a música. Se luz piscante faz mal a você ou a alguém por perto, use a força Suave ou escolha outro efeito.", 12));
        if (LightArt.Sings(e.Id)) _form.Children.Add(Soft("Toque uma música e veja aqui também. O Lastro ouve só o que sai das caixas do PC, na hora, para mover as luzes. Nada é gravado nem enviado, e o microfone não é usado.", 12));
        if (e.Live && RulesHome.Trouble("Este efeito", "Ele", new(2, 2, 0)) is { } no) _form.Children.Add(Soft(no, 12));
        else if (e.Live) _form.Children.Add(Soft("Quem pinta este desenho é o ícone do Lastro ao lado do relógio. Com ele fechado, as luzes param no último quadro.", 12));
        // Meteoro e parecidos andam por todas as luzes que a placa acha que existem, mesmo as que não existem. É daí que vem a pausa
        if (_pick.Effect is 7 or 15 or 16 or 17 or 20 or 23 or 27 or 35 or 36 or LedBoard.Mix && Original > _fan.Row.Lights)
        {
            string[] of = ["Como a placa faz", "Sem pausa"]; var none = (_pick.Lights is 0 ? _board : _pick.Lights) <= _fan.Row.Lights;
            var tabs = Ui.Tabs("Pausa entre as voltas", of, of[none ? 1 : 0], x => Change(_pick with { Lights = x == of[1] ? _fan.Row.Lights : Original })); tabs.Height = 46; foreach (FrameworkElement x in tabs.Children) x.VerticalAlignment = VerticalAlignment.Center; Part("Pausa entre as voltas", tabs);
        }
        _maker = Maker(); if (_maker) _form.Children.Add(Soft("O programa de luzes do fabricante está aberto e também manda nelas. Vale a última mudança, feita aqui ou lá. Ele pode repor o efeito dele quando o PC liga.", 12));
        var open = Ui.Button(_exact ? "Fechar opções avançadas" : "Cor exata, perfis e mais", () => { _exact = !_exact; Draw(); }); open.Margin = new(0, 0, 10, 8); var line = new WrapPanel { Children = { open }, Margin = new(0, 20, 0, 0), IsEnabled = !_busy };
        if (!Machine.Sample && _book.Before is { } old)
        {
            var undo = Ui.Button("Voltar às luzes de antes do Lastro", () => Do(() => { var bad = BoardLights.Restore(old); if (bad is null) (_book = _book with { Now = null }).Save(); return bad; }, "Pronto. As luzes voltaram ao que eram antes do Lastro.", true)); undo.Margin = new(0, 0, 10, 8); line.Children.Add(undo);
        }
        var build = Ui.Button(_build ? "Fechar minhas ventoinhas" : "Minhas ventoinhas", () => { _build = !_build; Draw(); if (_build) Show(); }); build.Margin = new(0, 0, 10, 8); line.Children.Insert(0, build);
        _form.Children.Add(line); if (_build) Build(); if (_exact) Advanced(e);
        var pause = Ui.Switch("Desenho em movimento", Moving.On, Moving.Switch); var label = Ui.Text("Desenho em movimento", 13.5, ink: "Ink2"); (label.VerticalAlignment, label.Margin) = (VerticalAlignment.Center, new(10, 0, 0, 0)); var move = Ui.Across(pause, label); move.Margin = new(14, 0, 0, 8); move.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(move);
        _form.Children.Add(Soft(e.Id == LightArt.Party ? "A Balada sorteia na hora. O desenho daqui e o das ventoinhas podem mostrar efeitos diferentes." : LightArt.Is(e.Id) ? "O que aparece aqui é a mesma conta que vai para as ventoinhas." : "O desenho segue o que foi filmado em um PC de verdade com esta placa, no devagar. O Piscar duplo e parte das outras velocidades são aproximados.", 6));
    }
    private LightSetup? _was; private FrameworkElement? _seat;
    /// <summary>A parte aberta fica abaixo da dobra: a tela desce até ela.</summary>
    private void Show() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _seat?.BringIntoView(new Rect(0, -60, 10, 480)));
    /// <summary>A pessoa diz quantas ventoinhas há em cada conector e onde ficam. Os desenhos passam a sair no lugar certo.</summary>
    private void Seats()
    {
        var seats = (_book.Seats ?? LightArt.Usual).ToList(); var finding = _lit?.Effect == LightArt.Locate;
        void Put(IEnumerable<FanSeat> l) { var s = l.OrderByDescending(x => x.Wire).ThenBy(x => x.At).ToArray(); Keep(_book with { Seats = s }); _fan.Spots = _book.Spots; Draw(); }
        _form.Children.Add(Soft(finding ? "Olhe para o PC: cada ventoinha acendeu de uma cor. Diga aqui onde cada cor está. Duas da mesma cor dividem o mesmo fio e contam como uma." : "Os desenhos passam de uma ventoinha para a outra. Diga onde ficam as suas para tudo sair no lugar certo.", 14));
        var find = Ui.Button(finding ? "Pronto, voltar ao desenho" : "Acender cada uma de uma cor", () =>
        {
            if (finding) { _pick = _was ?? new(LightArt.Neon, Rainbow: true); Do(() => Send(_pick), ""); }
            else { _was = _pick; var go = _pick with { Effect = LightArt.Locate, Bright = 10 }; _pick = go; Do(() => Send(go), ""); }
        }, style: finding ? "Main" : null); (find.HorizontalAlignment, find.Margin, find.IsEnabled) = (HorizontalAlignment.Left, new(0, 12, 0, 4), !_busy); _form.Children.Add(find); _seat = find;
        foreach (var wire in new[] { 2, 1 })
        {
            var mine = seats.Where(s => s.Wire == wire).OrderBy(s => s.At).ToArray(); var w = wire;
            string[] many = ["Nenhuma", "1", "2", "3", "4"];
            var tabs = Ui.Tabs($"Ventoinhas no conector JRAINBOW{w}", many, many[mine.Length], x => { var n = Array.IndexOf(many, x); if (n + seats.Count - mine.Length > 0) Put(seats.Where(s => s.Wire != w || s.At < n).Concat(Enumerable.Range(mine.Length, Math.Max(0, n - mine.Length)).Select(i => new FanSeat(w, i, w == 2 ? Math.Min(i, 2) : 5)))); else Draw(); });
            _form.Children.Add(Small($"Conector JRAINBOW{w}")); _form.Children.Add(tabs);
            foreach (var seat in mine)
            {
                var c = LightArt.Flags[LightArt.Flag(w, seat.At)]; var dot = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) };
                var t = Ui.Text(finding ? $"A {c.Name} está em" : $"A {seat.At + 1}ª da fila está em", 14); (t.Width, t.VerticalAlignment) = (190, VerticalAlignment.Center);
                var pick = Ui.Picker($"Lugar da {seat.At + 1}ª ventoinha do conector JRAINBOW{w}", LightArt.Places, () => LightArt.Places[seat.Place], x => Put(seats.Select(s => s == seat ? s with { Place = Array.IndexOf(LightArt.Places, x) } : s).ToArray()));
                var line = finding ? Ui.Across(dot, t, pick) : Ui.Across(t, pick); line.Margin = new(0, 8, 0, 0); _form.Children.Add(line);
            }
        }
        _form.Children.Add(Small("Luzes em cada ventoinha")); _form.Children.Add(Ui.Tabs("Luzes em cada ventoinha", ["6", "8", "9", "12", "16", "20"], _fan.Row.Leds.ToString(), x => { _fan.Row = _fan.Row with { Leds = int.Parse(x) }; Keep(_book with { Row = _fan.Row }); Draw(); }));
    }
    /// <summary>O desenho segue as ventoinhas da pessoa. Nada disto muda as luzes de verdade.</summary>
    private void Build()
    {
        if (LightArt.Is(_pick.Effect)) { Seats(); return; }
        var row = new WrapPanel { Margin = new(0, 12, 0, 0) }; _form.Children.Add(row);
        void Pick(string name, string[] of, int now, Func<int, FanRow> put)
        {
            var tabs = Ui.Tabs(name, of, now.ToString(), x => { _fan.Row = put(int.Parse(x)); Keep(_book with { Row = _fan.Row }); Draw(); });
            var s = Ui.Stack(Ui.Text(name, 14.5, true, margin: new(0, 0, 0, 8)), tabs); s.Margin = new(0, 0, 28, 8); row.Children.Add(s);
        }
        Pick("Ventoinhas ligadas em sequência", ["1", "2", "3", "4"], _fan.Row.Fans, n => _fan.Row with { Fans = n }); Pick("Luzes em cada uma", ["6", "8", "9", "12", "16", "20"], _fan.Row.Leds, n => _fan.Row with { Leds = n });
        _form.Children.Add(Soft("Muda só o desenho. Em sequência são as que a luz percorre uma depois da outra; as que acendem juntas contam uma vez.", 2));
    }
    private void Advanced(LightEffect e)
    {
        if (e.Color)
        {
            _form.Children.Add(Small("Cor exata")); var wheel = new Wheel { Width = 160, Height = 160 }; var boxes = new StackPanel { Margin = new(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var fields = new List<TextBox>();
            void Put(LightSetup s) { Change(s with { Rainbow = false }, false); wheel.Mark(s.R, s.G, s.B); foreach (var (f, v) in fields.Zip([s.R, s.G, s.B])) if (f.Text != v.ToString()) f.Text = v.ToString(); }
            foreach (var (n, i) in new[] { "Vermelho", "Verde", "Azul" }.Select((n, i) => (n, i)))
            {
                var f = new TextBox { Text = new[] { _pick.R, _pick.G, _pick.B }[i].ToString(), Width = 64, MaxLength = 3 }; AutomationProperties.SetName(f, n + ", de 0 a 255"); fields.Add(f);
                void Take() { if (byte.TryParse(f.Text, out var v)) Put(i switch { 0 => _pick with { R = v }, 1 => _pick with { G = v }, _ => _pick with { B = v } }); else f.Text = new[] { _pick.R, _pick.G, _pick.B }[i].ToString(); }
                f.LostKeyboardFocus += (_, _) => Take(); f.KeyDown += (_, k) => { if (k.Key == Key.Enter) Take(); };
                var t = Ui.Text(n, 13.5, ink: "Ink2"); (t.Width, t.VerticalAlignment) = (80, VerticalAlignment.Center); var row = Ui.Across(t, f); row.Margin = new(0, 4, 0, 4); boxes.Children.Add(row);
            }
            wheel.Mark(_pick.R, _pick.G, _pick.B); wheel.Picked += (r, g, b) => Put(_pick with { R = r, G = g, B = b });
            _form.Children.Add(Ui.Across(wheel, boxes));
        }
        if (!e.Live) { _form.Children.Add(Small("Onde aplicar")); _form.Children.Add(Ui.Tabs("Onde aplicar as luzes", Places, Places[Math.Clamp(_pick.Zone, 0, 2)], x => Change(_pick with { Zone = Array.IndexOf(Places, x) }, false))); }
        _form.Children.Add(Small("Perfis"));
        for (var i = 0; i < 3; i++)
        {
            var k = i; var saved = _book.Profiles?[k]; var has = saved is not null && LedBoard.Effect(saved.Effect) is not null;
            var use = Ui.Button("Usar", () => { if (saved!.Lights is 0) saved = saved with { Lights = Original }; Reveal(saved); Change(saved); Do(() => Send(saved!), $"Pronto. Perfil {k + 1} aplicado."); }, $"Usar o perfil {k + 1}"); var put = Ui.Button("Guardar aqui", () => { var l = (_book.Profiles ?? new LightSetup?[3]).ToArray(); l[k] = _pick; Keep(_book with { Profiles = l }); Draw(); Say($"Guardado no perfil {k + 1}.", "Acc"); }, $"Guardar a escolha de agora no perfil {k + 1}");
            (use.IsEnabled, use.Margin, put.Margin) = (has, new(12, 0, 8, 0), new(0)); var t = Ui.Text($"Perfil {k + 1}: {(has ? LedBoard.Effect(saved!.Effect)!.Name : "vazio")}", 14); t.VerticalAlignment = VerticalAlignment.Center; (t.MinWidth, t.TextTrimming) = (140, TextTrimming.CharacterEllipsis); var row = Ui.Across(t, use, put); row.Margin = new(0, 0, 0, 8); _form.Children.Add(row);
        }
    }

    private void Keep(LightBook b) { if (Machine.Sample) _book = b; else if (b.Save()) _book = b; else Say("Não deu para gravar a sua escolha.", "Warn"); }
    /// <summary>Roda fora da tela. Antes da primeira mudança, guarda o que a placa tinha.</summary>
    private string? Send(LightSetup s, bool save = false) { var bad = Write(s, save, out var book); if (book is not null) _book = book; return bad; }
    /// <summary>Troca só o desenho, com a cor, a velocidade e o brilho que a pessoa já usa. É o atalho do Início.</summary>
    internal static (string? Bad, LightSetup Now) Quick(int id)
    {
        var book = LightBook.Load(); var row = Machine.Sample ? null : BoardLights.Read(); if (!Machine.Sample && row is null) return ("O controlador de luz não respondeu. Nada mudou", new());
        var now = book.Now ?? (row is null ? null : LedBoard.Read(row)) ?? new();
        var s = As(now, LedBoard.Effect(id)!) with { Lights = row is null ? 0 : Math.Max(book.Before is { } b ? LedBoard.Lights(b) : 0, LedBoard.Lights(row)) };
        return (Write(s, false, out _), s);
    }
    private static string? Write(LightSetup s, bool save, out LightBook? kept)
    {
        kept = null; if (Machine.Sample) return null;
        var book = LightBook.Load();
        if (book.Before is null)
        {
            if (BoardLights.Read() is not { } old) return "O controlador de luz não respondeu. Nada mudou";
            book = book with { Before = old };
            if (!book.Save()) return "Não deu para guardar a configuração de antes. Nada mudou";
        }
        // Primeiro o arquivo: o ícone para o efeito dele antes de a placa receber o novo
        book = book with { Now = s }; if (!book.Save()) return "Não deu para guardar a sua escolha. Nada mudou";
        kept = book;
        if (!LedBoard.Effect(s.Effect)!.Live) return BoardLights.Set(s, save);
        if (LightArt.Is(s.Effect)) return null; // desenho: só o ícone escreve. Uma cor mandada daqui ficaria por cima dele
        // O ícone cuida do efeito; o tamanho da fila vai daqui, e fica quando ele escreve
        return s.Lights > 0 && BoardLights.Read() is { } now && LedBoard.Lights(now) != s.Lights && LedBoard.Read(now) is { } lit ? BoardLights.Set(lit with { Lights = s.Lights }) : null;
    }
    private async void Do(Func<string?> work, string done, bool read = false)
    {
        if (_busy) return;
        _busy = true; Draw(); Say("Aplicando", "Ink2");
        var sent = _pick; var live = LedBoard.Effect(sent.Effect)?.Live == true; var bad = await Task.Run(work); _busy = false;
        if (read && bad is null && await Task.Run(BoardLights.Read) is { } r && LedBoard.Read(r) is { } now) { _pick = _lit = now with { Lights = _board = LedBoard.Lights(r) }; now = _pick; Reveal(now); } else if (bad is null && !read) (_lit, _board) = (sent, sent.Lights);
        Draw(); Say(bad is null ? live && !read ? "Escolhido. O ícone do Lastro assume as luzes em alguns segundos." : done : bad + ".", bad is null ? "Acc" : "Warn");
    }
    /// <summary>Um efeito que não está entre os principais abre a lista inteira, para aparecer marcado.</summary>
    private void Reveal(LightSetup s) { if (_more || LightArt.Sings(s.Effect) || LedBoard.Effect(s.Effect)!.Basic) return; _more = true; Effects(); }
    private void Say(string s, string ink) { _said.Text = s; _said.SetResourceReference(TextBlock.ForegroundProperty, ink); }
    private bool _maker;
    /// <summary>O aviso some quando o outro programa fecha, sem precisar sair da tela.</summary>
    public override void Live(LiveReply? l) { var now = Environment.TickCount64; if (now - _asked < 10_000) return; _asked = now; if (Maker() != _maker) Draw(); }
    private long _asked;
    private static bool Maker() { if (Machine.Sample) return false; var l = Process.GetProcessesByName("LEDKeeper2"); foreach (var p in l) p.Dispose(); return l.Length > 0; }

    /// <param name="c">Nulo é o arco-íris.</param>
    private static Button Lamp(string name, Color? c, bool on, Action go)
    {
        Brush ink; if (c is { } k) ink = new SolidColorBrush(k); else { var l = new LinearGradientBrush { StartPoint = new(0, .5), EndPoint = new(1, .5) }; for (var i = 0; i <= 6; i++) { var (r, g, b) = LightPreview.Hue(i / 6.0); l.GradientStops.Add(new(Color.FromRgb(r, g, b), i / 6.0)); } ink = l; }
        var lamp = new Border { Width = 30, Height = on ? 30 : 10, CornerRadius = new(on ? 6 : 5), Background = ink, Opacity = on ? 1 : .8, VerticalAlignment = VerticalAlignment.Center };
        if (on) lamp.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = c ?? Colors.White, BlurRadius = 18, ShadowDepth = 0, Opacity = .9 };
        var x = Ui.Button(new Grid { Width = 38, Height = 34, Background = Brushes.Transparent, Children = { lamp } }, go, on ? name + ", escolhida" : name, "Lamp"); x.Tag = name; return x;
    }
}

/// <summary>Roda de cores: o ângulo é a cor, a distância do centro é a força dela.</summary>
internal sealed class Wheel : Grid
{
    public static readonly Brush Rainbow = Conic(26);
    private readonly Ellipse _mark = new() { Width = 14, Height = 14, StrokeThickness = 2.5, Stroke = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = .9 } };
    public event Action<byte, byte, byte>? Picked;
    public Wheel()
    {
        AutomationProperties.SetName(this, "Roda de cores. Os campos ao lado fazem o mesmo pelo teclado"); Cursor = Cursors.Cross;
        Children.Add(new Ellipse { Fill = Conic(200) }); Children.Add(_mark);
        MouseLeftButtonDown += (_, e) => { CaptureMouse(); Take(e.GetPosition(this)); }; MouseLeftButtonUp += (_, _) => ReleaseMouseCapture(); MouseMove += (_, e) => { if (IsMouseCaptured) Take(e.GetPosition(this)); };
    }
    private void Take(Point p)
    {
        double x = p.X / Width * 2 - 1, y = p.Y / Height * 2 - 1; var (r, g, b) = At(Math.Atan2(y, x) / (2 * Math.PI), Math.Min(1, Math.Sqrt(x * x + y * y))); Picked?.Invoke(r, g, b);
    }
    public void Mark(byte r, byte g, byte b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, h = d == 0 ? 0 : max == r ? (g - b) / d : max == g ? 2 + (b - r) / d : 4 + (r - g) / d;
        var (a, s) = (h / 6 * 2 * Math.PI, max == 0 ? 0 : d / max); _mark.Margin = new((1 + Math.Cos(a) * s) * Width / 2 - 7, (1 + Math.Sin(a) * s) * Height / 2 - 7, 0, 0);
    }
    private static (byte, byte, byte) At(double h, double s) { var (r, g, b) = LightPreview.Hue(h); byte M(byte c) => (byte)Math.Round(255 - (255 - c) * s); return (M(r), M(g), M(b)); }
    private static ImageBrush Conic(int n)
    {
        var px = new byte[n * n * 4];
        for (var y = 0; y < n; y++) for (var x = 0; x < n; x++)
            { double u = (x + .5) / n * 2 - 1, v = (y + .5) / n * 2 - 1; var (r, g, b) = At(Math.Atan2(v, u) / (2 * Math.PI), Math.Min(1, Math.Sqrt(u * u + v * v))); var i = (y * n + x) * 4; (px[i], px[i + 1], px[i + 2], px[i + 3]) = (b, g, r, 255); }
        var img = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4); img.Freeze(); var brush = new ImageBrush(img); brush.Freeze(); return brush;
    }
}

/// <summary>
/// A luz de uma ventoinha acesa, calculada ponto a ponto: ela sai do miolo, quase branca, tinge as pás inteiras e morre depois da borda.
/// O palco e as miniaturas usam o mesmo desenho, para um ser promessa do outro.
/// </summary>
internal sealed class Disc
{
    /// <summary>Quanto o desenho passa da borda da ventoinha, para caber o que vaza.</summary>
    public const double Reach = 1.4;
    private const int Slices = 240; private readonly int _n; private readonly byte[] _px, _slice; private readonly float[] _gain, _white, _blade; private readonly WriteableBitmap _b;
    public ImageSource Image => _b;
    public Disc(int size)
    {
        _n = size; _px = new byte[size * size * 4]; _slice = new byte[size * size]; _gain = new float[size * size]; _white = new float[size * size]; _blade = new float[size * size]; _b = new(size, size, 96, 96, PixelFormats.Pbgra32, null);
        for (var y = 0; y < size; y++) for (var x = 0; x < size; x++)
        {
            double u = ((x + .5) / size * 2 - 1) * Reach, v = ((y + .5) / size * 2 - 1) * Reach, r = Math.Sqrt(u * u + v * v), a = Math.Atan2(v, u) + Math.PI / 2; var k = y * size + x;
            _slice[k] = (byte)((int)Math.Floor(a / (2 * Math.PI) * Slices + Slices) % Slices);
            var soft = 2.2 / size * Reach; double In(double edge) => Math.Clamp((edge - r) / soft + .5, 0, 1);
            var lit = .7 + .32 * Math.Exp(-Math.Max(0, r - .27) * 3); var hub = In(.225);
            _gain[k] = (float)((lit * (1 - hub) + .2 * hub) * In(.97) + (1 - In(.97)) * .3 * Math.Pow(Math.Clamp((Reach - r) / (Reach - .97), 0, 1), 1.8));
            _white[k] = (float)(Math.Exp(-Math.Pow((r - .27) / .075, 2)) * (1 - hub));
            _blade[k] = (float)(r is > .25 and < .97 ? .1 * Math.Clamp((r - .25) * 4, 0, 1) * Math.Max(0, Math.Sin(9 * (a + r * .9))) : 0);
        }
        _lit = [.. Enumerable.Range(0, _slice.Length).Where(k => _gain[k] > 0 || _white[k] > 0)];
    }
    private (byte R, byte G, byte B)[]? _last;
    /// <summary>Só os pontos onde a luz chega. Os cantos ficam sempre transparentes.</summary>
    private readonly int[] _lit;
    private static readonly Dictionary<int, double[]> Table = [];
    /// <summary>Quanto de cada luz chega a cada fatia do círculo. Só depende de quantas luzes há: a conta é feita uma vez.</summary>
    private static double[] Weights(int n)
    {
        if (Table.TryGetValue(n, out var t)) return t;
        t = new double[Slices * n]; var wide = Math.Max(.36, 2.2 / n);
        for (var s = 0; s < Slices; s++)
            for (var i = 0; i < n; i++) { var d = (s + .5) / Slices * 2 * Math.PI - ((i + .5) / n * 2 * Math.PI - .79); d = Math.IEEERemainder(d, 2 * Math.PI); t[s * n + i] = Math.Exp(-d * d / (2 * wide * wide)); }
        return Table[n] = t;
    }
    /// <summary>A primeira luz fica logo à esquerda do topo e as outras seguem o relógio, como no vídeo de referência.</summary>
    public Disc Show((byte R, byte G, byte B)[] led)
    {
        if (_last is { } was && was.AsSpan().SequenceEqual(led)) return this; // cor parada: a imagem já é esta
        _last = [.. led];
        Span<float> c = stackalloc float[Slices * 3]; var weigh = Weights(led.Length);
        for (var s = 0; s < Slices; s++)
        {
            double r = 0, g = 0, b = 0, sum = 0;
            for (var i = 0; i < led.Length; i++) { var w = weigh[s * led.Length + i]; sum += w; r += led[i].R * w; g += led[i].G * w; b += led[i].B * w; }
            (c[s * 3], c[s * 3 + 1], c[s * 3 + 2]) = ((float)(r / sum), (float)(g / sum), (float)(b / sum));
        }
        foreach (var k in _lit)
        {
            var s = _slice[k] * 3; float r = c[s], g = c[s + 1], b = c[s + 2], top = Math.Max(r, Math.Max(g, b)), w = _white[k] * top * .85f, m = _gain[k] * (1 - _blade[k]); var o = k * 4;
            float R = Math.Min(255, r * m + w), G = Math.Min(255, g * m + w), B = Math.Min(255, b * m + w);
            (_px[o], _px[o + 1], _px[o + 2], _px[o + 3]) = ((byte)B, (byte)G, (byte)R, (byte)Math.Max(R, Math.Max(G, B)));
        }
        _b.WritePixels(new(0, 0, _n, _n), _px, _n * 4, 0); return this;
    }
    public static Brush Solid(byte r, byte g, byte b, byte a = 255) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    public static Pen Line(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }
    public static (byte R, byte G, byte B) Mean((byte R, byte G, byte B)[] l) => ((byte)l.Average(x => x.R), (byte)l.Average(x => x.G), (byte)l.Average(x => x.B));
    /// <summary>Um clarão redondo. A cor fica cheia e quem enfraquece é a transparência, para não virar cinza.</summary>
    public static void Glow(DrawingContext d, (byte R, byte G, byte B) c, Point at, double rx, double ry, double gain)
    {
        var m = Math.Max(c.R, Math.Max(c.G, c.B)); if (m < 5) return; var p = gain * Math.Pow(m / 255.0, .6); var h = new RadialGradientBrush();
        foreach (var (k, o) in new[] { (1, 0), (.62, .2), (.3, .45), (.09, .74), (0, 1.0) }) h.GradientStops.Add(new(Color.FromArgb((byte)(p * k * 255), (byte)(c.R * 255 / m), (byte)(c.G * 255 / m), (byte)(c.B * 255 / m)), o));
        h.Freeze(); d.DrawEllipse(h, null, at, rx, ry);
    }
}

/// <summary>Relógio de desenho que só anda com o elemento à vista e a janela aberta.</summary>
internal abstract class Moving : FrameworkElement
{
    private readonly DispatcherTimer _beat; private readonly Stopwatch _clock = new(); private double _still = 1.3; private Window? _w;
    public static bool On { get; private set; } = SystemParameters.ClientAreaAnimation;
    private static event Action? Switched;
    public static void Switch(bool on) { On = on; Switched?.Invoke(); }
    /// <summary>Outra janela tapa a do Lastro inteira. Quem descobre é a janela.</summary>
    public static bool Covered { get; private set; }
    public static void Cover(bool covered) { if (Covered == covered) return; Covered = covered; Switched?.Invoke(); }
    protected double T => On ? _clock.Elapsed.TotalSeconds + 1.3 : _still;
    protected Moving(int fps)
    {
        _beat = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / fps) }; _beat.Tick += (_, _) => InvalidateVisual(); IsVisibleChanged += (_, _) => Run();
        Loaded += (_, _) => { Switched -= Run; Switched += Run; if (_w is null && Window.GetWindow(this) is { } w) { _w = w; w.StateChanged += State; } Run(); };
        Unloaded += (_, _) => { Switched -= Run; if (_w is not null) _w.StateChanged -= State; _w = null; _beat.Stop(); _clock.Stop(); };
    }
    protected void Again() { if (On && _clock.IsRunning) _clock.Restart(); }
    private void State(object? s, EventArgs e) => Run();
    private void Run() { if (!On && _clock.IsRunning) _still = _clock.Elapsed.TotalSeconds + 1.3; if (On && !Covered && IsVisible && _w is { WindowState: not WindowState.Minimized }) { _clock.Start(); _beat.Start(); } else { _clock.Stop(); _beat.Stop(); } if (!Covered) InvalidateVisual(); }
}

/// <summary>As ventoinhas de frente, na ordem em que a luz passa por elas. O fundo é sempre escuro, porque luz só se vê no escuro.</summary>
internal sealed class Stage : Moving
{
    private static readonly Brush Night = Disc.Solid(8, 9, 11), Frame = Disc.Solid(17, 18, 21), Well = Disc.Solid(10, 11, 13), Blade = Disc.Solid(27, 28, 32), Hub = Disc.Solid(19, 20, 23);
    private static readonly Pen Rim = Disc.Line(Disc.Solid(46, 49, 56), .008); private static readonly Rect Whole = new(-Disc.Reach, -Disc.Reach, 2 * Disc.Reach, 2 * Disc.Reach);
    private readonly Disc[] _disc; private LightSetup _s = new(); private FanRow _row = new();
    public LightSetup Setup { get => _s; set { if (_s.Effect != value.Effect) Again(); _s = value; InvalidateVisual(); } }
    public FanRow Row { get => _row; set { _row = value; InvalidateVisual(); } }
    private FanSpot[] _spots = LightArt.Home; public FanSpot[] Spots { get => _spots; set { _spots = value; InvalidateVisual(); } }
    /// <summary>Espaço à esquerda, do nome e do botão.</summary>
    public double Clear { get; init; } = 320;
    /// <summary>Espaço à direita, dos controles.</summary>
    public double Side { get => _side; set { if (_side == value) return; _side = value; InvalidateVisual(); } }
    private double _side;
    /// <summary>A música de agora, para o efeito que a segue. Nulo mostra a de exemplo.</summary>
    public Func<SoundFrame?>? Sound { get; set; }
    public event Action<Color>? Lit;
    public Stage(int fps = 30, int size = 300) : base(fps) { _disc = [.. Enumerable.Range(0, 2 * LightArt.MostSeats).Select(_ => new Disc(size))]; AutomationProperties.SetName(this, "Ventoinhas desenhadas com o efeito escolhido"); ClipToBounds = true; }

    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 80 || h < 80) return;
        var t = T;
        d.PushClip(new RectangleGeometry(new(0, 0, w, h), 10, 10)); d.DrawRectangle(Night, null, new(0, 0, w, h));
        if (LightArt.Is(_s.Effect)) { Scene(d, w, h); d.Pop(); return; }
        var n = Math.Clamp(_row.Fans, 1, LightArt.MostSeats); const double Half = 1.07, Gap = .1; double room = w - Clear - Side - 32, r = Math.Min(h * .28 / Half, room / (n * 2 * Half + (n - 1) * Gap)), step = r * (2 * Half + Gap), x0 = Clear + (room - (n - 1) * step) / 2, y = h / 2;
        // A luz sai de uma ventoinha e entra na seguinte. O resto da fila é o que a placa acha que existe
        var strand = Math.Max(n, (_s.Lights is > 0 and var k ? k : LedBoard.MostLights) / (double)_row.Leds); var led = Enumerable.Range(0, n).Select(i => LightPreview.Frame(_s, T, _row.Leds, null, i, strand)).ToArray();
        for (var i = 0; i < n; i++) Disc.Glow(d, Disc.Mean(led[i]), new(x0 + i * step, y), r * 2.1, r * 1.9, .55);
        for (var i = 0; i < n; i++) Fan(d, i, led[i], r, new(x0 + i * step, y));
        d.Pop(); Tell(led);
    }
    private void Tell((byte R, byte G, byte B)[][] led)
    {
        var all = Disc.Mean([.. led.Select(Disc.Mean)]); Lit?.Invoke(Color.FromRgb(all.R, all.G, all.B));
    }
    private void Fan(DrawingContext d, int i, (byte R, byte G, byte B)[] led, double r, Point at)
    {
        const double Half = 1.07; d.PushTransform(new MatrixTransform(r, 0, 0, r, at.X, at.Y)); d.DrawRoundedRectangle(Frame, Rim, new(-Half, -Half, 2 * Half, 2 * Half), .17, .17);
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) }) d.DrawEllipse(Well, Rim, new(sx * .93, sy * .93), .05, .05);
        d.DrawEllipse(Well, Rim, new(), 1, 1); d.DrawEllipse(Blade, null, new(), .97, .97); d.DrawEllipse(Hub, null, new(), .225, .225);
        d.PushClip(new RectangleGeometry(new(-Half, -Half, 2 * Half, 2 * Half), .17, .17)); d.DrawImage(_disc[i].Show(led).Image, Whole); d.Pop();
        d.Pop();
    }
    /// <summary>Um desenho do Lastro: cada ventoinha no lugar que ela tem no PC, para a cena fazer sentido.</summary>
    private void Scene(DrawingContext d, double w, double h)
    {
        var fans = _spots; double left = fans.Min(f => f.X) - 1.07, right = fans.Max(f => f.X) + 1.07, top = fans.Min(f => f.Y) - 1.07, low = fans.Max(f => f.Y) + 1.07, room = w - Clear - Side - 28;
        var r = Math.Min((h - 32) / (low - top), room / (right - left)); double x0 = Clear + (room - r * (right - left)) / 2 - left * r, y0 = (h - r * (low - top)) / 2 - top * r; var led = LightArt.Frame(_s, T, fans, _row.Leds, null, Sound?.Invoke());
        Point At(int i) => new(x0 + fans[i].X * r, y0 + fans[i].Y * r);
        for (var i = 0; i < fans.Length; i++) Disc.Glow(d, Disc.Mean(led[i]), At(i), r * 2.2, r * 2, .5);
        for (var i = 0; i < fans.Length; i++) Fan(d, i, led[i], r, At(i));
        Tell(led);
    }
}

/// <summary>Miniatura de um efeito em uma ventoinha só, na cor escolhida.</summary>
internal sealed class MiniFan(LightSetup s) : Moving(15)
{
    private readonly Disc _disc = new(96); private LightSetup _s = s; public LightSetup Setup { get => _s; set { _s = value; InvalidateVisual(); } }
    private static readonly Brush Off = Disc.Solid(24, 25, 29), Hub = Disc.Solid(16, 17, 20);
    protected override void OnRender(DrawingContext d)
    {
        var r = Math.Min(ActualWidth, ActualHeight) / 2; if (r < 8) return; d.PushTransform(new MatrixTransform(r * .84, 0, 0, r * .84, ActualWidth / 2, ActualHeight / 2));
        d.DrawEllipse(Off, null, new(), .97, .97); d.DrawEllipse(Hub, null, new(), .225, .225); d.DrawImage(_disc.Show(LightPreview.Frame(_s, T, 8)).Image, new(-Disc.Reach, -Disc.Reach, 2 * Disc.Reach, 2 * Disc.Reach)); d.Pop();
    }
}
