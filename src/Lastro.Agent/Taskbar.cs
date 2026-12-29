using System.Runtime.InteropServices;
using Lastro.Contracts;
using Lastro.Overlay;

namespace Lastro.Agent;

/// <summary>
/// Temperaturas, internet e baterias por cima da barra de tarefas, ao lado do relógio. É uma janela do próprio Lastro, pousada no vão livre:
/// não entra no Explorer, não vira filha da barra e não muda nada nela. Some com tela cheia, com a barra recolhida e quando não cabe.
/// </summary>
internal static unsafe partial class Program
{
    private const int BarTimer = 2;
    private static nint _bar;
    private static Surface? _ink;
    private static volatile WirelessBattery[] _batteries = [];
    private static volatile bool _asking, _looking;
    private static long _asked = -86_400_000, _looked = -86_400_000;
    private static bool _barShown, _barHover, _lightBar;
    private static volatile (int L, int R)[] _taken = []; private static volatile bool _known;
    private static BarItem[]? _barDrawn; private static (int X, int Y, int W, int H, uint Dpi, bool Light, bool Hover) _barStyle;
    private static readonly WndProc BarProc = BarWindow;
    private static readonly WinEvent BarEvent = (_, _, _, _, _, _, _) => { if (Environment.TickCount64 - _looked > 1000) _looked = 0; BarTick(false); };
    private static nint _hook;

    private static void BarStart(nint module)
    {
        var c = new WndClass { Proc = Marshal.GetFunctionPointerForDelegate(BarProc), Instance = module, Name = "LastroBarra", Cursor = LoadCursorW(0, 32649) };
        RegisterClassW(ref c);
        // Em camadas, no topo, fora do Alt+Tab e sem tomar o foco
        _bar = CreateWindowExW(0x80000 | 0x8 | 0x80 | 0x8000000, "LastroBarra", "Lastro na barra de tarefas", unchecked((int)0x80000000), 0, 0, 1, 1, 0, 0, module, 0);
        _hook = SetWinEventHook(3, 3, 0, BarEvent, 0, 0, 2); // troca de janela na frente: some na tela cheia e volta para cima da barra na hora
        SetTimer(_hwnd, BarTimer, 1000, 0);
    }
    private static void BarStop()
    {
        if (_hook != 0) UnhookWinEvent(_hook);
        if (_bar != 0) DestroyWindow(_bar);
        (_hook, _bar) = (0, 0); _ink?.Dispose(); _ink = null;
    }

    private static nint BarWindow(nint h, int msg, nint w, nint l)
    {
        switch (msg)
        {
            case 0x200 when !_barHover: // o realce dos ícones do Windows
                var t = new Track { Size = Marshal.SizeOf<Track>(), Flags = 2, Hwnd = h }; TrackMouseEvent(ref t);
                _barHover = true; BarTick(false); return 0;
            case 0x2A3: _barHover = false; BarTick(false); return 0;
            case 0x202 when Environment.TickCount64 - _opened > 1000: _opened = Environment.TickCount64; Open(null, "Temperaturas"); return 0;
            case 0x205: BarMenu(); return 0;
            case 0x21: return 3; // clique sem ativar a janela
        }
        return DefWindowProcW(h, msg, w, l);
    }

    private static void BarMenu()
    {
        var m = CreatePopupMenu(); var p = Prefs();
        foreach (var b in _batteries) Item(m, 3, 0, $"{b.Name.Replace("&", "&&")}: {b.Full}");
        if (_batteries.Length > 0) Item(m, 0x800, 0, null);
        Item(m, p.BarCpu ? 8 : 0, 1, "Temperatura do processador");
        Item(m, p.BarGpu ? 8 : 0, 2, "Temperatura da placa de vídeo");
        Item(m, p.BarNet ? 8 : 0, 6, "Download e upload");
        Item(m, p.BarBatteries ? 8 : 0, 3, "Bateria dos aparelhos sem fio");
        Item(m, 0x800, 0, null);
        Item(m, 0, 4, "Abrir o Lastro");
        Item(m, 0, 5, "Tirar da barra de tarefas");
        GetCursorPos(out var at); SetForegroundWindow(_hwnd);
        var cmd = TrackPopupMenu(m, 0x100 | 0x20, at.X, at.Y, 0, _hwnd, 0);
        DestroyMenu(m);
        if (cmd == 4) { Open(null); return; }
        var next = cmd switch { 1 => p with { BarCpu = !p.BarCpu }, 2 => p with { BarGpu = !p.BarGpu }, 3 => p with { BarBatteries = !p.BarBatteries }, 6 => p with { BarNet = !p.BarNet }, 5 => p with { Bar = false }, _ => p };
        if (next == p || !UserPrefs.Save(next)) return;
        BarTick(true);
        if (cmd == 5) { _go = "Configurações"; Tray(1, "Fora da barra de tarefas", "Para voltar, abra Configurações e ligue de novo."); }
    }

    /// <summary>Uma vez por segundo, e na hora em que outra janela vem para a frente.</summary>
    private static void BarTick(bool fresh)
    {
        if (_bar == 0) return;
        var p = Prefs(); var now = Environment.TickCount64;
        if (!p.Bar || _locked || _leaving) { BarHide(); return; }
        if (p.BarBatteries && _sample is null) AskBatteries(now);
        var items = _sample?.ToArray() ?? TaskbarText.Items(p, _live, _heat, _batteries);
        var bar = FindWindowW("Shell_TrayWnd", null);
        if (items.Length == 0 || bar == 0 || !IsWindowVisible(bar) || !GetWindowRect(bar, out var r) || r.R - r.L <= r.B - r.T) { BarHide(); return; }
        var info = new MonitorInfo { Size = 40 }; var screen = MonitorFromWindow(bar, 2); GetMonitorInfoW(screen, ref info);
        if (r.B > info.M.B + 4 || r.T < info.M.T - 4 || Covered(screen, info.M)) { BarHide(); return; } // recolhida, ou com tela cheia na frente
        if (fresh || now - _looked > 10_000)
        {
            _looked = now; _lightBar = LightBar();
            // Fora desta linha: com o Explorer travado, a pergunta demora, e o ícone não pode travar junto
            if (!_looking) { _looking = true; _ = Task.Run(() => { try { _taken = BarPieces(bar, r); _known = true; } finally { _looking = false; } }); }
        }
        if (!_known) return;
        var dpi = GetDpiForWindow(bar); var k = Math.Max(96, dpi) / 96.0;
        var right = FindWindowExW(bar, 0, "TrayNotifyWnd", null) is var tray and not 0 && GetWindowRect(tray, out var tr) && tr.L > r.L ? tr.L : _taken.Length > 0 ? _taken.Max(t => t.R) : r.R;
        var ink = _ink ??= new();
        // Sem lugar para tudo, sai do fim para o começo: as baterias primeiro
        int? x = null; var width = 0;
        while (items.Length > 0 && (x = TaskbarText.Spot(_taken, r.L, right, width = BarWidth(ink, items, k), (int)(4 * k))) is null) items = items[..^1];
        if (x is not { } left) { BarHide(); return; }
        var h = r.B - r.T; var style = (left, r.T, width, h, dpi, _lightBar, _barHover);
        _target = items; items = Glide(items);
        if (!_barShown || style != _barStyle || _barDrawn is null || !items.SequenceEqual(_barDrawn))
        {
            BarDraw(ink, items, width, h, k, _lightBar, _barHover);
            var pos = new Point { X = left, Y = r.T }; var size = new Point { X = width, Y = h }; var src = new Point(); var blend = 0x01FF0000u;
            if (!UpdateLayeredWindow(_bar, 0, ref pos, ref size, ink.Dc, ref src, 0, ref blend, 2)) { _barDrawn = null; return; }
            (_barDrawn, _barStyle) = (items, style);
        }
        if (!_barShown) { ShowWindow(_bar, 4); _barShown = true; }
        if (Below(bar)) SetWindowPos(_bar, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
    }
    private static readonly Dictionary<string, double> Levels = [];
    /// <summary>O anel e a cor deslizam até o valor novo. Quem acabou de chegar enche a partir do zero. Com as animações do Windows desligadas nada anima.</summary>
    private static BarItem[] Glide(BarItem[] items)
    {
        var on = true; var still = !SystemParametersInfoW(0x1042, 0, ref on, 0) || !on; var moving = false; items = [.. items]; var seen = new HashSet<string>();
        for (var i = 0; i < items.Length; i++)
        {
            var key = items[i].Kind; while (!seen.Add(key)) key += "+";
            var now = Levels.GetValueOrDefault(key); var gap = items[i].Level - now;
            if (still || Math.Abs(gap) < .004) { Levels[key] = items[i].Level; continue; }
            Levels[key] = now += gap * .14; moving = true; items[i] = items[i] with { Level = now };
        }
        foreach (var gone in Levels.Keys.Except(seen).ToArray()) Levels.Remove(gone);
        if (moving) SetTimer(_hwnd, GlideTimer, 33, 0); else KillTimer(_hwnd, GlideTimer);
        return items;
    }
    private const int GlideTimer = 3;

    private static BarItem[]? _target;
    /// <summary>Só o quadro seguinte do deslize: nada na barra é consultado de novo.</summary>
    private static void GlideStep()
    {
        if (!_barShown || _target is null || _ink is not { } ink) { KillTimer(_hwnd, GlideTimer); return; }
        var (x, y, w, h, dpi, light, hover) = _barStyle; var items = Glide([.. _target]);
        BarDraw(ink, items, w, h, Math.Max(96, dpi) / 96.0, light, hover);
        var pos = new Point { X = x, Y = y }; var size = new Point { X = w, Y = h }; var src = new Point(); var blend = 0x01FF0000u;
        _barDrawn = UpdateLayeredWindow(_bar, 0, ref pos, ref size, ink.Dc, ref src, 0, ref blend, 2) ? items : null;
    }
    private static void BarHide() { if (_barShown) { ShowWindow(_bar, 0); KillTimer(_hwnd, GlideTimer); (_barShown, _barHover, _barDrawn) = (false, false, null); } }

    /// <summary>Clicar na barra a traz para cima. Só então o Lastro volta ao lugar.</summary>
    private static bool Below(nint bar)
    {
        for (var (h, n) = (GetWindow(_bar, 3), 0); h != 0 && n < 500; h = GetWindow(h, 3), n++) if (h == bar) return true;
        return false;
    }
    private static bool Covered(nint screen, Rect m)
    {
        var w = GetForegroundWindow();
        return w != 0 && w != GetShellWindow() && MonitorFromWindow(w, 2) == screen && GetWindowRect(w, out var r) && r.L <= m.L && r.T <= m.T && r.R >= m.R && r.B >= m.B
            && ClassOf(w) is not ("WorkerW" or "Progman" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow");
    }
    private static bool LightBar()
    {
        try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1; }
        catch (Exception e) when (e is IOException or System.Security.SecurityException) { return false; }
    }

    /// <summary>
    /// A cada 3 s vê quem está ligado, que é rápido. Pergunta de verdade a cada 2 min, ou na hora em que alguém chega ou sai.
    /// Aparelho dormindo não responde, e perguntar gastaria a bateria dele: a pergunta de rotina só sai com alguém usando o PC.
    /// </summary>
    private static void AskBatteries(long now)
    {
        if (now - _seen >= 3000 && !_seeing)
        {
            (_seeing, _seen) = (true, now);
            _ = Task.Run(() => { try { var l = Wireless.Now(out var who); _batteries = l; if (Notices.Next(l) is { } tell) _tell.Enqueue(tell); if (who != _near) { _near = who; _asked = -86_400_000; _changed = true; } } finally { _seeing = false; } });
        }
        if (_tell.TryDequeue(out var say)) { _go = "Configurações"; Tray(1, say.Title, say.Text); }
        if (_asking || now - _asked < 120_000) return;
        var li = new LastInput { Size = 8 }; GetLastInputInfo(ref li);
        if (!_changed && unchecked((uint)Environment.TickCount - li.Time) > 5000) return;
        (_asking, _asked, _changed) = (true, now, false);
        _ = Task.Run(() => { try { Wireless.Ask(); _seen = 0; } finally { _asking = false; } });
    }
    private static readonly BatteryNotices Notices = new(); private static readonly System.Collections.Concurrent.ConcurrentQueue<(string Title, string Text)> _tell = [];
    private static long _seen; private static volatile bool _seeing, _changed; private static volatile string _near = "";

    // Desenho -----------------------------------------------------------------------------------
    private static readonly string Glyphs = Environment.OSVersion.Version.Build >= 22000 ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    private static string Mark(string kind) => kind switch { "cpu" => "\uE950", "gpu" => "\uF211", "baixa" => "\uE896", "envia" => "\uE898", "mouse" => "\uE962", "teclado" => "\uE765", "fone" => "\uE7F6", "controle" => "\uE7FC", _ => "\uE702" };
    private const double Ring = 28, Near = 6, Apart = 12, Edge = 8, Letter = 13, Small = 10.5, Up = 6.5, Down = 7.5, Glyph = 14;
    private static readonly string Face = Environment.OSVersion.Version.Build >= 22000 ? "Segoe UI Variable Text" : "Segoe UI";
    private static int Px(double v, double k) => (int)Math.Round(v * k);
    private static int BarWidth(Surface s, BarItem[] items, double k) =>
        2 * Px(Edge, k) + (items.Length - 1) * Px(Apart, k) + items.Length * (Px(Ring, k) + Px(Near, k) + TextWidth(s, items, k));
    // Todos têm a mesma largura, a do mais largo que pode aparecer: o espaço é igual entre eles e ninguém anda quando um número muda
    private static int TextWidth(Surface s, BarItem[] items, double k) => (int)Math.Ceiling(Math.Max(s.SoftWidth("00,0", Letter * k, 500, Face), items.Max(i => Math.Max(s.SoftWidth(i.Unit, Small * k, 400, Face), s.SoftWidth(i.Text.EndsWith('%') ? "100%" : i.Text, Letter * k, 500, Face) + (i.Charging ? 2 * k + s.SoftWidth(Bolt, 11 * k, 400, Glyphs) : 0)))));
    private static int TextWidth(Surface s, BarItem i, double k) => i.Unit.Length > 0 ? (int)Math.Ceiling(Math.Max(s.SoftWidth("00,0", Letter * k, 500, Face), s.SoftWidth(i.Text, Letter * k, 500, Face)) + 3 * k + s.SoftWidth(i.Unit, Small * k, 400, Face)) : (int)Math.Ceiling(s.SoftWidth(i.Text, Letter * k, 500, Face) + (i.Charging ? 2 * k + s.SoftWidth(Bolt, 11 * k, 400, Glyphs) : 0));
    private const string Bolt = "\uE945";

    /// <summary>Um anel por peça: o desenho diz de quem é, o quanto aceso diz como está, e o número confirma.</summary>
    private static void BarDraw(Surface s, BarItem[] items, int w, int h, double k, bool light, bool hover)
    {
        s.Resize(w, h); s.Clear();
        s.Fill(0, 0, w, h, light ? 0xFFFFFFu : 0, 1); // quase invisível: sem isto o clique passaria entre as letras
        if (hover) s.FillRound(0, Px(4, k), w, h - 2 * Px(4, k), (float)(4 * k), light ? 0u : 0xFFFFFFu, (byte)(light ? 14 : 22));
        var (ink, quiet) = light ? (0x1B1D19u, 0x565A52u) : (0xFFFFFFu, 0xA8ABA2u);
        var x = Px(Edge, k); var d = Px(Ring, k); var wide = TextWidth(s, items, k); double up = h / 2.0 - Up * k, down = h / 2.0 + Down * k;
        foreach (var i in items)
        {
            var hue = i.Old ? quiet : BarColors.Of(i.Kind, i.Level, light); var r = (float)(d / 2.0 - 1.25 * k);
            s.Ring(x + d / 2f, h / 2f, r, (float)(2.4 * k), 1, _ => light ? 0u : 0xFFFFFFu, (byte)(light ? 30 : 38));
            // O anel chega à cor de agora vindo da cor de um pouco antes na escala
            s.Ring(x + d / 2f, h / 2f, r, (float)(2.4 * k), i.Level, at => i.Old ? quiet : BarColors.Of(i.Kind, i.Level - (1 - at) * .3 * (BarColors.Hot(i.Kind) ? 1 : i.Level), light), 255);
            var mark = Mark(i.Kind); var mw = s.SoftWidth(mark, Glyph * k, 400, Glyphs);
            s.Soft(mark, Glyph * k, 400, Glyphs, x + (d - mw) / 2, h / 2.0, i.Old ? quiet : ink);
            x += d + Px(Near, k);
            s.Soft(i.Text, Letter * k, 500, Face, x, up, i.Old ? quiet : BarColors.Mix(ink, hue, BarColors.Urgent(i.Kind, i.Level)));
            s.Soft(i.Unit, Small * k, 400, Face, x, down, quiet);
            if (i.Charging) s.Soft(Bolt, 11 * k, 400, Glyphs, x + s.SoftWidth(i.Text, Letter * k, 500, Face) + 2 * k, up, light ? 0x1E8A45u : 0x52D07Au);
            x += wide + Px(Apart, k);
        }
    }

    // Onde há botões ------------------------------------------------------------------------------
    /// <summary>Posição dos botões da barra, pela acessibilidade do Windows. Só retângulos: nenhum nome de programa é pedido.</summary>
    private static (int L, int R)[] BarPieces(nint bar, Rect r)
    {
        void* ui = null, root = null, cond = null, cache = null, found = null;
        var l = new List<(int, int)>();
        try
        {
            var cls = new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"); var iid = new Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
            if (CoCreateInstance(&cls, 0, 1, &iid, &ui) < 0) return _taken;
            var v = *(void***)ui;
            if (((delegate* unmanaged<void*, nint, void**, int>)v[6])(ui, bar, &root) < 0 || root == null) return _taken;
            if (((delegate* unmanaged<void*, void**, int>)v[18])(ui, &cond) < 0 || ((delegate* unmanaged<void*, void**, int>)v[20])(ui, &cache) < 0) return _taken;
            if (((delegate* unmanaged<void*, int, int>)(*(void***)cache)[3])(cache, 30001) < 0) return _taken; // BoundingRectangle
            if (((delegate* unmanaged<void*, int, void*, void*, void**, int>)(*(void***)root)[8])(root, 4, cond, cache, &found) < 0 || found == null) return _taken;
            int n; ((delegate* unmanaged<void*, int*, int>)(*(void***)found)[3])(found, &n);
            for (var i = 0; i < n && i < 400; i++)
            {
                void* e = null; Rect q;
                if (((delegate* unmanaged<void*, int, void**, int>)(*(void***)found)[4])(found, i, &e) < 0 || e == null) continue;
                // A moldura e os contêineres ocupam a barra toda: só o que é botão conta
                if (((delegate* unmanaged<void*, Rect*, int>)(*(void***)e)[75])(e, &q) >= 0 && q.R - q.L is > 4 and var w && w < (r.R - r.L) * 2 / 5 && q.B > q.T) l.Add((q.L, q.R));
                Drop(e);
            }
            return [.. l];
        }
        finally { Drop(found); Drop(cache); Drop(cond); Drop(root); Drop(ui); }
    }
    private static void Drop(void* o) { if (o != null) ((delegate* unmanaged<void*, uint>)(*(void***)o)[2])(o); }

    /// <summary>--barra-amostra pasta: a barra desenhada em escuro e claro, com valores inventados, para revisar sem mexer na tela.</summary>
    private static void BarSample(string folder)
    {
        BarItem[] items = [.. new[] { 34, 47, 60, 72, 82, 95 }.Select((t, i) => new BarItem(i % 2 == 0 ? "cpu" : "gpu", $"{t}°", (t - 20) / 80.0, Unit: i % 2 == 0 ? "CPU" : "GPU")), .. new[] { 100, 74, 48, 30, 15, 5 }.Select((p, i) => new BarItem(new[] { "mouse", "teclado", "fone", "controle" }[i % 4], $"{p}%", p / 100.0, i == 2, Unit: TaskbarText.Word(new[] { "mouse", "teclado", "fone", "controle" }[i % 4])))];
        static BarItem Net(string kind, double v) => new(kind, TaskbarText.Speed(v), TaskbarText.Fill(v), Unit: "Mbps");
        items = [Net("baixa", 0), Net("envia", 1.2), Net("baixa", 87.4), Net("envia", 940), .. items];
        void Save(string name, BarItem[] what, double k, bool light, int width = 0)
        {
            using var s = new Surface(); int w = Math.Max(width, BarWidth(s, what, k)), h = Px(48, k);
            BarDraw(s, what, w, h, k, light, false);
            using var o = new BinaryWriter(File.Create(Path.Combine(folder, name + ".bmp")));
            o.Write((ushort)0x4D42); o.Write(54 + w * h * 4); o.Write(0); o.Write(54); o.Write(40); o.Write(w); o.Write(-h); o.Write((short)1); o.Write((short)32); for (var i = 0; i < 6; i++) o.Write(0);
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) { uint p = s.Pixel(x, y), a = p >> 24, b = light ? 0xEEu : 0x20u; uint M(int sh) => Math.Min(255, (p >> sh & 0xff) + b * (255 - a) / 255); o.Write(M(0) | M(8) << 8 | M(16) << 16 | 0xFF000000); }
        }
        foreach (var light in new[] { false, true }) foreach (var k in new[] { 1.0, 1.5 }) Save($"barra-{(light ? "clara" : "escura")}-{k * 100:0}", items, k, light);
        // Uma ida e volta por toda a escala, para o GIF da página
        for (var f = 0; f < 150; f++)
        {
            double u = (1 - Math.Cos(f / 150.0 * 2 * Math.PI)) / 2, cpu = 36 + 56 * u, gpu = 33 + 48 * u, mouse = 1 - .94 * u, buds = .9 - .62 * u;
            Save($"quadro-{f:000}", [Net("baixa", 4 + 900 * u * u), Net("envia", 1 + 40 * u), new("cpu", $"{cpu:0}°", (cpu - 20) / 80, Unit: "CPU"), new("gpu", $"{gpu:0}°", (gpu - 20) / 80, Unit: "GPU"), new("mouse", $"{mouse * 100:0}%", mouse, Unit: "Mouse"), new("fone", $"{Math.Round(buds * 10) * 10:0}%", buds, Unit: TaskbarText.Word("fone")), new("controle", "100%", 1, Unit: TaskbarText.Word("controle"))], 2, false, 1200);
        }
    }

    [DllImport("user32")] private static extern bool SystemParametersInfoW(int what, int n, ref bool on, int flags);
    [DllImport("user32")] private static extern bool KillTimer(nint h, nint id);
    private delegate void WinEvent(nint hook, uint ev, nint h, int obj, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct Track { public int Size, Flags; public nint Hwnd; public int Hover; }
    [DllImport("ole32")] private static extern int CoCreateInstance(Guid* cls, nint outer, int ctx, Guid* iid, void** o);
    [DllImport("user32")] private static extern nint SetWinEventHook(uint a, uint b, nint module, WinEvent f, uint pid, uint thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] private static extern bool TrackMouseEvent(ref Track t);
    [DllImport("user32")] private static extern nint LoadCursorW(nint inst, nint id);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string cls, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] private static extern nint GetWindow(nint h, int cmd);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, int flags);
    [DllImport("user32")] private static extern bool UpdateLayeredWindow(nint h, nint dst, ref Point pos, ref Point size, nint src, ref Point from, uint key, ref uint blend, int flags);
}
