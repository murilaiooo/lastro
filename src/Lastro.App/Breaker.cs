using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>
/// Tenta quebrar o aplicativo: abre cada tela, aperta cada botão, escreve absurdos nos campos e clica sem parar. Só age no Windows descartável, que some ao fechar.
/// LASTRO_QUEBRAR = pasta|parte. Partes: telas (só abre cada uma), botoes, macaco, folga (memória).
/// </summary>
internal static class Breaker
{
    private static readonly string[]? Ask = Environment.UserName == "WDAGUtilityAccount" ? Environment.GetEnvironmentVariable("LASTRO_QUEBRAR")?.Split('|') : null;
    public static bool On => Ask is { Length: 2 };
    private static readonly Lock Gate = new();
    private static volatile string _doing = "abrindo"; private static int _errors, _presses; private static bool _over;
    private static readonly Dictionary<string, int> Stalls = [];
    private static readonly string[] Leave = ["Fechar", "Minimizar", "Maximizar", "Reiniciar", "Desligar", "Suspender", "Encerrar"];

    private static void Say(string file, string t) { lock (Gate) File.AppendAllText(Path.Combine(Ask![0], $"{Ask[1]}-{file}.txt"), t + "\n", new UTF8Encoding(false)); }
    public static void Failed(Exception e, string kind = "erro") { Interlocked.Increment(ref _errors); Say("erros", $"### {kind} | {_doing}\n{e}\n"); }

    public static async void Run(MainWindow w)
    {
        try
        {
            Directory.CreateDirectory(Ask![0]); TaskScheduler.UnobservedTaskException += (_, e) => Failed(e.Exception, "silencioso"); Watch(w.Dispatcher); Dialogs();
            await Task.Delay(2500);
            switch (Ask[1])
            {
                case "telas": foreach (var full in new[] { false, true }) { w.SetFull(full); foreach (var (p, deep) in Pages()) if (!full || !deep) await Open(w, p, deep, 120); } break;
                case "botoes": await Looks(w); foreach (var full in new[] { false, true }) foreach (var (p, deep) in Pages()) if (!full || !deep) { w.SetFull(full); await Press(w, p, deep); } break;
                case "macaco": await Monkey(w, TimeSpan.FromMinutes(3)); break;
                case "folga": await Leak(w); break;
            }
        }
        catch (Exception e) { Failed(e, "o robô parou"); }
        Flush(); await Task.Delay(500);
        foreach (var (what, ms) in Stalls.OrderByDescending(x => x.Value).Take(40)) Say("travadas", $"{ms} ms | {what}");
        Say("fim", $"apertos {_presses}, erros {_errors}, travadas acima de 200 ms {Stalls.Count}, a maior {Stalls.Values.DefaultIfEmpty().Max()} ms"); _over = true; Environment.Exit(_errors > 0 ? 1 : 0);
    }

    private static IEnumerable<(string, bool)> Pages() => MainWindow.PageNames.Append(SetupHome.Name_).SelectMany(p => new[] { (p, false), (p, true) });
    private static async Task Calm(MainWindow w, int ms) { await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); await Task.Delay(ms); }
    private static async Task Open(MainWindow w, string page, bool deep, int ms) { _doing = $"abrir {page}{(deep ? " (completa)" : "")}"; w.Go(page, null, deep); await Calm(w, ms); }
    private static void Flush() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

    /// <summary>Todas as telas em cada idioma, tema e tamanho.</summary>
    private static async Task Looks(MainWindow w)
    {
        foreach (var lang in new[] { "en", "pt" })
            foreach (var dark in new[] { false, true })
            {
                _doing = $"idioma {lang}, tema {(dark ? "escuro" : "claro")}"; UserPrefs.Save(UserPrefs.Now with { Language = lang, Theme = dark ? "escuro" : "claro" }); Speech.Follow(); w.Retheme();
                foreach (var (x, y) in new[] { (750, 500), (1366, 700), (1900, 980) }) { (w.Width, w.Height) = (x, y); foreach (var (p, deep) in Pages()) await Open(w, p, deep, 40); }
            }
        (w.Width, w.Height) = (1200, 800);
    }

    // Elementos ---------------------------------------------------------------------------------
    private static IEnumerable<DependencyObject> All(DependencyObject o)
    {
        yield return o; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (var x in All(VisualTreeHelper.GetChild(o, i))) yield return x;
    }
    private static Visual[] Floating(MainWindow w) => [.. PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).Where(r => r is not null && r != w && r is UIElement { IsVisible: true })];
    private static string Name(FrameworkElement e)
    {
        var n = System.Windows.Automation.AutomationProperties.GetName(e); if (n.Length > 0) return $"{e.GetType().Name} {n}";
        return $"{e.GetType().Name} {(e is ContentControl { Content: { } c } ? c is string s ? s : string.Join(' ', c is DependencyObject d ? All(d).OfType<TextBlock>().Select(t => t.Text) : []) : e is MenuItem { Header: { } h } ? h : "")}";
    }
    private static List<FrameworkElement> Things(MainWindow w)
    {
        var roots = Floating(w); IEnumerable<DependencyObject> from = roots.Length > 0 ? roots.SelectMany(All) : w.Shown is { } p ? All(p) : [];
        return [.. from.OfType<FrameworkElement>().Where(e => e is { IsVisible: true, IsEnabled: true } and (ButtonBase or ComboBox or TextBox or Slider or MenuItem) && !Leave.Any(l => Name(e).Contains(Lang.Show(l), StringComparison.OrdinalIgnoreCase) || Name(e).Contains(l, StringComparison.OrdinalIgnoreCase)))];
    }
    private static readonly string[] Junk = ["", "   ", "-1", "0", "999999999999999999999", "1e400", "NaN", "31/02/2026", "<b>&\"'; DROP TABLE x;--", "\\\\?\\C:\\..\\..", "\u202e\U0001F600ação\0", new string('W', 5000)];

    private static async Task Do(MainWindow w, FrameworkElement e)
    {
        _presses++;
        switch (e)
        {
            case TextBox t:
                foreach (var j in Junk) { t.Text = j; Key(t, System.Windows.Input.Key.Enter); t.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, t, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); await Calm(w, 30); if (!t.IsVisible) break; }
                if (t.IsVisible) t.Text = ""; break;
            case ComboBox c: for (var i = 0; i < Math.Min(c.Items.Count, 12); i++) { c.SelectedIndex = i; await Calm(w, 60); } break;
            case Slider s: foreach (var v in new[] { s.Minimum, s.Maximum, (s.Minimum + s.Maximum) / 2 }) { s.Value = v; await Calm(w, 60); } break;
            case MenuItem m: m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Calm(w, 80); break;
            case ToggleButton b and not RadioButton: b.IsChecked = b.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Calm(w, 120); break;
            case RadioButton r: r.IsChecked = true; r.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Calm(w, 80); break;
            case ButtonBase b: b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Calm(w, 120); break;
        }
    }
    private static void Key(UIElement e, Key k) { if (PresentationSource.FromVisual(e) is { } s) e.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, s, 0, k) { RoutedEvent = Keyboard.KeyDownEvent }); }
    private static void CloseFloating(MainWindow w) { foreach (var r in Floating(w)) if (r is FrameworkElement { Parent: Popup p }) p.IsOpen = false; else if (r is ContextMenu m) m.IsOpen = false; else if (r is Window x) x.Close(); }

    /// <summary>Aperta uma vez cada coisa da tela, inclusive o que só aparece depois de um aperto.</summary>
    private static async Task Press(MainWindow w, string page, bool deep)
    {
        var place = page + (Mode.Full ? " (modo completo)" : deep ? " (completa)" : ""); await Open(w, page, deep, 500); var home = w.Shown; var done = new HashSet<string>(); var until = Stopwatch.StartNew();
        while (done.Count < 220 && until.Elapsed < TimeSpan.FromSeconds(100))
        {
            if (Floating(w).Length == 0 && w.Shown != home) { await Open(w, page, deep, 200); home = w.Shown; }
            var next = Things(w).FirstOrDefault(e => !done.Contains(Name(e)));
            if (next is null) { if (Floating(w).Length == 0) break; CloseFloating(w); await Calm(w, 60); continue; }
            var n = Name(next); done.Add(n); _doing = $"{place} > {n}"; Say("passos", _doing);
            try { await Do(w, next); } catch (Exception e) { Failed(e); }
        }
        CloseFloating(w); Flush(); Say("contagem", $"{place}: {done.Count}");
    }

    /// <summary>Cliques sem esperar, trocando de tela e de tamanho no meio de tudo.</summary>
    private static async Task Monkey(MainWindow w, TimeSpan time)
    {
        var seed = Environment.TickCount; Say("semente", seed.ToString()); var r = new Random(seed); var pages = Pages().ToArray(); var clock = Stopwatch.StartNew();
        while (clock.Elapsed < time)
        {
            var d = r.Next(100);
            try
            {
                if (d < 12) { var (p, deep) = pages[r.Next(pages.Length)]; _doing = "macaco: " + p; w.Go(p, null, deep); }
                else if (d < 16) (w.Width, w.Height) = (r.Next(300, 2200), r.Next(200, 1300));
                else if (d < 18) w.WindowState = r.Next(3) switch { 0 => WindowState.Minimized, 1 => WindowState.Maximized, _ => WindowState.Normal };
                else if (d < 20) { UserPrefs.Save(UserPrefs.Now with { Language = r.Next(2) == 0 ? "en" : "pt" }); Speech.Follow(); w.Retheme(); }
                else if (d < 22) w.SetFull(r.Next(2) == 0);
                else if (d < 25) CloseFloating(w);
                else { var l = Things(w).Where(e => !Name(e).Contains("CSV") && !Name(e).Contains("Import") && !Name(e).Contains("Export") && !Name(e).Contains("export")).ToList(); /* a caixa de arquivo é do Windows e para tudo; o outro ensaio a aperta */ if (l.Count > 0) { var e = l[r.Next(l.Count)]; _doing = $"macaco: {Name(e)}"; Say("passos", _doing); if (d < 90) _ = Do(w, e); else for (var i = 0; i < 6; i++) _ = Do(w, e); } }
            }
            catch (Exception e) { Failed(e); }
            await Task.Delay(r.Next(0, 90));
        }
        w.WindowState = WindowState.Normal; CloseFloating(w); await Calm(w, 3000);
    }

    [DllImport("user32.dll")] private static extern int GetGuiResources(nint process, int what);
    /// <summary>Depois de muitas voltas, a memória e os objetos do Windows precisam parar de crescer.</summary>
    private static async Task Leak(MainWindow w)
    {
        for (var turn = 1; turn <= 24; turn++)
        {
            foreach (var (p, deep) in Pages()) await Open(w, p, deep, 15);
            if (turn % 6 == 0) { w.Retheme(); await Calm(w, 200); }
            if (turn % 4 != 0) continue;
            Flush(); using var me = Process.GetCurrentProcess(); Say("memoria", $"volta {turn}: viva {GC.GetTotalMemory(true) / 1e6:0.0} MB, do processo {me.PrivateMemorySize64 / 1e6:0} MB, alças {me.HandleCount}, desenhos {GetGuiResources(me.Handle, 0)}, janelas {GetGuiResources(me.Handle, 1)}, linhas {me.Threads.Count}");
        }
    }

    // Vigias -------------------------------------------------------------------------------------
    /// <summary>Mede de fora se a tela parou de responder, e em qual passo.</summary>
    private static void Watch(Dispatcher d) => new Thread(() =>
    {
        while (!_over)
        {
            var doing = _doing; var t = Stopwatch.StartNew(); try { d.Invoke(() => { }, DispatcherPriority.Send, default, TimeSpan.FromSeconds(60)); } catch (TimeoutException) { Say("erros", "### parou de responder por 60 s | " + doing); Interlocked.Increment(ref _errors); } catch (TaskCanceledException) { return; }
            if (t.ElapsedMilliseconds > 200) lock (Gate) if (Stalls.GetValueOrDefault(doing) < t.ElapsedMilliseconds) Stalls[doing] = (int)t.ElapsedMilliseconds;
            Thread.Sleep(25);
        }
    }) { IsBackground = true }.Start();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? kind, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint id);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint w, uint m, nint a, nint b);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);
    /// <summary>Caixas do Windows param tudo até alguém responder. Uma vez confirma, na outra cancela.</summary>
    private static void Dialogs() => new Thread(() =>
    {
        var n = 0;
        while (!_over)
        {
            for (nint at = 0; (at = FindWindowEx(0, at, "#32770", null)) != 0;)
            {
                GetWindowThreadProcessId(at, out var id); if (id != Environment.ProcessId || !IsWindowVisible(at)) continue;
                Say("caixas", _doing); PostMessage(at, 0x0111, n++ % 2 == 0 ? 2 : 1, 0); Thread.Sleep(300); if (IsWindowVisible(at)) PostMessage(at, 0x0010, 0, 0);
            }
            Thread.Sleep(300);
        }
    }) { IsBackground = true }.Start();
}
