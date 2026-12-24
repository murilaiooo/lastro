using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Lastro.App;

/// <summary>
/// Grava cada tela em uso, para a página do projeto: um ponteiro anda, passa pelos gráficos e escolhe coisas. Só com --captura e --roteiro.
/// Passar por cima de um gráfico usa o ponteiro de verdade, então isso só acontece nas máquinas do GitHub.
/// </summary>
internal static class Film
{
    /// <param name="Steps">clica:texto, aba:texto, linha:n, passa (o maior gráfico), rola:pontos, espera:ms.</param>
    private sealed record Scene(string File, string Page, string Steps, string? Tab = null, bool Full = false, bool Deep = false);
    private static readonly Scene[] All =
    [
        new("inicio", "Visão geral", "espera:1200;passa;clica:Silencioso;espera:1800"),
        new("ventoinhas-modos", "Ventoinhas", "espera:800;clica:Silencioso;espera:1500;clica:Refrigerado;espera:1500;rola:300;espera:700"),
        new("temperaturas-simples", "Temperaturas", "espera:800;passa;rola:260;espera:900"),
        new("simples-pecas", "Peças", "espera:900;rola:320;espera:1000;rola:320;espera:900"),
        new("simples-drivers", "Drivers", "espera:800;clica:Procurar;espera:1800;rola:240;espera:900"),
        new("internet-simples", "Rede", "espera:900;passa;rola:240;espera:900"),
        new("simples-programas", "Aplicativos", "espera:900;rola:260;espera:1000;rola:-260;espera:500"),
        new("simples-atualizar", "Atualizar programas", "espera:700;clica:Procurar;espera:1800;rola:160;espera:700"),
        new("simples-regras", "Energia por programa", "espera:900;rola:220;espera:900;rola:-220;espera:500"),
        new("simples-bloquear", "Bloquear internet", "espera:900;rola:220;espera:900;rola:-220;espera:500"),
        new("simples-historico", "Relatórios", "espera:900;passa;rola:260;espera:900"),
        new("simples-configuracoes", "Configurações", "espera:900;rola:260;espera:900;rola:260;espera:900"),
        new("luzes", "Luzes", "espera:2600;clica:Aurora;espera:2600;clica:Eclipse;espera:2600"),
        new("luzes-avancado", "Luzes", "espera:900;rola:240;espera:1400;rola:240;espera:1200", "Avançado"),
        new("simples-luzes-lugares", "Luzes", "espera:1600;rola:160;espera:1200;rola:-160;espera:900", "Minhas ventoinhas"),
        new("painel", "Visão geral", "espera:900;passa;rola:300;espera:900", Full: true),
        new("ventoinhas-comando", "Ventoinhas", "espera:900;passa;rola:260;espera:900", Full: true),
        new("ventoinhas-perfis", "Ventoinhas", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Perfis", true),
        new("ventoinhas-calibracao", "Ventoinhas", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Configurar", true),
        new("temperaturas", "Temperaturas", "espera:900;passa;rola:240;espera:900", Full: true),
        new("temperaturas-alertas", "Temperaturas", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Alertas", true),
        new("hardware", "Hardware", "espera:900;passa;rola:240;espera:900", Full: true),
        new("hardware-processador", "Hardware", "espera:900;passa;rola:240;espera:900", "Processador", true),
        new("hardware-video", "Hardware", "espera:900;passa;rola:240;espera:900", "Placa de vídeo", true),
        new("hardware-memoria", "Hardware", "espera:900;passa;rola:240;espera:900", "Memória", true),
        new("hardware-discos", "Hardware", "espera:900;passa;rola:240;espera:900", "Discos", true),
        new("energia", "Energia", "espera:900;passa;rola:240;espera:900", Full: true),
        new("armazenamento", "Armazenamento", "espera:900;passa;rola:240;espera:900", Full: true),
        new("rede", "Rede", "espera:900;passa;linha:1;espera:1400", Full: true),
        new("rede-destinos", "Rede", "espera:900;linha:0;espera:1200;linha:2;espera:1200", "Destinos", true),
        new("aplicativos", "Aplicativos", "espera:900;linha:0;espera:1200;linha:2;espera:1200", Full: true),
        new("atividade", "Atividade", "espera:900;passa;rola:240;espera:900", Full: true),
        new("sessoes", "Sessões", "espera:900;linha:0;espera:1200;linha:2;espera:1200", Full: true),
        new("jogos", "Jogos", "espera:900;linha:0;espera:1200;linha:1;espera:1200", Full: true),
        new("jogos-comparar", "Jogos", "espera:900;linha:0;espera:1200;linha:1;espera:1200", "Medições", true),
        new("saude", "Saúde do sistema", "espera:900;linha:0;espera:1200;linha:2;espera:1200", "Todos os eventos", true),
        new("relatorios", "Relatórios", "espera:900;passa;rola:240;espera:900", Full: true),
        new("config-geral", "Configurações", "espera:900;rola:200;espera:900;rola:-200;espera:500", Full: true),
        new("config-energia", "Configurações", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Energia e custo", true),
        new("config-gravacao", "Configurações", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Gravação", true),
        new("config-avisos", "Configurações", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Avisos", true),
        new("config-dados", "Configurações", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Dados e cópias", true),
        new("config-sobre", "Configurações", "espera:900;rola:200;espera:900;rola:-200;espera:500", "Sobre", true),
    ];

    public static readonly bool Cloud = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
    private const int Every = 100;
    private static Point? _at; private static double _press;
    /// <summary>O ponteiro por cima do retrato, com um anel quando clica.</summary>
    public static void Draw(DrawingContext d)
    {
        if (_at is not { } p) return;
        if (_press > 0) d.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(230 * _press), 255, 255, 255)), 3), p, 8 + 22 * (1 - _press), 8 + 22 * (1 - _press));
        d.PushTransform(new TranslateTransform(p.X, p.Y)); d.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.2), Geometry.Parse("M0,0 L0,19 L4.6,14.8 L7.8,22 L11,20.6 L7.9,13.6 L14,13.4 Z")); d.Pop();
    }

    public static async Task Run(MainWindow w, FrameworkElement root, Func<string, Task> picture, string dir, string[]? only)
    {
        var missing = new List<string>();
        foreach (var s in All.Where(s => s.Full == Mode.Full && (only is null || only.Contains(s.File))))
        {
            w.Go(s.Page, null, s.Deep); await Task.Delay(2500); if (s.Tab is { } tab) { w.Shown!.Tab(tab); await Task.Delay(2500); }
            var to = Path.Combine(dir, s.File); Directory.CreateDirectory(to);
            var on = true; _at = new(root.ActualWidth * .62, root.ActualHeight * .7);
            async Task Roll()
            {
                var begin = Environment.TickCount64; var n = 0;
                while (on) { await picture(Path.Combine(to, $"{n++:000}.png")); _press = Math.Max(0, _press - .3); await Task.Delay((int)Math.Max(15, begin + (long)n * Every - Environment.TickCount64)); }
                File.WriteAllText(Path.Combine(to, "ms.txt"), ((Environment.TickCount64 - begin) / Math.Max(1, n)).ToString());
            }
            var roll = Roll();
            foreach (var step in s.Steps.Split(';'))
                try { if (!await Do(w, root, step)) missing.Add($"{s.File}: {step}"); }
                catch (Exception e) when (e is InvalidOperationException or ElementNotEnabledException) { missing.Add($"{s.File}: {step}, {e.Message}"); }
            on = false; await roll; _at = null;
        }
        File.WriteAllLines(Path.Combine(dir, "faltou.txt"), missing);
    }

    private static async Task<bool> Do(MainWindow w, FrameworkElement root, string step)
    {
        var (what, arg) = step.Split(':', 2) is [var a, var b] ? (a, b) : (step, "");
        switch (what)
        {
            case "espera": await Task.Delay(int.Parse(arg)); return true;
            case "rola":
                if (Seen<ScrollViewer>(root).Where(v => v.ScrollableHeight > 1).MaxBy(v => v.ActualHeight * v.ActualWidth) is not { } view) return true; // cabe inteira: não há o que rolar
                double from = view.VerticalOffset, by = double.Parse(arg);
                for (var i = 1; i <= 16; i++) { var t = i / 16.0; view.ScrollToVerticalOffset(from + by * t * t * (3 - 2 * t)); await Task.Delay(45); }
                return true;
            case "linha":
                if (Seen<DataGrid>(root).FirstOrDefault(g => g.HasItems) is not { } grid) return false;
                var row = Math.Min(int.Parse(arg), grid.Items.Count - 1); grid.UpdateLayout();
                if (grid.ItemContainerGenerator.ContainerFromIndex(row) is FrameworkElement line) await Walk(line, root, .3);
                _press = 1; grid.SelectedIndex = row; return true;
            case "passa":
                if (Seen<FrameworkElement>(root).Where(e => e is Spark or TimeChart or Heat or Lanes && e.ActualHeight > 40).MaxBy(e => e.ActualWidth * e.ActualHeight) is not { } chart) return false;
                await Walk(chart, root, .2); for (var i = 0; i <= 22; i++) { Put(chart, root, .2 + .6 * i / 22); await Task.Delay(70); }
                return true;
            case "clica":
                if (Seen<ButtonBase>(root).FirstOrDefault(x => x.IsEnabled && Name(x).StartsWith(arg, StringComparison.CurrentCultureIgnoreCase)) is not { } go) return false;
                go.BringIntoView(); await Task.Delay(250); await Walk(go, root, .5); _press = 1; await Task.Delay(120);
                if (go is RadioButton r) r.IsChecked = true;
                else if (UIElementAutomationPeer.CreatePeerForElement(go) is { } peer) { if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider i) i.Invoke(); else (peer.GetPattern(PatternInterface.Toggle) as IToggleProvider)?.Toggle(); }
                return true;
            default: return false;
        }
    }
    private static string Name(ButtonBase b) => AutomationProperties.GetName(b) is { Length: > 0 } n ? n : b.Content as string ?? Seen<TextBlock>(b).FirstOrDefault()?.Text ?? "";
    private static async Task Walk(FrameworkElement to, FrameworkElement root, double part)
    {
        var from = _at ?? new(); var end = to.TranslatePoint(new(to.ActualWidth * part, to.ActualHeight / 2), root);
        for (var i = 1; i <= 12; i++) { var t = i / 12.0; t = t * t * (3 - 2 * t); _at = new(from.X + (end.X - from.X) * t, from.Y + (end.Y - from.Y) * t); await Task.Delay(45); }
    }
    private static void Put(FrameworkElement chart, FrameworkElement root, double part)
    {
        var p = new Point(chart.ActualWidth * part, chart.ActualHeight / 2); _at = chart.TranslatePoint(p, root);
        if (chart is Spark s) s.Peek(part);
        else if (Cloud) { var on = chart.PointToScreen(p); SetCursorPos((int)on.X, (int)on.Y); }
    }
    private static IEnumerable<T> Seen<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i); if (c is UIElement { IsVisible: false }) continue;
            if (c is T t) yield return t;
            foreach (var x in Seen<T>(c)) yield return x;
        }
    }
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
}
