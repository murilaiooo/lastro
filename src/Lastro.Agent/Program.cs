using System.Diagnostics;
using System.Runtime.InteropServices;
using Lastro.Contracts;

namespace Lastro.Agent;

/// <summary>Ícone da bandeja e os fatos que só existem na sessão da pessoa: entrada, foco e bloqueio. O título da janela nunca é lido.</summary>
internal static partial class Program
{
    private const int WmTray = 0x8001, WmTimer = 0x113, WmSession = 0x2B1, WmCommand = 0x111;
    private static readonly WndProc Proc = Window; // fica viva enquanto o processo viver
    private static PipeClient _pipe = null!;
    private static string[] _args = [];
    private static nint _hwnd, _icon, _iconPaused;
    private static volatile bool _locked, _busy, _paused, _problem;
    private static readonly Identity Names = new();
    private static long _lastScan, _lastStatus, _lastOk = Environment.TickCount64, _lastDeadNotice = -86_400_000;
    private static long _notified;
    private static volatile string _tip = "Lastro";
    private static LiveReply? _live;
    private static long? _pending;
    private static ThermalLive? _heat;
    private static ProfileRow[] _profiles = [];
    private static long _lastHeat;
    private static volatile string? _go; // tela que o clique na notificação abre
    private static readonly HashSet<string> Told = [];

    [STAThread]
    private static void Main(string[] args)
    {
        // --entrada: aberto pela tarefa de entrada, antes da fila de inicialização. Quem desligou o Lastro na lista do Windows continua mandando
        if (args.Contains("--entrada") && !AtLogon()) return;
        if (Array.IndexOf(args, "--barra-amostra") is var at and >= 0 && at + 1 < args.Length) { BarSample(args[at + 1]); return; }
        if (args.Contains("--so-barra")) { BarOnly(args); return; }
        _args = args = [.. args.Where(a => a != "--entrada")];
        var dev = args.Contains("--dev");
        using var one = new Mutex(true, dev ? @"Local\Lastro.Agente.dev" : @"Local\Lastro.Agente", out var first);
        if (!first) return;
        _pipe = PipeClient.FromArgs(args);
        if (!dev) _ = Task.Run(Awake.Up); // fechado por completo antes: o serviço volta junto
        SetProcessDpiAwarenessContext(-4);

        var module = GetModuleHandleW(null);
        _icon = LoadImageW(module, 32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0);
        _iconPaused = LoadImageFile(0, Path.Combine(AppContext.BaseDirectory, "pausado.ico"), 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        var c = new WndClass { Proc = Marshal.GetFunctionPointerForDelegate(Proc), Instance = module, Name = "LastroAgente" };
        RegisterClassW(ref c);
        _hwnd = CreateWindowExW(0, "LastroAgente", "Lastro", 0, 0, 0, 0, 0, 0, 0, module, 0);
        _taskbar = RegisterWindowMessageW("TaskbarCreated");
        WTSRegisterSessionNotification(_hwnd, 0);
        Tray(0);
        SetTimer(_hwnd, 1, 2000, 0);
        BarStart(module);
        RegisterHotKey(_hwnd, 7, 0x2 | 0x4 | 0x4000, 0x79); // Ctrl+Shift+F10, sem repetir enquanto segura
        RegisterHotKey(_hwnd, 8, 0x2 | 0x4 | 0x4000, 0x7A); // Ctrl+Shift+F11: medição de benchmark
        while (GetMessageW(out var m, 0, 0, 0) > 0) DispatchMessageW(ref m);
    }
    /// <summary>O Lastro está ligado em Aplicativos de inicialização. O Windows marca o desligado com o primeiro byte ímpar.</summary>
    private static bool AtLogon()
    {
        try
        {
            using var run = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");
            if (run?.GetValue("Lastro") is null) return false;
            const string choice = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
            foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            {
                using var k = hive.OpenSubKey(choice);
                if (k?.GetValue("Lastro") is byte[] { Length: > 0 } b && (b[0] & 1) == 1) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
    private static int _taskbar;
    private static long _opened;

    private static nint Window(nint h, int msg, nint w, nint l)
    {
        if (msg == _taskbar && msg != 0) { Tray(0); RestoreTemperatures(); return 0; }
        switch (msg)
        {
            case WmTimer when w == GlideTimer: GlideStep(); return 0;
            case WmTimer when w == BarTimer: BarTick(false); return 0;
            case WmTimer: Beat(); return 0;
            case WmHotkey when w == 7: ToggleOverlay(); return 0;
            case WmHotkey when w == 8: ToggleBench(); return 0;
            case WmTemperatureRefresh: UpdateTemperatures(); return 0;
            case WmTemperatureTray:
                if (((int)l & 0xffff) is 0x202 or 0x400 or 0x401 or 0x7b && Environment.TickCount64 - _opened > 1000)
                { _opened = Environment.TickCount64; Open(null, "Temperaturas"); }
                return 0;
            case WmLeave: DestroyWindow(_hwnd); return 0;
            case WmSession:
                if (w == 7) _locked = true;
                if (w == 8) _locked = false;
                return 0;
            case WmTray:
                // O esquerdo só abre o aplicativo. Com menu nele, o segundo clique de um duplo clique caía em "Fechar"
                if ((int)l == 0x205) Menu();
                if ((int)l == 0x202 && Environment.TickCount64 - _opened > 1000) { _opened = Environment.TickCount64; Open(null); }
                if ((int)l == 0x405) { if (_go is { } place) Open(null, place); else Open(_pending); } // clique na notificação
                return 0;
            case 2: BarStop(); Plans(true); DeleteTemperatures(); Tray(2); PostQuitMessage(0); return 0;
        }
        return DefWindowProcW(h, msg, w, l);
    }

    // Overlay ---------------------------------------------------------------------------------
    private const int WmHotkey = 0x312;

    /// <summary>Abre o overlay quando o Lastro começa a medir um jogo. Ele mesmo se fecha quando a medição para.</summary>
    private static async Task Overlay(UserPrefs prefs)
    {
        var f = await _pipe.AskAsync<FramesLive>(Op.FramesLive, new FramesLiveRequest(false));
        if (_benchUntil != 0 && f.BenchMs is null) { _benchUntil = 0; Tray(1, "Medição salva", "Veja em Jogos, Medições."); }
        if (!prefs.OverlayNow.On) return;
        if (!f.On) return;
        var exe = Path.Combine(AppContext.BaseDirectory, "Lastro.Overlay.exe");
        if (!File.Exists(exe) || Process.GetProcessesByName("Lastro.Overlay").Any(p => { using (p) return true; })) return;
        var i = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in _args) i.ArgumentList.Add(a);
        Process.Start(i)?.Dispose();
    }

    /// <summary>Ctrl+Shift+F10 liga e desliga o overlay, também no meio do jogo. A escolha fica gravada.</summary>
    private static void ToggleOverlay()
    {
        var p = Prefs();
        var on = !p.OverlayNow.On;
        UserPrefs.Save(p with { Overlay = p.OverlayNow with { On = on } });
        _tip = on ? "Lastro: números no jogo ligados" : "Lastro: números no jogo desligados";
        Tray(1);
    }

    /// <summary>Começa ou para a medição de benchmark. O overlay mostra o tempo; o resultado vem numa notificação.</summary>
    private static void ToggleBench()
    {
        var seconds = Prefs().OverlayNow.BenchSeconds;
        _ = Task.Run(async () =>
        {
            try
            {
                var r = await _pipe.AskAsync<BenchReply>(Op.BenchToggle, new BenchRequest(seconds));
                if (!r.Started) _benchUntil = 0;
                if (!r.Started) Tray(1, r.Saved ? "Medição salva" : "Lastro", r.Saved ? "Veja em Jogos, Medições." : r.Text);
                if (r.Started && !UserPrefs.Now.OverlayNow.On) Tray(1, "Medição começou", r.Text);
                if (r.Started && seconds > 0) _benchUntil = Environment.TickCount64 + seconds * 1000L + 4000;
            }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or ServiceError or UnauthorizedAccessException) { Tray(1, "Lastro", "O gravador não respondeu."); }
        });
    }
    private static long _benchUntil;

    private static void Beat()
    {
        if (_busy || _leaving) return;
        _busy = true;
        var state = State();
        _ = Task.Run(async () =>
        {
            Plans(); Lights(); if (!_args.Contains("--dev")) Awake.Sensors();
            try { await SendAsync(state); _lastOk = Environment.TickCount64; _problem = false; }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or ServiceError or UnauthorizedAccessException)
            {
                Names.Forget(); // o serviço pode ter reiniciado: manda tudo de novo
                (_live, _heat) = (null, null);
                PublishTemperatures(Prefs(), null);
                _problem = true;
                _tip = "Lastro: o gravador não está respondendo";
                if (Prefs().StoppedNotice && Environment.TickCount64 - _lastOk > 30 * 60_000 && Environment.TickCount64 - _lastDeadNotice > 86_400_000 && !state.FullScreen)
                {
                    _lastDeadNotice = Environment.TickCount64;
                    Tray(1, "O gravador está parado", "O Lastro não grava nada há 30 minutos.");
                }
            }
            finally { _busy = false; }
            Tray(1);
        });
    }

    private static long _lastPlan; private static readonly Lock PlanGate = new(); private static readonly ProgramTuner Tuner = new();
    /// <summary>Plano de energia por programa. O estado fica em arquivo: se o ícone cair, o plano de antes volta quando ele abrir de novo.</summary>
    private static void Plans(bool closing = false)
    {
        lock (PlanGate)
        {
            if (!closing && _lastPlan != 0 && Environment.TickCount64 - _lastPlan < 5000) return;
            _lastPlan = Environment.TickCount64;
            var rules = closing ? [] : PlanRules.Load(); Tuner.Step(rules); var held = PlanRules.Held();
            if (rules.Length == 0 && held is null || PowerPlans.Now() is not { } now) return;
            var (set, next) = PlanRules.Step(rules, exe => { var l = Process.GetProcessesByName(exe[..^4]); foreach (var p in l) p.Dispose(); return l.Length > 0; }, now, held);
            if (next == held && set is null) return;
            // Primeiro anota o que devolver, depois troca
            if (next is not null && !PlanRules.Hold(next)) return;
            if (set is { } g && !PowerPlans.Set(g)) { PlanRules.Hold(held); return; }
            if (next is null) PlanRules.Hold(null);
        }
    }

    private static async Task SendAsync(AgentState state)
    {
        await _pipe.AskAsync<bool>(Op.AgentState, state);
        var now = Environment.TickCount64;
        if (_lastScan == 0 || now - _lastScan > 8000)
        {
            _lastScan = now;
            while (Names.Scan() is { Length: > 0 } l) { await _pipe.AskAsync<bool>(Op.AgentIdentity, new AgentIdentity(l)); Names.Sent(l); }
        }
        _live = await _pipe.AskAsync<LiveReply>(Op.Live);
        var prefs = Prefs();
        await Overlay(prefs);
        _tip = prefs.Tray switch
        {
            "Uso do PC" when _live is { CpuPct: { } cpu } => $"Lastro: CPU {cpu:0} %, GPU {_live.GpuPct:0} %, memória {_live.RamMib / 1024.0:0.0} GB",
            "Rede" when _live is { RxMbit: { } rx, TxMbit: { } tx } => $"Lastro: ↓ {rx:0.0} e ↑ {tx:0.0} Mbit/s",
            _ => _live is { CpuW: { } c, GpuW: { } g } ? $"Lastro: {c + g:0} W · GPU {TemperatureDisplay.Format(_live.GpuC, prefs.Fahrenheit)}" : "Lastro",
        };
        if (!state.FullScreen && !state.Locked) Alerts(prefs, _live, now);
        if (_lastHeat == 0 || now - _lastHeat >= (prefs.Bar && prefs.BarCpu ? 4_000 : 10_000)) { _lastHeat = now; _heat = await _pipe.AskAsync<ThermalLive>(Op.ThermalLive, false); if (prefs.HeatNotice) Heat(_heat, state); }
        PublishTemperatures(prefs, _heat);
        if (_lastStatus != 0 && now - _lastStatus < 30_000) return;
        _lastStatus = now;
        var s = await _pipe.AskAsync<StatusReply>(Op.Status);
        _paused = s.Paused;
        _profiles = await _pipe.AskAsync<ProfileRow[]>(Op.ProfileList);
        _pending = s.PendingIncident;
        if (prefs.DiskHealthNotice && !state.FullScreen && !state.Locked) await DiskNotice(now);
        if (prefs.NetNotice && !state.FullScreen && !state.Locked) await Newcomers(now);
        if (!state.FullScreen && !state.Locked) { await NewVersion(prefs, now); News(prefs, now); }
        if (_paused) _tip = "Lastro: coleta pausada";
        if (prefs.CrashNotice && _pending is { } id && id != _notified && !state.FullScreen && !state.Locked && !AlreadyTold(id))
        {
            _notified = id; _go = null;
            Tray(1, "O PC parou sozinho", "Houve um desligamento inesperado. O que você viu?");
        }
    }

    private static long _lastVersion; private static string _versionTold = "";
    /// <summary>Versão nova do Lastro, com a janela fechada ou não. Um aviso por versão a cada partida do ícone.</summary>
    private static async Task NewVersion(UserPrefs prefs, long now)
    {
        if (_lastVersion != 0 && now - _lastVersion < 10 * 60_000 || _args.Contains("--dev")) return;
        _lastVersion = now;
        if (!prefs.LookForUpdate) return;
        if (AppUpdate.Due(true, AppUpdate.LookedUtc, DateTime.UtcNow)) await AppUpdate.Look();
        if (AppUpdate.Pending() is not { } r || r.File == _versionTold) return;
        (_versionTold, _go) = (r.File, "Configurações");
        Tray(1, $"Lastro {r.Version} disponível", "Clique para abrir e atualizar.");
    }

    private static readonly long Began = Environment.TickCount64; private static long _lastNews; private static volatile bool _seeking, _found;
    /// <summary>Programas e drivers, no intervalo das Configurações. Quem procura é o aplicativo, sem janela e sem pressa. Aqui só se decide a hora e se avisa, uma vez por procura. Nada é instalado.</summary>
    private static void News(UserPrefs prefs, long now)
    {
        if (_found)
        {
            _found = false; if (Lookup.Notice(Lookup.Load().Latest().Count(Ignored())) is not var (text, place)) return;
            _go = place; Tray(1, "Atualizações para o seu PC", text); return;
        }
        // Os primeiros minutos são do Windows e dos programas da pessoa. Antes da configuração inicial, ela ainda não viu a escolha
        if (_seeking || _args.Contains("--dev") || prefs.Setup == false || now - Began < 10 * 60_000 || _lastNews != 0 && now - _lastNews < 10 * 60_000) return;
        _lastNews = now; var exe = Path.Combine(AppContext.BaseDirectory, "Lastro.exe");
        if (!Lookup.Due(prefs.LookEvery, Lookup.Load(), DateTime.UtcNow) || !File.Exists(exe)) return;
        _seeking = true;
        _ = Task.Run(async () =>
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, Lookup.Word) { UseShellExecute = false, CreateNoWindow = true }); if (p is null) return;
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(12)); _found = p.ExitCode == 0; } catch (TimeoutException) { p.Kill(true); }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            finally { _seeking = false; }
        });
    }
    /// <summary>Os que a pessoa mandou ignorar na tela de programas.</summary>
    private static string[] Ignored()
    {
        try { using var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "atualizacoes.json"))); return d.RootElement.TryGetProperty("Ignored", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.Array ? [.. l.EnumerateArray().Select(x => x.GetString() ?? "")] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return []; }
    }

    private static long _lastNet;
    /// <summary>Avisa quando um programa usa a internet pela primeira vez. Na primeira vez que roda, só aprende quem já usava.</summary>
    private static async Task Newcomers(long now)
    {
        if (_lastNet != 0 && now - _lastNet < 60_000) return;
        _lastNet = now;
        var known = PlanRules.KnownOnline(); var to = DateTimeOffset.UtcNow;
        var apps = (await _pipe.AskAsync<NetAppsReply>(Op.NetApps, new RangeRequest(to.AddDays(known is null ? -90 : -1).ToUnixTimeMilliseconds(), to.ToUnixTimeMilliseconds()))).Apps.Where(a => a.Total > 0).Select(a => a.Name).Distinct().ToArray();
        var fresh = apps.Except(known ?? []).ToArray();
        if (fresh.Length == 0 && known is not null || !PlanRules.KnowOnline([.. (known ?? []).Union(apps)]) || known is null) return;
        _go = "Bloquear internet";
        Tray(1, "Primeira vez na internet", fresh.Length == 1 ? $"{fresh[0]} usou a internet pela primeira vez." : $"{fresh.Length} programas usaram a internet pela primeira vez: {string.Join(", ", fresh.Take(3))}{(fresh.Length > 3 ? " e outros" : "")}.");
    }

    private static long _hotSince, _lastHot = -86_400_000, _lastDisk;
    private static readonly Dictionary<string, DateTime> LowDisk = [];

    /// <summary>Só o que a pessoa ligou. Calor precisa durar 1 min, para um pico não virar aviso.</summary>
    private static void Alerts(UserPrefs p, LiveReply l, long now)
    {
        if (p.GpuAlertC <= 0 || l.GpuC is not { } c || c < p.GpuAlertC) _hotSince = 0;
        else if (_hotSince == 0) _hotSince = now;
        else if (now - _hotSince >= 60_000 && now - _lastHot >= 30 * 60_000) { _lastHot = now; Tray(1, "Placa de vídeo quente", $"Está a {TemperatureDisplay.Format(c, p.Fahrenheit)}, há 1 minuto em {TemperatureDisplay.Format(p.GpuAlertC, p.Fahrenheit)} ou mais."); }

        if (p.DiskAlertPct <= 0 || _lastDisk != 0 && now - _lastDisk < 10 * 60_000) return;
        _lastDisk = now;
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (d is not { DriveType: DriveType.Fixed, IsReady: true } || d.TotalSize == 0 || 100.0 * d.TotalFreeSpace / d.TotalSize >= p.DiskAlertPct || LowDisk.GetValueOrDefault(d.Name) == DateTime.Today) continue;
                LowDisk[d.Name] = DateTime.Today;
                Tray(1, $"Pouco espaço em {d.Name[..2]}", $"Restam {d.TotalFreeSpace / 1e9:0} GB livres de {d.TotalSize / 1e9:0} GB.");
                return; // um por vez
            }
            catch (IOException) { }
    }

    /// <summary>Um aviso por acontecimento. Com jogo em tela cheia, o aviso espera: a proteção já agiu no serviço.</summary>
    private static void Heat(ThermalLive h, AgentState s)
    {
        var now = h.Alerts.Where(a => !a.Silenced).Select(a => (Key: $"a{a.Rule}{a.SinceUtcMs}", Title: "Alerta de temperatura ou ventoinha", a.Text))
            .Concat(h.Controls.Where(c => c.Mode == Lastro.Core.Thermal.ChannelState.Fault).Select(c => (Key: "f" + c.Key, Title: $"{c.Alias ?? c.Name} precisa de atenção", Text: c.Note ?? "O Lastro não conseguiu comandar esta ventoinha."))).ToArray();
        Told.RemoveWhere(k => now.All(x => x.Key != k));
        if (s.FullScreen || s.Locked || now.FirstOrDefault(x => !Told.Contains(x.Key)) is not { Key: not null } n) return;
        Told.Add(n.Key); _go = n.Key[0] == 'a' ? "Temperaturas" : "Ventoinhas";
        Tray(1, n.Title, n.Text);
    }

    // Uma notificação por queda, mesmo que o agente reinicie
    private static bool AlreadyTold(long id)
    {
        var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lastro", _args.Contains("--dev") ? "avisado.dev" : "avisado");
        try
        {
            if (File.Exists(f) && File.ReadAllText(f) == id.ToString()) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, id.ToString());
        }
        catch (IOException) { }
        return false;
    }

    private static AgentState State()
    {
        var li = new LastInput { Size = 8 };
        GetLastInputInfo(ref li);
        var idle = unchecked((uint)Environment.TickCount - li.Time);
        var w = GetForegroundWindow();
        GetWindowThreadProcessId(w, out var pid);
        // Aplicativo da loja: a moldura é de outro processo, o conteúdo é uma janela filha
        if (IsFrame(w)) EnumChildWindows(w, (child, _) => { GetWindowThreadProcessId(child, out var p); if (p == pid) return true; pid = p; return false; }, 0);
        var full = false;
        if (w != 0 && w != GetShellWindow() && GetWindowRect(w, out var r) && ClassOf(w) is not ("WorkerW" or "Progman"))
        {
            var mi = new MonitorInfo { Size = 40 };
            full = GetMonitorInfoW(MonitorFromWindow(w, 2), ref mi) && r.L <= mi.M.L && r.T <= mi.M.T && r.R >= mi.M.R && r.B >= mi.M.B;
        }
        return new(idle, _locked, full, pid, pid > 0 ? Identity.Created(pid) ?? 0 : 0);
    }
    private static bool IsFrame(nint w) => ClassOf(w) == "ApplicationFrameWindow";
    private static string ClassOf(nint w) { var b = new char[128]; return new(b, 0, GetClassNameW(w, b, 128)); }

    private static void Menu()
    {
        var m = CreatePopupMenu();
        void Text(string s) => Item(m, 3, 0, s); // só leitura
        if (_problem) Text("O gravador não está respondendo");
        else if (_paused) Text("Coleta pausada");
        else if (_live is { CpuW: { } c, GpuW: { } g } l)
        {
            Text($"{c + g:0} W em CPU e GPU");
            Text($"GPU {TemperatureDisplay.Format(l.GpuC, UserPrefs.Now.Fahrenheit)} · ↓ {l.RxMbit:0.0} Mbit/s");
        }
        Item(m, 0x800, 0, null);
        if (_pending is not null) Item(m, 0, 4, "Responder: o que você viu na queda?");
        Item(m, 0, 1, "Abrir o Lastro");
        Item(m, 0, 6, "Temperaturas e ícones da bandeja");
        // Só perfis que a pessoa já ativou na tela: ali ela viu o que cada um comanda
        var ready = _problem || _heat is not { Control: null } ? [] : _profiles.Where(r => r.ApprovedUtcMs is not null).GroupBy(r => r.Profile).Select(g => g.MaxBy(r => r.Revision)!).OrderBy(r => r.Name).Take(20).ToArray();
        if (ready.Length > 0)
        {
            var sub = CreatePopupMenu();
            for (var i = 0; i < ready.Length; i++)
            {
                var r = ready[i];
                Item(sub, r.Active ? 8 : 0, 100 + i, r.Name.Replace("&", "&&"));
            }
            Item(m, 0x10, sub, "Perfil das ventoinhas");
        }
        if (_heat?.Controls.Any(x => x.Mode is Lastro.Core.Thermal.ChannelState.Manual or Lastro.Core.Thermal.ChannelState.Curve or Lastro.Core.Thermal.ChannelState.Armed or Lastro.Core.Thermal.ChannelState.Fault) == true) Item(m, 0, 5, "Devolver as ventoinhas ao automático");
        Item(m, _problem ? 3 : 0, 2, _paused ? "Voltar a gravar" : "Pausar por 1 h");
        Item(m, 0x800, 0, null);
        Item(m, 0, 3, "Fechar o Lastro por completo");
        SetMenuDefaultItem(m, 1, 0);
        GetCursorPos(out var p);
        SetForegroundWindow(_hwnd);
        var cmd = TrackPopupMenu(m, 0x100 | 2, p.X, p.Y, 0, _hwnd, 0);
        DestroyMenu(m);
        switch (cmd)
        {
            case 1: Open(null); break;
            case 2:
                var minutes = _paused ? 0 : 60;
                _ = Task.Run(async () => { try { await _pipe.AskAsync<bool>(Op.Pause, new PauseRequest(minutes)); _paused = minutes > 0; Tray(1); } catch (Exception) { _problem = true; } });
                break;
            case 3: Quit(); break;
            case 4: Open(_pending); break;
            case 5: Ask(p => p.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(null)), "Pedido de devolução concluído"); break;
            case 6: Open(null, "Temperaturas"); break;
            case >= 100 when cmd - 100 < ready.Length:
                Ask(p => p.AskAsync<bool>(Op.ProfileSelect, new RevisionRequest(ready[cmd - 100].Revision)), "Perfil ativado"); break;
        }
    }

    private const int WmLeave = 0x8000 + 41;
    private static volatile bool _leaving;
    /// <summary>Janela, overlay, serviço, componente de sensores e ícone, nesta ordem. O serviço devolve as ventoinhas à placa antes de parar.</summary>
    private static void Quit()
    {
        if (_leaving) return;
        if (MessageBoxW(_hwnd, Lang.Show("As ventoinhas voltam para o controle automático da placa, e o Lastro para de gravar.\n\nEle volta quando você abrir o Lastro ou entrar no Windows de novo.\n\nFechar agora?"), Lang.Show("Fechar o Lastro por completo"), 0x4 | 0x20 | 0x10000) != 6) return;
        _leaving = true;
        _ = Task.Run(async () =>
        {
            var window = Path.Combine(AppContext.BaseDirectory, "Lastro.exe");
            try
            {
                if (File.Exists(window)) { var i = new ProcessStartInfo(window) { UseShellExecute = false }; foreach (var a in _args) i.ArgumentList.Add(a); i.ArgumentList.Add("--fechar-ui"); using var p = Process.Start(i); p?.WaitForExit(6000); }
            }
            catch (System.ComponentModel.Win32Exception) { }
            if (_args.Contains("--dev") || await Leave.Service(_pipe)) { PostMessageW(_hwnd, WmLeave, 0, 0); return; }
            _leaving = false; _go = null;
            Tray(1, "O Lastro continua aberto", "O gravador não confirmou que parou. Tente de novo em um minuto.");
        });
    }

    private static void Ask(Func<PipeClient, Task> f, string done) => _ = Task.Run(async () =>
    {
        _go = "Ventoinhas";
        try { await f(_pipe); _lastStatus = _lastHeat = 0; Tray(1, "Lastro", done); }
        catch (Exception e) { Tray(1, "Não deu certo", e is ServiceError ? e.Message : "O gravador não respondeu."); }
    });

    private static void Open(long? incident, string? place = null)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Lastro.exe");
        if (!File.Exists(exe)) return;
        var i = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in _args) i.ArgumentList.Add(a);
        if (incident is { } id) { i.ArgumentList.Add("--ocorrencia"); i.ArgumentList.Add(id.ToString()); }
        if (place is not null) { i.ArgumentList.Add("--tela"); i.ArgumentList.Add(place); }
        Process.Start(i)?.Dispose();
    }

    private static void Tray(int action, string? title = null, string? text = null)
    {
        var d = new NotifyData { Size = Marshal.SizeOf<NotifyData>(), Hwnd = _hwnd, Id = 1, Flags = 1 | 2 | 4, Message = WmTray, Icon = (_paused || _problem) && _iconPaused != 0 ? _iconPaused : _icon, Tip = Lang.Show(_tip), Info = Lang.Show(text), Title = Lang.Show(title) };
        if (title is not null) d.Flags |= 0x10;
        Shell_NotifyIconW(action, ref d);
    }

    private delegate nint WndProc(nint h, int msg, nint w, nint l);
    private delegate bool EnumProc(nint h, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WndClass { public int Style; public nint Proc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public string? Menu; public string Name; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public nint Hwnd; public int Message; public nint W, L; public int Time, X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public int Size; public uint Time; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect M, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public int Size; public nint Hwnd; public int Id, Flags, Message; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public int InfoFlags; public Guid Item; public nint BalloonIcon;
    }
    [DllImport("user32")] private static extern bool SetProcessDpiAwarenessContext(nint v);
    [DllImport("user32")] private static extern bool RegisterHotKey(nint h, int id, int mods, int vk);
    [DllImport("user32")] private static extern int GetSystemMetrics(int i);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? n);
    [DllImport("user32")] private static extern nint LoadImageW(nint inst, nint id, int type, int cx, int cy, int flags);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW")] private static extern nint LoadImageFile(nint inst, string file, int type, int cx, int cy, int flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern short RegisterClassW(ref WndClass c);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessageW(string s);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint p);
    [DllImport("user32")] private static extern nint DefWindowProcW(nint h, int m, nint w, nint l);
    [DllImport("user32")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint h, string text, string title, int kind);
    [DllImport("user32")] private static extern void PostQuitMessage(int c);
    [DllImport("user32")] private static extern int GetMessageW(out Msg m, nint h, int a, int b);
    [DllImport("user32")] private static extern nint DispatchMessageW(ref Msg m);
    [DllImport("user32")] private static extern nint SetTimer(nint h, nint id, int ms, nint f);
    [DllImport("wtsapi32")] private static extern bool WTSRegisterSessionNotification(nint h, int flags);
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(int action, ref NotifyData d);
    [DllImport("user32")] private static extern bool GetLastInputInfo(ref LastInput i);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint GetShellWindow();
    [DllImport("user32")] private static extern int GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] private static extern bool EnumChildWindows(nint h, EnumProc f, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint h, [Out] char[] b, int n);
    [DllImport("user32")] private static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint h, int f);
    [DllImport("user32")] private static extern bool GetMonitorInfoW(nint m, ref MonitorInfo i);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint m, int flags, nint id, string? s);
    private static UserPrefs Prefs() { var p = UserPrefs.Refresh(); Lang.Follow(p.Language); return p; }
    private static void Item(nint m, int flags, nint id, string? s) => AppendMenuW(m, flags, id, s is null ? null : Lang.Show(s));
    [DllImport("user32")] private static extern bool SetMenuDefaultItem(nint m, int item, int byPos);
    [DllImport("user32")] private static extern bool DestroyMenu(nint m);
    [DllImport("user32")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] private static extern int TrackPopupMenu(nint m, int flags, int x, int y, int r, nint h, nint rect);
}
