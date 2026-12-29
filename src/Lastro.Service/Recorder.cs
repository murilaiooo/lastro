using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core;
using Lastro.Sources;
using Lastro.Storage;

namespace Lastro.Service;

/// <summary>O laço: a cada 2 s, uma linha bruta e um commit. Fonte que falha vira ausência, nunca zero.</summary>
public sealed partial class Recorder : IDisposable
{
    private sealed record DiskBatch(DiskReading?[] Io, NvmeHealth?[] Health);
    private sealed record EngineTimes(Dictionary<(int Pid, string Engine), long> Times);

    private readonly Store _store;
    private readonly string _backupDir;
    private readonly Action<string> _log;
    private readonly ManualResetEventSlim _stop = new();
    private readonly AutoResetEvent _writeReady = new(false);
    private readonly ConcurrentQueue<Action> _writes = new();
    private Thread? _thread;

    private readonly Isolated<CpuEnergy, CpuEnergyReading> _cpu = new("CPU", CpuEnergy.Open, d => d.Read());
    private readonly Isolated<GpuMeter, GpuReading> _gpu = new("GPU", GpuMeter.Open, d => d.Read());
    private readonly Isolated<PhysicalDisk[], DiskBatch> _disk;
    private readonly Isolated<GpuEngines, EngineTimes> _engines = new("GPU por programa", () => new GpuEngines(), d => new(d.Read()));
    private readonly PhysicalNetwork _net = new();
    private readonly ProcessList _processes = new();
    private readonly CoreLoad _cores = new();
    private readonly Lock _coreLock = new();
    private CpuClock? _clock;
    private bool _clockTried;
    private (long At, float[]? Cores, double? Ghz) _coreNow;
    private bool _processesOk, _netOk;
    private volatile bool _wantHealth;

    private long _boot, _offset;
    private int _epoch;
    private MinuteEngine _engine = null!;
    private int _gpuOpened;
    private long[] _components = [];
    private DiskReading?[] _lastIo = [];
    private Dictionary<(int, long), ProcessReading> _lastProc = [];
    private Dictionary<(int Pid, string Engine), long>? _lastEngines;

    private long _nextGpu, _nextApps, _nextTemp, _nextMinute, _nextHealth, _nextDay, _awaySince;
    private Task? _backup;
    private Task<(List<WinEvent> Events, long Last, List<WinEvent> AppEvents, long AppLast)>? _events;
    private long _lastAppRecord;
    private long _nextEvents, _lastRecord, _unresolvedUntil;

    private readonly Lock _agentLock = new();
    private AgentState? _agent;
    private long _agentAt = long.MinValue / 2;
    private readonly Dictionary<(int, long), ProcessLabel> _labels = [];
    private readonly Dictionary<(int, long), long> _gone = [];
    private long _nextNet, _rawMs;
    private readonly Dictionary<string, (long Id, string Kind)> _apps = [];
    private readonly Dictionary<long, HashSet<string>> _images = [];
    private int _ownerSession = -1;
    private readonly Dictionary<string, (long Id, string Kind)> _byImage = new(StringComparer.OrdinalIgnoreCase);

    private long _pausedUntil, _pauseFrom;
    private long _lateMax, _commitMax, _selfCpu, _selfWritten;
    private long _nextMem, _lastMem, _nextRollUp, _nextVolume;
    private readonly long _writtenFrom = SelfIo.WrittenB(), _startedAt = Environment.TickCount64;
    private volatile ServiceSettings _settings = new();
    private readonly AppNetwork _appNet;
    private long _netWatchedAt = long.MinValue / 2;
    private volatile NetNowReply _netNow = new(0, false, null, [], false);
    private StatusReply _status = new([], 0, null, null, 0, 0, 0, 0, false, null, null);
    private string? _backupNote;
    /// <summary>O que aconteceu com o histórico ao abrir. Fica à vista até a próxima cópia boa.</summary>
    public string? Note { init => _backupNote = value; }
    private long _selfCpuAt;

    /// <param name="session">Nome da sessão de rede por aplicativo. O instalado e o de desenvolvimento usam nomes diferentes.</param>
    /// <param name="trace">Troca a fonte de rede por aplicativo em teste.</param>
    public Recorder(Store store, string backupDir, Action<string> log, string session, Func<NetLedger, INetworkTrace>? trace = null, ThermalHost? thermal = null, FrameMonitor? frames = null)
    {
        (_store, _backupDir, _log, _thermal) = (store, backupDir, log, thermal);
        _appNet = new(trace ?? (l => new NetworkTrace(l, session)));
        _session = trace is null ? session : null;
        _frames = frames ?? FrameMonitor.Installed(log);
        _disk = new("Discos", PhysicalDisk.All, d => new([.. d.Select(x => x.Read())], _wantHealth ? [.. d.Select(x => x.Health())] : new NvmeHealth?[d.Length]),
            static disks => { foreach (var disk in disks) disk.Dispose(); });
    }

    private readonly string? _session;
    private readonly FrameMonitor _frames;
    private double? _gpuUtil; private volatile bool _gpuAsleep;
    private (long At, Core.Machine.BatteryState? Battery) _battery = (long.MinValue / 2, null); private readonly Lock _batteryLock = new(); private bool _portable = Laptop.Portable;
    /// <summary>O que a tela mostra e o banco não guarda: bateria, placa de vídeo dormindo e se o PC é portátil.</summary>
    public LiveReply Extra(LiveReply live)
    {
        lock (_batteryLock)
        {
            if (Environment.TickCount64 - _battery.At > 5000) _battery = (Environment.TickCount64, Laptop.Battery());
            return live with { Battery = _battery.Battery, GpuAsleep = _gpuAsleep, Portable = _portable };
        }
    }
    public FramesLive FramesLive(bool graph) => _frames.Live(graph);
    public DestReply Destinations(Store db, RangeRequest q)
    {
        var s = _settings;
        var why = !s.Destinations ? null : !s.NetByApp ? "Precisa da rede por aplicativo ligada" : _appNet.Ledger.Dest?.Error ?? (_appNet.Running ? null : _appNet.Error ?? "Ligando");
        return db.Destinations(q, s.Destinations && s.NetByApp, why);
    }

    public BenchReply ToggleBench(int seconds) { var r = _frames.ToggleBench(seconds); if (r.Started) _benchCtx = null; return r; }

    /// <summary>Primeira e última leitura dos contadores durante a medição: energia e CPU médias saem da diferença.</summary>
    private sealed class BenchContext
    {
        public Sample? First, Last;
        public long? GpuCMax;
        public double GpuUtilSum; public int GpuUtilN;
        public void Add(Sample s)
        {
            First ??= s; Last = s;
            if (s.GpuC is { } c) GpuCMax = Math.Max(GpuCMax ?? c, c);
            if (s.GpuUtil is { } u) { GpuUtilSum += u; GpuUtilN++; }
        }
    }
    private BenchContext? _benchCtx;
    private long _nextInsight;

    private void SaveBench(Lastro.Core.Frames.BenchRun b, long t1)
    {
        var ctx = _benchCtx; _benchCtx = null;
        double? cpuW = null, gpuW = null, cpuPct = null;
        if (ctx is { First: { } a, Last: { } z } && z.Clock.InterruptMs > a.Clock.InterruptMs)
        {
            var dt = (z.Clock.InterruptMs - a.Clock.InterruptMs) / 1000.0;
            if (a.CpuPwh is { } p0 && z.CpuPwh is { } p1 && p1 >= p0) cpuW = (p1 - p0) * 3600e-12 / dt;
            if (a.GpuMj is { } m0 && z.GpuMj is { } m1 && m1 >= m0) gpuW = (m1 - m0) / 1000.0 / dt;
            if (a.SysIdle100ns is { } i0 && z.SysIdle100ns is { } i1 && a.SysTotal100ns is { } s0 && z.SysTotal100ns is { } s1 && s1 > s0) cpuPct = Math.Clamp(100 * (1 - (double)(i1 - i0) / (s1 - s0)), 0, 100);
        }
        var f = b.Summary();
        var row = new BenchRow(0, b.AppId, b.Name, b.StartUtcMs, b.StartUtcMs + (long)f.DurationMs, f, cpuW + gpuW, cpuW, gpuW, ctx?.GpuCMax, ctx is { GpuUtilN: > 0 } c ? c.GpuUtilSum / c.GpuUtilN : null, cpuPct, b.Timeline(), null);
        var t0 = PcTime.Key(_boot, b.StartMs);
        _store.SaveBench(row, t0, Math.Max(t0, t1), _epoch);
        _log($"Medição de benchmark gravada: {b.Name}, {f.Frames} quadros, {f.AvgFps:0.0} FPS médio.");
    }
    public Store Store => _store;
    public StatusReply Status => _status with { Sources = [.. _status.Sources, new("Rede por aplicativo", NetWhy is null, NetWhy ?? "Lendo"), .. _thermal?.Sources ?? [], _frames.Source(), new("Uso", Environment.TickCount64 - _agentAt < 10_000, Environment.TickCount64 - _agentAt < 10_000 ? "Lendo" : "O ícone da bandeja não está aberto")], Paused = Paused, PausedUntilUtcMs = Paused ? _pausedUntil : null, BackupNote = _backupNote, PendingIncident = _store.PendingIncident(Now) };
    /// <summary>Por que a rede por aplicativo não está lendo. Nulo quando está.</summary>
    private string? NetWhy => !_settings.NetByApp ? "Desligada nas configurações" : !_processesOk ? "A lista de programas não respondeu" : _netWhy;
    private volatile string? _netWhy = "Ligando";
    public bool Paused => _pausedUntil > Now;
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public void Start()
    {
        _thread = new(Loop) { Name = "Gravador", IsBackground = true };
        _thread.Start();
    }

    // Configurações --------------------------------------------------------------------
    public ServiceSettings Settings => _settings;
    private int IdleMs => _settings.IdleMinutes * 60_000;

    private void LoadSettings()
    {
        try { if (_store.Setting("coleta") is { } j && JsonSerializer.Deserialize<ServiceSettings>(j) is { Valid: true } s) { _settings = s; _store.DestDays = s.DestDays; } }
        catch (JsonException e) { _log("Configurações ilegíveis, vale o padrão: " + e.Message); }
        _store.IdleAfterMs = IdleMs;
    }

    public Task<bool> SaveSettings(ServiceSettings s)
    {
        if (!s.Valid) throw new ArgumentException("Valor fora do limite.");
        return WriteAsync(db =>
        {
            var old = _settings;
            db.SetSetting("coleta", JsonSerializer.Serialize(s));
            // A regra de "em uso" mudou: fica no histórico, porque os números de antes usam a antiga
            if (old.IdleMinutes != s.IdleMinutes) db.AddChange(Now, "lastro/espera", $"{old.IdleMinutes} min", $"{s.IdleMinutes} min");
            _settings = s;
            _store.DestDays = s.DestDays;
            _store.IdleAfterMs = _engine.Idle = IdleMs;
            return true;
        });
    }

    public Task<bool> EditApp(AppEditRequest r)
    {
        var name = r.Name is null ? null : new string([.. r.Name.Where(c => !char.IsControl(c)).Take(80)]).Trim();
        if (name is "" || r.Kind is not (null or "app" or "game" or "ai" or "system")) throw new ArgumentException("Nome ou tipo inválido.");
        return WriteAsync(db =>
        {
            var ok = db.EditApp(r.Id, name, r.Kind);
            if (ok && r.Kind is { } kind) foreach (var k in _apps.Where(a => a.Value.Id == r.Id).Select(a => a.Key).ToArray()) _apps[k] = (r.Id, kind);
            _byImage.Clear();
            return ok;
        });
    }

    /// <summary>Núcleos e clock só são lidos quando alguma tela pede.</summary>
    public (float[]? Cores, double? Ghz) CoresNow()
    {
        lock (_coreLock)
        {
            if (Environment.TickCount64 - _coreNow.At < 900) return (_coreNow.Cores, _coreNow.Ghz);
            if (!_clockTried) { _clockTried = true; try { _clock = new(); } catch (Exception e) { _log("Clock da CPU: " + e.Message); } }
            _coreNow = (Environment.TickCount64, _cores.Read(), _clock?.Read());
            return (_coreNow.Cores, _coreNow.Ghz);
        }
    }

    /// <summary>Velocidade de agora por aplicativo. Pedir acelera a entrega do Windows por 10 s.</summary>
    public NetNowReply NetNow() { Interlocked.Exchange(ref _netWatchedAt, Environment.TickCount64); return Paused ? new(0, false, "A gravação está pausada", [], false) : _netNow is { Ok: true } n && Math.Abs(Now - n.UtcMs) > 6000 ? new(n.UtcMs, false, "Aguardando leitura", [], false) : _netNow; }

    /// <summary>Escritas pedidas pelo pipe rodam na thread do gravador, a única que escreve.</summary>
    public async Task<T> WriteAsync<T>(Func<Store, T> f)
    {
        if (_stop.IsSet) throw new InvalidOperationException("O gravador está encerrando.");
        var deadline = Environment.TickCount64 + 13_000;
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _writes.Enqueue(() =>
        {
            try
            {
                if (_stop.IsSet || Environment.TickCount64 >= deadline) throw new TimeoutException("O pedido expirou antes de ser executado.");
                T r = default!;
                _store.Transaction(() => r = f(_store));
                done.SetResult(r);
            }
            catch (Exception e) { done.SetException(e); }
        });
        _writeReady.Set();
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(14));
    }

    private long _watchedAt = long.MinValue / 2;
    /// <summary>Uma tela vai ler: os minutos que esperavam vão já ao banco, e por 30 s cada um vai assim que fecha.</summary>
    public async Task Fresh()
    {
        Interlocked.Exchange(ref _watchedAt, Environment.TickCount64);
        if (!_store.MinutesWaiting) return;
        try { await WriteAsync(db => { db.FlushMinutes(); return true; }); } catch (TimeoutException) { /* o gravador está ocupado: a tela mostra o que há */ }
    }

    // Agente ------------------------------------------------------------------------
    public void Agent(AgentState s) { lock (_agentLock) { _agent = s; _agentAt = Environment.TickCount64; } }

    public void Identify(AgentIdentity i)
    {
        lock (_agentLock)
            foreach (var l in i.Labels.Take(500))
                if (l.Key.Length is > 0 and < 600 && l.Name.Length < 200 && l.Kind is "app" or "game" or "ai" or "system") _labels[(l.Pid, l.CreateTime)] = l;
    }

    private (UseState State, bool FullScreen, (int, long) Foreground) Presence()
    {
        AgentState? a; long age;
        lock (_agentLock) { a = _agent; age = Environment.TickCount64 - _agentAt; }
        if (a is null || age > 10_000) return (SystemLoad.AnyActiveSession() ? UseState.AgentLost : UseState.NoSession, false, default);
        var fg = (a.Pid, a.CreateTime);
        if (a.Locked) return (UseState.Locked, false, fg);
        if (a.IdleMs + age < IdleMs) return (UseState.Input, a.FullScreen, fg);
        return (a.FullScreen && AppOf(fg)?.Kind == "game" ? UseState.Present : UseState.NoInput, a.FullScreen, fg);
    }

    private string NameOf((int, long) process) { lock (_agentLock) return _labels.TryGetValue(process, out var l) ? l.Name : "jogo"; }

    private (long Id, string Kind)? AppOf((int, long) process)
    {
        ProcessLabel? l;
        lock (_agentLock) _labels.TryGetValue(process, out l);
        if (l is null) return null;
        var a = App(l.Key, l.Image, l.Name, l.Kind);
        if (_learned.Add((l.Image, a.Id)) && !SharedRuntimes.Images.Contains(l.Image)) _store.LearnImage(l.Image, a.Id);
        return a;
    }
    private readonly HashSet<(string Image, long App)> _learned = [];
    private readonly Dictionary<int, bool> _sessions = [];
    /// <summary>Conta dona do Lastro. Nula em teste.</summary>
    public System.Security.Principal.SecurityIdentifier? Owner { get; init; }
    /// <summary>O ícone da bandeja está fechado, e a sessão é da pessoa.</summary>
    private bool Alone(int session)
    {
        lock (_agentLock) if (Environment.TickCount64 - _agentAt < 60_000) return false;
        if (Owner is null) return false;
        if (!_sessions.TryGetValue(session, out var mine)) _sessions[session] = mine = SystemLoad.IsSessionOf(session, Owner);
        return mine;
    }

    private (long Id, string Kind) App(string key, string image, string name, string kind)
    {
        if (!_apps.TryGetValue(key, out var a)) { var id = _store.AppId(key, image, name, kind); _apps[key] = a = (id, _store.AppKind(id)); }
        if (!_images.TryGetValue(a.Id, out var set)) _images[a.Id] = set = [];
        set.Add(image);
        return a;
    }

    /// <summary>Vale já para o que está aberto: o tipo guardado na memória também muda, senão os destinos dele continuariam sendo gravados até reiniciar.</summary>
    public Task<bool> MakePrivate(long appId, bool erase) => WriteAsync(db =>
    {
        db.MakePrivate(appId, ImagesOf(appId), erase);
        foreach (var k in _apps.Where(a => a.Value.Id == appId).Select(a => a.Key).ToArray()) _apps[k] = (appId, "private");
        _byImage.Clear();
        return true;
    });

    public string[] ImagesOf(long appId) => _images.TryGetValue(appId, out var s) ? [.. s] : [];

    private (long Id, string Kind) AppFor(ProcessReading p)
    {
        if (AppOf((p.Pid, p.CreateTime)) is { } known) return known;
        if (p.Session == 0)
        {
            var n = System.IO.Path.GetFileNameWithoutExtension(p.Image);
            return n.ToLowerInvariant() is "svchost" or "system" or "registry" or "memory compression" or "memcompression" or "smss" or "csrss" or "wininit" or "services" or "lsass" or "fontdrvhost" or "secure system"
                ? App("windows", p.Image, "Serviços do Windows", "service")
                : App("servico:" + p.Image.ToLowerInvariant(), p.Image, n, "service");
        }
        // Da sessão da pessoa, mas o Windows não deixa o agente abrir
        switch (p.Image.ToLowerInvariant())
        {
            case "dwm.exe": return App("windows:dwm.exe", p.Image, "Gerenciador de janelas do Windows", "system");
            case "csrss.exe" or "winlogon.exe" or "fontdrvhost.exe": return App("windows-sessao", p.Image, "Windows", "system");
        }
        // Sem o ícone da bandeja ninguém informa o nome bonito: vale o que já se sabe desta imagem, ou o nome do arquivo
        if (Alone(p.Session))
        {
            if (!_byImage.TryGetValue(p.Image, out var known2))
                _byImage[p.Image] = known2 = _store.AppOfImage(p.Image) is { } id ? (id, _store.AppKind(id)) : App("imagem:" + p.Image.ToLowerInvariant(), p.Image, System.IO.Path.GetFileNameWithoutExtension(p.Image), "app");
            return known2;
        }
        if (_byImage.Count > 0) { _byImage.Clear(); _sessions.Clear(); }
        return _ownerSession >= 0 && p.Session != _ownerSession ? App("outra-conta", "", "Outra conta", "other_account") : App("nao-identificado", "", "Não identificado", "unidentified");
    }

    // Início ---------------------------------------------------------------------------
    private void Begin()
    {
        var now = Clock.Now();
        _offset = now.UtcMs - now.InterruptMs;
        var from = Environment.TickCount64;
        LoadSettings();
        // As ventoinhas não esperam o histórico: ler eventos e consertar partidas antigas pode levar segundos num disco lento
        ThermalBegin(now.UtcMs);
        _processesOk = _processes.MatchesDocumentedApi();
        if (!_processesOk) _log("A lista de processos não bateu com a API documentada. Fonte desligada.");
        var gpu = _gpu.Read(5000);
        _disk.Read(5000);
        var disks = _disk.Device ?? [];
        var (events, last) = ReadSystem(_store.Bookmark(EventLogSource.Channel));
        _lastRecord = last;
        // O log Application chegou na 1.4: na primeira vez traz o histórico que o Windows ainda guarda
        var (appEvents, appLast) = ReadApplication(_store.Bookmark(EventLogSource.AppChannel));
        _lastAppRecord = appLast;

        _store.Transaction(() =>
        {
            var first = _store.IsEmpty;
            if (first)
            {
                _store.AddEvents(EventLogSource.Channel, last, events, null, 0);
                _store.ImportBoots(_offset);
            }
            _boot = _store.EnsureBoot(Clock.BootNumber(), now);
            if (!first) _store.AddEvents(EventLogSource.Channel, last, events, _boot, _offset);
            _store.AddEvents(EventLogSource.AppChannel, appLast, appEvents, _boot, _offset);
            var maxW = (_gpu.Device?.MaxLimitMw ?? 600_000) * 1.5 / 1000;
            _store.RepairDeadBoots(_boot, maxW);
            _store.ResolveEnds(_boot);
            _epoch = _store.EnsureEpoch(PcTime.Key(_boot, now.InterruptMs), now.UtcMs, Inventory.Read(gpu is null ? null : _gpu.Device, disks));
            _engine = _store.Resume(_boot, maxW);
            _components = [.. disks.Select(d => _store.Component(d.Nvme ? "nvme" : "sata", d.Model + d.Serial, d.Model, now.UtcMs))];
        });
        if (_session is not null && !_settings.NetByApp) NetworkTrace.StopOrphan(_session);
        _gpuOpened = _gpu.Opened;
        _unresolvedUntil = now.InterruptMs + 15 * 60_000;
        _nextDay = now.InterruptMs + 86_400_000;
        _nextHealth = now.InterruptMs;
        _log($"Gravando. Partida {_boot}, época {_epoch}, {events.Count} eventos novos. Pronto em {(Environment.TickCount64 - from) / 1000.0:0.0} s.");
    }

    private void Loop()
    {
        try { Begin(); }
        catch (Exception e) { _log("Falha ao começar: " + e); if (Store.Broken(e)) Store.Suspect(_store.Path); Failed?.Invoke(e); return; }
        var due = Environment.TickCount64;
        while (!_stop.IsSet)
        {
            var late = Environment.TickCount64 - due;
            try
            {
                while (_writes.TryDequeue(out var w)) w();
                if (!Paused) Tick(late);
                else if (_pauseFrom == 0) { _pauseFrom = Clock.Now().InterruptMs; CloseNet(); }
                if (Paused) { _thermal?.Snapshots.Clear(); _thermalFrames.Clear(); }
            }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 11 or 26)
            {
                _log("O banco está corrompido: " + e.Message);
                Store.Suspect(_store.Path); // na volta, o arquivo é conferido inteiro e trocado pela cópia
                Failed?.Invoke(e);
                return;
            }
            catch (Exception e) { _log("Volta perdida: " + e); }
            due = Math.Max(due + MinuteEngine.CadenceMs, Environment.TickCount64 - MinuteEngine.CadenceMs);
            // O pipe acorda o gravador quando há trabalho; repouso não exige polling.
            while (!_stop.IsSet && due - Environment.TickCount64 is > 0 and var wait)
            {
                if (!_writeReady.WaitOne((int)wait) || _stop.IsSet) break;
                while (_writes.TryDequeue(out var w)) w();
            }
        }
        CloseNet();
        try { _store.Transaction(() => { _store.Add(_boot, _engine.Flush()); ThermalStore(Now); _store.ThermalFlush(); _store.FlushRollUp(); }); ThermalCommitted(); } catch (Exception e) { _log("Falha ao fechar o último minuto: " + e.Message); }
        _log("Parado.");
    }

    public event Action<Exception>? Failed;

    // Uma volta ----------------------------------------------------------------------------
    private void Tick(long late)
    {
        var clock = Clock.Now();
        var ms = clock.InterruptMs;
        var t = PcTime.Key(_boot, ms);
        var (state, full, fg) = Presence();
        var app = AppOf(fg);
        var game = full && app?.Kind == "game";
        // Jogo marcado, ou aplicativo comum em tela cheia usando a placa de vídeo como um jogo (jogo fora das lojas, projeto próprio)
        var measure = app is { Kind: "game" } || full && app is { Kind: "app" } && _gpuUtil >= 50;
        var frameMinutes = _frames.Step(measure && app is { } g ? (fg.Item1, g.Id, NameOf(fg)) : null, ms, clock.UtcMs);
        if (state is UseState.Input or UseState.Present) _awaySince = 0; else if (_awaySince == 0) _awaySince = ms;
        var away = _awaySince > 0 && ms - _awaySince > 600_000;

        var gpuDue = ms >= _nextGpu;
        if (gpuDue) _nextGpu = ms + (game ? 5000 : away ? 10_000 : _gpu.Device?.CadenceMs ?? 2000) - 500;
        _wantHealth = ms >= _nextTemp;
        var temp = _wantHealth;
        if (temp) _nextTemp = ms + (away ? 60_000 : 30_000) - 500;
        var deadline = Environment.TickCount64 + 500;
        var cpuPending = _cpu.TryBeginRead();
        var gpuPending = gpuDue && _gpu.TryBeginRead();
        var diskPending = _disk.TryBeginRead();
        int Remaining() => (int)Math.Max(0, deadline - Environment.TickCount64);
        var cpu = cpuPending ? _cpu.EndRead(Remaining()) : null;
        var gpu = gpuPending ? _gpu.EndRead(Remaining()) : null;
        if (gpu is not null) (_gpuUtil, _gpuAsleep) = (gpu.Util, gpu.Asleep);
        var disk = diskPending ? _disk.EndRead(Remaining()) : null;
        var net = _net.Read(ms);
        _netOk = net is not null;
        var watching = Environment.TickCount64 - Interlocked.Read(ref _netWatchedAt) < 10_000;
        // Destinos ligados ou desligados: a sessão de rede recomeça com ou sem os nomes do DNS
        var dest = _settings.NetByApp && _settings.Destinations;
        if (dest != _appNet.Ledger.Dest is not null) { _appNet.Ledger.Dest = dest ? new() : null; _appNet.Close(); }
        if (_appNet.Step(_settings.NetByApp && _processesOk, ms, clock.UnbiasedMs, net, watching)) _nextApps = 0; // acabou de ligar: lê já a lista de processos
        _netWhy = _appNet.Running ? null : _appNet.Error ?? "Ligando";
        var sys = SystemLoad.Read();

        var flags = (game ? SampleFlags.Game : 0) | (full ? SampleFlags.FullScreen : 0);
        long? busy = null, busyId = null, read = null, write = null;
        if (disk is not null && disk.Io.Length == _components.Length && disk.Io.All(d => d is not null))
        {
            read = disk.Io.Sum(d => d!.Value.ReadB);
            write = disk.Io.Sum(d => d!.Value.WriteB);
            for (var i = 0; i < disk.Io.Length && _lastIo.Length == disk.Io.Length; i++)
                if (_lastIo[i] is { } p && disk.Io[i]!.Value is var d && d.Query100ns > p.Query100ns && Math.Clamp(1000 - (d.Idle100ns - p.Idle100ns) * 1000 / (d.Query100ns - p.Query100ns), 0, 1000) is var pm && !(busy >= pm)) (busy, busyId) = (pm, _components[i]);
            _lastIo = disk.Io;
        }
        var temps = temp ? disk?.Health.Where(h => h is not null).Select(h => (long?)h!.TempC).ToArray() ?? [] : [];

        var s = new Sample
        {
            Clock = clock, EpochId = _epoch, State = state, Flags = flags,
            CpuPwh = cpu?.Pwh, CpuSrc100ns = cpu?.T100ns,
            GpuMj = gpu?.Mj, GpuMw = gpu?.Mw, GpuC = gpu?.C, GpuUtil = gpu?.Util, GpuFan = gpu?.Fan, GpuPstate = gpu?.Pstate, GpuClkMhz = gpu?.Mhz, GpuThr = gpu?.Throttle, VramMib = gpu?.VramMib,
            SysIdle100ns = sys?.Idle100ns, SysTotal100ns = sys?.Total100ns, RamMib = sys?.RamMib, CommitMib = sys?.CommitMib,
            Nvme0C = temps.ElementAtOrDefault(0), Nvme1C = temps.ElementAtOrDefault(1),
            DiskRdB = read, DiskWrB = write, DiskBusyPm = busy, DiskBusyId = busyId, RxB = net?.RxB, TxB = net?.TxB, LinkMbps = net?.LinkMbps,
        };

        List<WinEvent>? events = null, appEvents = null;
        if (_events is { IsCompleted: true } done)
        {
            if (done.IsCompletedSuccessfully) { events = done.Result.Events; _lastRecord = done.Result.Last; appEvents = done.Result.AppEvents; _lastAppRecord = done.Result.AppLast; }
            else _log("Log do Windows: " + done.Exception?.InnerException?.Message);
            _events = null;
        }
        if (_events is null && ms >= _nextEvents) { _nextEvents = ms + 10_000; var (after, appAfter) = (_lastRecord, _lastAppRecord); _events = Task.Run(() => { var (e, l) = EventLogSource.ReadAfter(after); var (a, al) = ReadApplication(appAfter); return (e, l, a, al); }); }

        var apps = ms >= _nextApps;
        var processes = apps && _processesOk ? _processes.Read() : null;
        // A primeira leitura custa segundos: espera 3 min de PC ligado. Em jogo, desligada
        var engines = apps && !game && ms > 180_000 && _settings.GpuByApp ? _engines.Read(1500)?.Times : null;

        if (processes is not null && _appNet.Running)
            _appNet.Ledger.KnownSnapshot(processes, Clock.Now().InterruptMs, DateTime.UtcNow.ToFileTimeUtc());

        _store.HoldMinutes = Environment.TickCount64 - Interlocked.Read(ref _watchedAt) < 30_000 ? 0 : 9;
        var us = _store.Transaction(() =>
        {
            var offset = clock.UtcMs - ms;
            if (Math.Abs(offset - _offset) > 50) { _store.ClockShift(_boot, clock, _offset); _offset = offset; }
            if (_gpu.Opened != _gpuOpened)
            {
                if (_gpuOpened > 0) _engine.Break(ms, "driver", "gpu");
                _gpuOpened = _gpu.Opened;
                Epoch(t, clock.UtcMs, ref s);
            }
            else if (ms >= _nextDay) { _nextDay = ms + 86_400_000; Epoch(t, clock.UtcMs, ref s); }
            if (app is { } a) s = s with { FgAppId = a.Id };
            foreach (var m in frameMinutes) _store.AddFrameMinute(m);
            if (_frames.Benching) (_benchCtx ??= new()).Add(s);
            while (_frames.TakeBench() is { } done) SaveBench(done, t);
            _store.AddRaw(_boot, s);
            _rawMs = ms;
            if (apps)
            {
                _nextApps = ms + 10_000 - 500;
                if (processes is not null)
                {
                    AppTicks(t, processes, engines);
                    if (ms >= _nextMem) AppMemory(t, ms, processes);
                }
                if (disk is not null)
                    for (var i = 0; i < Math.Min(_components.Length, disk.Io.Length); i++)
                        if (disk.Io[i] is { } d) _store.AddDiskTick(t, _components[i], d.ReadB, d.WriteB, d.Idle100ns, disk.Health[i]?.TempC);
            }
            if (temp && disk is not null && ms >= _nextHealth)
            {
                _nextHealth = ms + 6 * 3_600_000;
                for (var i = 0; i < Math.Min(_components.Length, disk.Health.Length); i++)
                    if (disk.Health[i] is { } h) _store.AddHealth(_components[i], clock.UtcMs, h.WearPct, h.WrittenB, h.ReadB, h.PowerHours, h.UnsafeStops, h.MediaErrors);
            }
            if (events is { Count: > 0 }) _store.AddEvents(EventLogSource.Channel, _lastRecord, events, _boot, _offset);
            if (appEvents is { Count: > 0 }) _store.AddEvents(EventLogSource.AppChannel, _lastAppRecord, appEvents, _boot, _offset);
            // Com a tela Rede fechada, três trechos por vez: menos gravação, e ainda antes de o minuto fechar
            if (apps && (watching || ms >= _nextNet)) { _nextNet = ms + 30_000 - 500; StoreNet(ms, false); }
            _store.Add(_boot, _engine.Add(s));
            ThermalStore(clock.UtcMs);
            if (watching) _netNow = Speeds(ms, clock.UtcMs);
            if (ms >= _nextMinute)
            {
                _nextMinute = ms + 60_000;
                if (ms < _unresolvedUntil || events is { Count: > 0 }) _store.ResolveEnds(_boot);
                // Horas, dias e limpeza juntos, de 10 em 10 min: cada um mexe nas mesmas páginas a cada vez
                if (ms >= _nextRollUp && !game)
                {
                    if (_nextRollUp > 0 && ms >= _unresolvedUntil)
                    {
                    // Antes da limpeza: a partida sai dos minutos e fica gravada
                    _store.SaveGames(clock.UtcMs, _settings.AppDays);
                    _store.Clean(clock.UtcMs, _settings.RawDays, _settings.AppDays, 15);
                    var (free, total) = Volume();
                    _store.ThermalClean(clock.UtcMs, free, total);
                    // Avisos automáticos de hora em hora: regras fixas sobre o que já foi gravado
                    if (ms >= _nextInsight)
                    {
                        _nextInsight = ms + 3_600_000;
                        try { if (_store.RunInsights(clock.UtcMs) is > 0 and var n) _log($"{n} aviso(s) novo(s)."); }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or InvalidOperationException) { _log("Avisos automáticos falharam: " + e.Message); }
                    }
                    }
                    _nextRollUp = ms + 600_000; _store.FlushRollUp();
                }
                if (ms >= _nextVolume) { _nextVolume = ms + 3 * 3_600_000; Volumes(clock.UtcMs); }
                Self(t, ms);
                if (_pauseFrom > 0) { _store.AddGap("todas", PcTime.Key(_boot, _pauseFrom), t, "paused"); _pauseFrom = 0; }
            }
        });
        ThermalCommitted(); ThermalDefault(ms);
        _lateMax = Math.Max(_lateMax, late);
        _commitMax = Math.Max(_commitMax, us);
        Backup(game, ms);
    }

    // Rede por aplicativo -----------------------------------------------------------------
    private (long Id, string Kind) AppFor(NetProcess p)
    {
        // Processo curto, que terminou antes de ganhar nome: conta para quem o abriu, como os outros subprocessos
        if (p.Session != 0)
            for (var (x, hops) = (p, 0); x is not null && hops < 5 && (hops == 0 || !x.Image.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)); (x, hops) = (x.Parent, hops + 1))
                if (AppOf((x.Pid, x.CreateTime)) is { } known) return known;
        return AppFor(new ProcessReading(p.Pid, p.CreateTime, p.Session, p.Image, 0, 0, 0, 0));
    }
    private bool Named(NetProcess p) { if (p.Session == 0 || Alone(p.Session)) return true; lock (_agentLock) return _labels.ContainsKey((p.Pid, p.CreateTime)); }

    /// <summary>Grava os trechos de 10 s que já fecharam.</summary>
    private void StoreNet(long ms, bool all)
    {
        foreach (var s in _appNet.Ledger.Take(ms, Named, all))
        {
            long vpnRx = 0, vpnTx = 0;
            var sum = new Dictionary<long, (long Rx, long Tx)>();
            var tunnel = s.Tunnel;
            foreach (var u in s.Uses)
            {
                if (AppNetwork.Carries(u, tunnel)) { vpnRx += u.RxB; vpnTx += u.TxB; continue; }
                var id = AppFor(u.Process).Id;
                var v = sum.GetValueOrDefault(id);
                sum[id] = (v.Rx + u.RxB, v.Tx + u.TxB);
            }
            _store.AddNet(PcTime.Key(_boot, s.EndMs), s, vpnRx, vpnTx, sum);
        }
        if (_appNet.Ledger.Dest is { } dest)
        {
            var hour = Now / 3_600_000 * 3_600_000;
            foreach (var u in dest.Take(ms))
            {
                // Processo que já sumiu sem nome conhecido: os bytes ficam só na conta da rede por aplicativo
                if (_appNet.Ledger.Process(u.Pid) is not { } p) continue;
                var (id, kind) = AppFor(p);
                if (kind == "private") continue;
                _store.AddDest(hour, id, u.Site, (int)u.Kind, u.RxB, u.TxB);
            }
        }
    }

    private void CloseNet()
    {
        _appNet.Close();
        if (_boot > 0 && _rawMs > 0) try { _store.Transaction(() => StoreNet(_rawMs, true)); } catch (Exception e) { _log("Rede por aplicativo, último trecho: " + e.Message); }
        _netNow = new(0, false, null, [], false);
    }

    private NetNowReply Speeds(long ms, long utc)
    {
        if (!_settings.NetByApp) return new(utc, false, "Desligada nas configurações", [], false);
        if (!_appNet.Running) return new(utc, false, _appNet.Error ?? "Ligando", [], false);
        var tunnel = _appNet.Ledger.TunnelActive(ms);
        var sum = new Dictionary<long, (double Rx, double Tx)>();
        foreach (var (p, rx, tx, viaTunnel) in _appNet.Ledger.Rates(ms, _appNet.DelayMs))
        {
            if (AppNetwork.Carries(new(p, 1, 1, viaTunnel ? 1 : 0), tunnel)) continue;
            var id = AppFor(p).Id;
            var v = sum.GetValueOrDefault(id);
            sum[id] = (v.Rx + rx, v.Tx + tx);
        }
        return new(utc, true, null, [.. sum.Select(x => new NetNowRow(x.Key, x.Value.Rx, x.Value.Tx))], tunnel);
    }

    private void Epoch(long t, long utc, ref Sample s)
    {
        var facts = Inventory.Read(_gpu.Error is null ? _gpu.Device : null, _disk.Device ?? []);
        s = s with { EpochId = _epoch = _store.EnsureEpoch(t, utc, facts) };
    }

    private void AppTicks(long t, List<ProcessReading> now, Dictionary<(int Pid, string Engine), long>? engines)
    {
        var map = now.ToDictionary(p => (p.Pid, p.CreateTime));
        lock (_agentLock)
        {
            // O nome de quem terminou fica mais 2 min: os últimos bytes dele ainda podem estar na fila
            foreach (var k in _labels.Keys)
                if (map.ContainsKey(k)) _gone.Remove(k);
                else if (!_gone.TryGetValue(k, out var at)) _gone[k] = t;
                else if (t - at > 120_000) { _labels.Remove(k); _gone.Remove(k); }
            if (_agent is { } a && map.TryGetValue((a.Pid, a.CreateTime), out var fg) && fg.Session != 0) _ownerSession = fg.Session;
        }
        var use = new Dictionary<long, (long Cpu, long Read, long Write)>();
        var appOf = new Dictionary<int, long>();
        var hadBefore = _lastProc.Count > 0;
        var newest = hadBefore ? _lastProc.Values.Max(p => p.CreateTime) : 0;
        foreach (var p in now)
        {
            var id = AppFor(p).Id;
            appOf[p.Pid] = id;
            ProcessReading before;
            if (_lastProc.TryGetValue((p.Pid, p.CreateTime), out var b)) before = b;
            else if (hadBefore && p.CreateTime > newest) before = default; // nasceu depois da última volta: tudo é deste intervalo
            else continue;
            var u = use.GetValueOrDefault(id);
            use[id] = (u.Cpu + Math.Max(0, p.Cpu100ns - before.Cpu100ns), u.Read + Math.Max(0, p.ReadB - before.ReadB), u.Write + Math.Max(0, p.WriteB - before.WriteB));
        }
        _lastProc = map;
        if (_thermal is { Simulated: false, Bench: false } th) th.Rival = now.Select(p => p.Image.ToLowerInvariant() switch { "fancontrol.exe" or "argusmonitor.exe" or "speedfan.exe" or "asusfancontrolservice.exe" or "dipawaymode.exe" or "siv.exe" => "outro programa de ventoinhas", _ => null }).FirstOrDefault(x => x is not null);

        // Motores diferentes trabalham ao mesmo tempo: vale o mais ocupado, sem somar
        Dictionary<long, long>? gpu = null;
        if (engines is not null && _lastEngines is not null)
        {
            var per = new Dictionary<(long App, string Engine), long>();
            foreach (var (k, v) in engines)
                if (appOf.TryGetValue(k.Pid, out var id) && _lastEngines.TryGetValue(k, out var old) && v > old) per[(id, k.Engine)] = per.GetValueOrDefault((id, k.Engine)) + v - old;
            gpu = per.GroupBy(x => x.Key.App).ToDictionary(x => x.Key, x => x.Max(y => y.Value));
        }
        _lastEngines = engines;

        foreach (var (id, u) in use)
        {
            var g = gpu?.GetValueOrDefault(id);
            if (u.Cpu < 10_000 && u.Read + u.Write < 1024 && g is null or 0) continue;
            _store.AddAppTick(t, id, u.Cpu / 10_000, g / 10_000, u.Read / 1024, u.Write / 1024);
        }
    }

    /// <summary>Memória privada somada por programa e quanto tempo ele esteve aberto desde a amostra anterior.</summary>
    private void AppMemory(long t, long ms, List<ProcessReading> now)
    {
        _nextMem = ms + 120_000 - 500;
        var utcNow = DateTime.UtcNow.ToFileTimeUtc();
        // Depois de suspender ou pausar, o trecho sem leitura não conta como aberto
        var span = _lastMem > 0 && ms - _lastMem < 150_000 ? ms - _lastMem : 0;
        _lastMem = ms;
        foreach (var g in now.GroupBy(p => AppFor(p).Id))
        {
            var open = Math.Min(span, Math.Max(0, (utcNow - g.Min(p => p.CreateTime)) / 10_000));
            _store.AddAppMem(t, g.Key, open, g.Sum(p => p.PrivateB) >> 20);
        }
    }

    private void Volumes(long utc)
    {
        foreach (var d in DriveInfo.GetDrives())
            try { if (d is { DriveType: DriveType.Fixed, IsReady: true }) _store.AddVolume(_store.Component("volume", d.Name, d.Name[..2], utc), Store.LocalDate(utc), d.TotalFreeSpace, d.TotalSize); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sem acesso: fica sem linha */ }
    }

    private void Self(long t, long ms)
    {
        using var me = Process.GetCurrentProcess();
        var cpu = me.TotalProcessorTime.Ticks / 10;
        var used = _selfCpuAt > 0 ? cpu - _selfCpu : 0;
        var percent = _selfCpuAt > 0 ? used / 10.0 / (ms - _selfCpuAt) : 0;
        (_selfCpu, _selfCpuAt) = (cpu, ms);
        var written = SelfIo.WrittenB();
        _store.AddSelf(t, used, me.PrivateMemorySize64 / 1024, _selfWritten > 0 ? (written - _selfWritten) / 1024 : 0, _lateMax, _commitMax);
        _selfWritten = written;
        double up = Environment.TickCount64 - _startedAt;
        double? perDay = up > 10 * 60_000 ? (written - _writtenFrom) / 1048576.0 * 86_400_000 / up : null;
        // Peça que este PC não tem não é falha
        SourceState S(string n, string? e) => new(n, e is null or ThermalHost.Resting || e.StartsWith(ThermalHost.Absent, StringComparison.Ordinal), e ?? "Lendo");
        var db = new FileInfo(_store.Path).Length + (File.Exists(_store.Path + "-wal") ? new FileInfo(_store.Path + "-wal").Length : 0);
        _status = new(
        [
            S("Energia da CPU", _cpu.Error), S("Placa de vídeo", _gpu.Error ?? (_gpuAsleep ? ThermalHost.Resting : null)), S("Discos", _disk.Error), S("Rede", _netOk ? null : "Nenhuma placa física respondeu"),
            S("Programas", _processesOk ? null : "Formato desconhecido nesta versão do Windows"), S("GPU por programa", _settings.GpuByApp ? _engines.Error : "Desligada nas configurações"),
        ], db, LastBackup(), null, percent, me.PrivateMemorySize64 / 1048576.0, _lateMax, _commitMax / 1000.0, false, null, null, perDay);
        (_lateMax, _commitMax) = (0, 0);
    }

    private long _backupCachedAt = long.MinValue / 2;
    private long? _backupCached;
    private Task? _backupObserved;
    private bool _backupWasComplete;
    private long? LastBackup()
    {
        // Não enumera o HDD a cada atualização de status. Uma cópia concluída invalida o cache.
        var now = Environment.TickCount64;
        var complete = _backup?.IsCompleted ?? false;
        if (now - _backupCachedAt < 60_000 && ReferenceEquals(_backupObserved, _backup) && _backupWasComplete == complete) return _backupCached;
        var f = Directory.Exists(_backupDir) ? Directory.GetFiles(_backupDir, "lastro-*.db").Max(StringComparer.Ordinal) : null;
        _backupCached = f is null ? null : new DateTimeOffset(File.GetLastWriteTimeUtc(f)).ToUnixTimeMilliseconds();
        _backupCachedAt = now; _backupObserved = _backup; _backupWasComplete = complete;
        return _backupCached;
    }

    private bool _backupAsked;
    public void AskBackup() { _backupAsked = true; _backupNote = "Fazendo a cópia"; }

    private void Backup(bool game, long ms)
    {
        if (_backup is { IsCompleted: false }) return;
        var due = _settings.BackupDays > 0 && !game && ms > 600_000 && _nextBackupCheck <= ms && (LastBackup() is not { } last || Now - last > _settings.BackupDays * 86_400_000L);
        if (ms >= _nextBackupCheck) _nextBackupCheck = ms + 600_000;
        if (!due && !_backupAsked) return;
        _backupAsked = false;
        _backup = Task.Run(() =>
        {
            try { _store.Backup(_backupDir, DateTime.Now, _settings.BackupKeep); _backupNote = null; _log("Cópia de segurança feita e conferida."); }
            catch (Exception e) { _backupNote = "A última cópia falhou: " + e.Message; _log(_backupNote); }
        });
    }
    private long _nextBackupCheck;

    public void Pause(int minutes) => _pausedUntil = minutes <= 0 ? 0 : Now + Math.Min(minutes, 24 * 60) * 60_000L;

    public void Dispose()
    {
        _stop.Set();
        _writeReady.Set();
        _thread?.Join(10_000);
        _backup?.Wait(30_000);
        _cpu.Dispose(); _gpu.Dispose(); _disk.Dispose(); _engines.Dispose(); _clock?.Dispose(); _frames.Dispose();
    }

    /// <summary>O log Application não pode derrubar o resto da leitura de eventos: falhou, fica para a próxima.</summary>
    /// <summary>O passado enriquece o histórico, mas a falta dele não impede de gravar: as ventoinhas e as medidas dependem do gravador de pé.</summary>
    private (List<WinEvent>, long) ReadSystem(long after)
    {
        try { return EventLogSource.ReadAfter(after); }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException) { _log("Log System: " + e.Message); return ([], after); }
    }

    private (List<WinEvent>, long) ReadApplication(long after)
    {
        try { return EventLogSource.ReadAfter(EventLogSource.AppChannel, after); }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException) { _log("Log Application: " + e.Message); return ([], after); }
    }
}
