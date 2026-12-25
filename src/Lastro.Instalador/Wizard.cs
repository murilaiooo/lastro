using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Lastro.Contracts;
using Microsoft.Win32;

namespace Lastro.Instalador;

/// <summary>A janela: boas-vindas, permissões explicadas, andamento e fim. Nada muda no PC antes do botão Instalar.</summary>
internal sealed class Wizard : Window
{
    private static readonly Brush Ink = B(0xF2F4F3), Soft = B(0xB4BDBE), Accent = B(0x8FCC84), Dark = B(0x10201A), Warn = B(0xF0B95A), Bad = B(0xFF9C90), Panel = B(0x0E151B, 0xD8), Line = B(0xFFFFFF, 0x24);
    private readonly Sea _sea = new(); private readonly Grid _page = new() { Margin = new Thickness(56, 60, 56, 40) };
    private readonly string _new = Version(Work.Me); private readonly string? _old = File.Exists(IOPath("Lastro.Service.exe")) ? Version(IOPath("Lastro.Service.exe")) : null;
    private readonly Order _order = new() { Owner = WindowsIdentity.GetCurrent().User!.Value, Fans = true, Driver = true };
    private readonly List<string> _log = [], _notes = []; private readonly bool _shots; private bool _busy; private readonly bool _update;
    // Preso enquanto a janela existir: o arquivo que vai pedir administrador é este mesmo, sem troca
    private readonly FileStream? _held;
    private TextBlock _step = null!, _part = null!; private Rectangle _bar = null!; private Button _close = null!;

    private static string IOPath(string f) => System.IO.Path.Combine(Work.Installed, f);
    private static string Version(string exe) => (FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "").Split('+')[0];
    private static SolidColorBrush B(int rgb, byte a = 255) { var b = new SolidColorBrush(Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)); b.Freeze(); return b; }
    private static bool Pawn { get { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"); return k is not null; } }

    /// <summary>O idioma escolhido no Lastro. Quem já usava antes de haver escolha continua em português. Na primeira vez, o do Windows.</summary>
    private static string Tongue()
    {
        if (Environment.GetEnvironmentVariable("LASTRO_IDIOMA") is { Length: > 0 } test) return test;
        try
        {
            var f = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lastro", "tela.json");
            if (File.Exists(f)) return System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"Language\"\\s*:\\s*\"(\\w*)\"") is { Success: true } m ? m.Groups[1].Value : "pt";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return "";
    }

    public Wizard(bool remove, bool update, string? shots)
    {
        Lang.Follow(Tongue());
        // Ao desinstalar, este arquivo precisa mudar de pasta
        if (!remove) _held = new(Work.Me, FileMode.Open, FileAccess.Read, FileShare.Read);
        _update = update && !remove && _old is not null && Work.HasPackage;
        _shots = shots is not null; _order.Remove = remove;
        (Title, Width, Height, WindowStyle, ResizeMode, Background) = (Lang.Show(remove ? "Desinstalar o Lastro" : "Instalar o Lastro"), 880, 600, WindowStyle.None, ResizeMode.CanMinimize, B(0x0A0D12));
        (FontFamily, FontSize, Foreground, UseLayoutRounding, WindowStartupLocation) = (new FontFamily("Segoe UI Variable Text, Segoe UI"), 14, Ink, true, WindowStartupLocation.CenterScreen);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/lastro.ico"));
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        _close = Glyph("\uE8BB", "Fechar", Close); _close.HorizontalAlignment = HorizontalAlignment.Right; _close.VerticalAlignment = VerticalAlignment.Top;
        var all = new Grid { Children = { _sea, _page, _close } }; Content = all;
        // Notebook com letra ampliada pode ter menos de 600 de altura útil: a janela inteira diminui junto, sem cortar botão
        var fit = Fit(_shots && Environment.GetEnvironmentVariable("LASTRO_TELA_ENSAIO") is { } z ? Size.Parse(z) : SystemParameters.WorkArea.Size);
        if (fit < 1) (all.LayoutTransform, Width, Height) = (new ScaleTransform(fit, fit), 880 * fit, 600 * fit);
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Closed += (_, _) => _held?.Dispose(); Closing += (_, e) => { if (_busy) e.Cancel = true; };
        SourceInitialized += (_, _) => { var round = 2; _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4); };
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Lastro")) if (k is not null && _old is not null) _order.Fans = k.GetValue("ControleVentoinhas") is 1;
        if (_shots) { (WindowStartupLocation, Left, Top, ShowInTaskbar) = (WindowStartupLocation.Manual, -9000, 0, false); Loaded += async (_, _) => await Shoot(shots!); }
        if (_update) { _order.Driver = false; Loaded += (_, _) => Run(); Working(); } else if (remove) Goodbye(); else Welcome();
    }

    private static double Fit(Size area) => Math.Max(.5, Math.Min(1, Math.Min((area.Width - 16) / 880, (area.Height - 16) / 600)));

    // Páginas -----------------------------------------------------------------------------------------
    private void Welcome()
    {
        _sea.Level = .34; _sea.Rush = 1;
        var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64; var old = Environment.OSVersion.Version.Build < 17763;
        var no = arm ? "Este PC tem processador ARM, e o Lastro ainda não funciona nele." : old ? "O Lastro precisa do Windows 10 versão 1809 ou mais novo." : !Work.HasPackage ? "Este arquivo só desinstala. Baixe o instalador completo na página do Lastro." : null;
        var go = Primary(_old is null || _shots ? "Começar" : _old == _new ? "Reparar" : "Atualizar", Permissions); go.IsEnabled = no is null || _shots;
        var foot = Row(go); if (_old is not null && !_shots) foot.Children.Add(Quiet("Desinstalar", () => { _order.Remove = true; Goodbye(); }));
        Show(Stack(Mark(), Text("Lastro", 58, Ink, 18, bold: true), Text("Temperaturas, ventoinhas, luzes, internet e atualizações do seu PC, num lugar só.", 19, Soft, 4),
            Text(no ?? (_old is null || _shots ? "Ele descobre sozinho as peças que você tem. Tudo fica guardado só neste PC, sem conta e sem anúncio." : _old == _new ? $"A versão {_new} já está aqui. Reparar repõe os programas e mantém o histórico." : $"Da {_old} para a {_new}. Histórico e ajustes continuam."), 14.5, no is null || _shots ? Ink : Warn, 22)), foot, go);
    }

    private void Permissions()
    {
        _sea.Level = -.04;
        var rows = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        void Add(string glyph, string title, string note, UIElement right) => rows.Children.Add(Item(glyph, title, note, right));
        TextBlock Need(string word = "Necessário") { var t = Text(word, 12.5, Soft); t.VerticalAlignment = VerticalAlignment.Center; return t; }
        Add("\uE823", "Funcionar em segundo plano", "Um serviço do Windows grava o histórico, mesmo com a janela fechada.", Need());
        Add("\uE7EF", "Ler as peças como administrador", "Várias temperaturas só respondem assim. Uma parte pequena e separada faz isso.", Need());
        Add("\uE7E8", "Abrir junto com o Windows", "Um ícone perto do relógio. Dá para desligar no Windows, em Aplicativos de inicialização.", Need("Pode desligar"));
        if (!Pawn || _shots) Add("\uE9CA", "Ler a temperatura do processador", "Baixa e instala o PawnIO, um driver gratuito de outro autor, do endereço oficial dele. Instalar é aceitar a licença dele.", Switch("Instalar o driver PawnIO", _order.Driver, v => _order.Driver = v));
        else _order.Driver = false;
        Add("\uE9F5", "Poder cuidar das ventoinhas", "Só em peças já conferidas, e nada muda até você escolher um modo. Em notebook, quase sempre o fabricante não deixa.", Switch("Permitir o controle das ventoinhas", _order.Fans, v => _order.Fans = v));
        var go = Primary("Instalar", Run); var shield = new TextBlock { Text = "\uEA18", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Margin = new Thickness(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        go.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { shield, new TextBlock { Text = Lang.Show("Instalar") } } }; AutomationProperties.SetName(go, Lang.Show("Instalar"));
        var note = Text("O Windows vai perguntar uma vez se você permite. Responda Sim.", 13.5, Ink); note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new Thickness(16, 0, 0, 0);
        Show(Stack(Text("O que o Lastro precisa", 30, Ink, 0, bold: true), Text("Suas medidas nunca saem deste PC. Você pode desinstalar quando quiser.", 14.5, Soft, 2), rows), Row(go, Quiet("Voltar", Welcome), note), go);
    }

    private void Goodbye()
    {
        _sea.Level = .3;
        var keep = Item("\uE81C", "Apagar também o histórico", "Desligado, as medidas continuam guardadas para quando você instalar de novo.", Switch("Apagar também o histórico", false, v => _order.Erase = v));
        var go = Primary("Desinstalar", Run);
        Show(Stack(Mark(), Text("Desinstalar o Lastro", 36, Ink, 18, bold: true), Text("As ventoinhas voltam para o controle do próprio PC. O driver PawnIO, se houver, continua: outros programas podem usar. Ele tem a linha dele em Aplicativos instalados.", 14.5, Soft, 6), new Border { Child = keep, Margin = new Thickness(0, 20, 0, 0) }), Row(go, Quiet("Cancelar", Close)), go);
    }

    private void Working()
    {
        _sea.Level = .12; _sea.Rush = 2.2;
        _step = Text(_order.Remove ? "Desinstalando" : _update ? $"Atualizando para a {_new}" : "Instalando", 34, Ink, 0, bold: true); _part = Text("Aceite o aviso do Windows para continuar", 16, Ink, 8);
        AutomationProperties.SetLiveSetting(_part, AutomationLiveSetting.Polite);
        _bar = new Rectangle { Fill = Accent, Height = 6, RadiusX = 3, RadiusY = 3, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Grid { Height = 6, Margin = new Thickness(0, 26, 0, 0), Children = { new Rectangle { Fill = Line, RadiusX = 3, RadiusY = 3 }, _bar } };
        var s = Stack(_step, _part, track, Text("Leva cerca de um minuto. Deixe esta janela aberta.", 13, Soft, 14)); s.VerticalAlignment = VerticalAlignment.Top; s.Margin = new Thickness(0, 8, 0, 0); s.Children.Insert(0, Mark()); _step.Margin = new Thickness(0, 18, 0, 0);
        Show(s, null, null);
    }
    private void Step(int n, string text)
    {
        var all = _order.Remove ? 4.0 : 7.0; _part.Text = Lang.Show(text); _sea.Level = .12 + .33 * n / all;
        _bar.BeginAnimation(WidthProperty, new DoubleAnimation(768 * Math.Min(1, n / all), TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 700 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private async void Run()
    {
        Working(); _busy = true; _close.Visibility = Visibility.Hidden; _log.Clear(); _notes.Clear(); try { File.Delete(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lastro-instalador.txt")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } string? wrong = null;
        var code = await Task.Run(() => { try { return Ask.Go(_order, l => Dispatcher.Invoke(() => Hear(l, ref wrong))); } catch (Exception e) { Dispatcher.Invoke(() => wrong ??= e.Message); return 1; } });
        _busy = false; _close.Visibility = Visibility.Visible;
        if (code == 0) Done(); else if (code == -1) Failed("Você não aceitou o aviso do Windows", "Sem ele não dá para continuar. Nada mudou neste PC."); else Failed(_order.Remove ? "A desinstalação não terminou" : "A instalação não terminou", wrong ?? "Motivo desconhecido.");
    }
    private void Hear(string l, ref string? wrong)
    {
        // O mesmo diário do modo silencioso: sobra na pasta temporária da pessoa, para contar o que houve
        try { File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lastro-instalador.txt"), l + Environment.NewLine); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _log.Add(l); var p = l.Split(['|'], 3);
        if (p[0] == "@passo" && p.Length == 3 && int.TryParse(p[1], out var n)) Step(n, p[2]);
        else if (p[0] == "@aviso") { var t = l.Substring(7); _notes.Add(t); _part.Text = Lang.Show(t); }
        else if (p[0] == "@erro") wrong ??= l.Substring(6);
    }

    private void Done()
    {
        _sea.Level = _order.Remove ? .12 : .4; _sea.Rush = 1; if (!_shots) Redraw();
        var notes = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; foreach (var x in _notes.Take(3)) notes.Children.Add(Text(x, 14, _order.Remove ? Soft : Warn, 6));
        if (_order.Remove) { var bye = Primary("Fechar", Close); Show(Stack(Mark(), Text("O Lastro saiu deste PC", 36, Ink, 18, bold: true), Text("Obrigado por testar. Se algo não funcionou, conte na página do projeto para ser arrumado.", 15, Soft, 6), notes), Row(bye), bye); return; }
        if (_update && _notes.Count == 0) { Open(); Close(); return; }
        var go = Primary("Abrir o Lastro", () => { Open(); Close(); });
        Show(Stack(Mark(), Text("Tudo pronto", 44, Ink, 18, bold: true), Text("O Lastro já está medindo este PC. Os gráficos começam vazios e vão se enchendo com o tempo.", 17, Soft, 4), notes), Row(go, Quiet("Fechar", Close)), go);
    }
    /// <summary>Pede ao Windows para reler os ícones do Lastro: ele guarda a imagem antiga pelo caminho do arquivo.</summary>
    private static void Redraw()
    {
        foreach (var f in new[] { System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lastro", "Lastro.exe"), System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lastro", "Lastro.Agent.exe"), System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Lastro.lnk") }) SHChangeNotify(0x2000, 0x1005, f, IntPtr.Zero);
        SHChangeNotify(0x08000000, 0x1000, null, IntPtr.Zero);
    }
    [System.Runtime.InteropServices.DllImport("shell32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern void SHChangeNotify(int what, uint how, string? item, IntPtr other);

    private void Failed(string title, string why)
    {
        _sea.Level = -.02; _sea.Rush = .6;
        var go = Primary("Tentar de novo", () => { if (_update) Run(); else if (_order.Remove) Goodbye(); else Permissions(); });
        var all = Stack(Mark(), Text(title, 34, Ink, 18, bold: true), Text(why, 16, Warn, 8)); foreach (var n in _notes.Skip(Math.Max(0, _notes.Count - 3))) all.Children.Add(Text(n, 14, Soft, 8));
        all.Children.Add(Text("Se acontecer de novo, copie os detalhes e conte na página do Lastro no GitHub. Nada é enviado sozinho.", 14, Soft, 14));
        Button copy = null!; copy = Quiet("Copiar detalhes", () => { try { Clipboard.SetText(string.Join(Environment.NewLine, _log.Prepend($"Lastro {_new}, Windows {Environment.OSVersion.Version}"))); copy.Content = Lang.Show("Copiado"); } catch (COMException) { copy.Content = Lang.Show("Não deu, tente de novo"); } });
        Show(all, Row(go, copy, Quiet(_update ? "Voltar ao Lastro" : "Fechar", () => { if (_update) Open(); Close(); })), go);
    }
    private static void Open()
    {
        // Pelo Explorer: mesmo que alguém tenha aberto o instalador como administrador, o Lastro abre como conta normal
        try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{IOPath("Lastro.exe")}\"") { UseShellExecute = false })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { /* o atalho está no Menu Iniciar */ }
    }

    // Peças ---------------------------------------------------------------------------------------------
    private void Show(FrameworkElement body, FrameworkElement? foot, Button? first)
    {
        var g = new Grid(); g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.Children.Add(body);
        if (foot is not null) { Grid.SetRow(foot, 1); g.Children.Add(foot); }
        _page.Children.Clear(); _page.Children.Add(g);
        if (SystemParameters.ClientAreaAnimation)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var move = new TranslateTransform(); g.RenderTransform = move;
            g.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease }); move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        }
        if (first is not null) Dispatcher.BeginInvoke(new Action(() => first.Focus()), System.Windows.Threading.DispatcherPriority.Input);
    }
    private static StackPanel Stack(params UIElement[] all) { var s = new StackPanel(); foreach (var x in all) s.Children.Add(x); return s; }
    private static StackPanel Row(params UIElement[] all) { var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) }; foreach (var x in all) s.Children.Add(x); return s; }
    private static TextBlock Text(string s, double size, Brush ink, double top = 0, bool bold = false) =>
        new() { Text = Lang.Show(s), FontSize = size, Foreground = ink, Margin = new Thickness(0, top, 0, 0), TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = new FontFamily(size >= 28 ? "Segoe UI Variable Display, Segoe UI" : "Segoe UI Variable Text, Segoe UI"), MaxWidth = 768, HorizontalAlignment = HorizontalAlignment.Left };
    private static UIElement Mark() => new Emblem(64) { HorizontalAlignment = HorizontalAlignment.Left };
    private static UIElement Item(string glyph, string title, string note, UIElement right)
    {
        var g = new DockPanel(); var i = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = Accent, Width = 38, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(i, Dock.Left); DockPanel.SetDock(right, Dock.Right); if (right is FrameworkElement f) f.Margin = new Thickness(18, 0, 0, 0);
        g.Children.Add(i); g.Children.Add(right); g.Children.Add(Stack(Text(title, 14.5, Ink, bold: true), Text(note, 12.5, Soft, 1)));
        return new Border { Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 9, 16, 10), Margin = new Thickness(0, 0, 0, 7), Child = g };
    }
    private static Button Primary(string s, Action go) => Make<Button>(s, Accent, Dark, B(0xA6DD9C), new Thickness(26, 11, 26, 12), go);
    private static Button Quiet(string s, Action go) { var b = Make<Button>(s, B(0xFFFFFF, 0x14), Ink, B(0xFFFFFF, 0x28), new Thickness(20, 11, 20, 12), go); b.Margin = new Thickness(10, 0, 0, 0); return b; }
    private static Button Glyph(string s, string name, Action go) { var b = Make<Button>(s, Brushes.Transparent, Soft, B(0xFFFFFF, 0x22), new Thickness(18, 13, 18, 13), go); (b.FontFamily, b.FontSize) = (new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), 11); b.IsTabStop = false; AutomationProperties.SetName(b, Lang.Show(name)); return b; }
    private static T Make<T>(string s, Brush back, Brush ink, Brush over, Thickness pad, Action go) where T : ButtonBase, new()
    {
        var box = new FrameworkElementFactory(typeof(Border), "Box"); box.SetValue(Border.CornerRadiusProperty, new CornerRadius(9)); box.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty)); box.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty)); box.SetValue(Border.BorderThicknessProperty, new Thickness(2)); box.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center); c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); box.AppendChild(c);
        var t = new ControlTemplate(typeof(T)) { VisualTree = box };
        Trigger On(DependencyProperty p, object v, DependencyProperty set, object to, string? target = "Box") { var x = new Trigger { Property = p, Value = v }; x.Setters.Add(target is null ? new Setter(set, to) : new Setter(set, to, target)); return x; }
        t.Triggers.Add(On(IsMouseOverProperty, true, Border.BackgroundProperty, over)); t.Triggers.Add(On(ButtonBase.IsPressedProperty, true, OpacityProperty, .8)); t.Triggers.Add(On(IsKeyboardFocusedProperty, true, Border.BorderBrushProperty, Brushes.White)); t.Triggers.Add(On(IsEnabledProperty, false, OpacityProperty, .4));
        var b = new T { Content = Lang.Show(s), Background = back, Foreground = ink, Padding = pad, FontSize = 15, FontWeight = FontWeights.SemiBold, Template = t, Cursor = Cursors.Hand, FocusVisualStyle = null };
        b.Click += (_, _) => go(); return b;
    }
    private static UIElement Switch(string name, bool on, Action<bool> set)
    {
        var knob = new Ellipse { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 0, 0, 0), RenderTransform = new TranslateTransform() }; var pill = new Border { Width = 44, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = knob };
        var word = Text("", 12.5, Soft); (word.VerticalAlignment, word.Width, word.TextAlignment, word.Margin) = (VerticalAlignment.Center, 64, TextAlignment.Right, new Thickness(0, 0, 10, 0));
        ToggleButton b = null!; b = Make<ToggleButton>("", Brushes.Transparent, Ink, B(0xFFFFFF, 0x10), new Thickness(4), () => Draw(true)); b.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { word, pill } };
        void Draw(bool move)
        {
            var v = b.IsChecked == true; set(v); word.Text = Lang.Show(v ? "Sim" : "Não"); pill.Background = v ? Accent : Brushes.Transparent; pill.BorderBrush = v ? Accent : Soft; knob.Fill = v ? Dark : Soft;
            ((TranslateTransform)knob.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(v ? 20 : 0, TimeSpan.FromMilliseconds(move && SystemParameters.ClientAreaAnimation ? 170 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        b.IsChecked = on; b.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetName(b, Lang.Show(name)); Draw(false); return b;
    }

    // Retratos para a página do projeto e para conferir o desenho. Não instala nada ------------------------
    private async Task Shoot(string dir)
    {
        Directory.CreateDirectory(dir); var n = 0;
        async Task Film(string name, int ms)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < end) { Save(System.IO.Path.Combine(dir, $"{n++:000}.png"), 1); await Task.Delay(90); }
            Save(System.IO.Path.Combine(dir, name + ".png"), 2);
        }
        _order.Remove = false; await Task.Delay(400); Welcome(); await Film("1-inicio", 2200);
        Permissions(); await Film("2-permissoes", 2600);
        if (Find<ToggleButton>(_page).LastOrDefault() is { } t) { t.IsChecked = false; t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Film("2-escolha", 900); t.IsChecked = true; t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Film("2-permissoes", 700); }
        Working(); foreach (var (i, s) in new[] { (1, "Copiando e conferindo os arquivos"), (3, "Colocando os programas no lugar"), (4, "Criando o serviço que grava o histórico"), (5, "Instalando o driver PawnIO, do endereço oficial dele"), (6, "Abrindo o Lastro e conferindo") }) { Step(i, s); await Film("3-andamento", 800); }
        Done(); await Film("4-pronto", 2400);
        Failed("A instalação não terminou", "O gravador saiu logo depois de abrir."); await Task.Delay(1500); Save(System.IO.Path.Combine(dir, "5-falha.png"), 2);
        _order.Remove = true; Goodbye(); await Task.Delay(1500); Save(System.IO.Path.Combine(dir, "6-desinstalar.png"), 2);
        Close();
    }
    private static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var x in Find<T>(c)) yield return x; } }
    private void Save(string file, double scale)
    {
        var v = (FrameworkElement)Content; var b = new RenderTargetBitmap((int)(v.ActualWidth * scale), (int)(v.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); b.Render(v);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(file); p.Save(f);
    }
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
}
