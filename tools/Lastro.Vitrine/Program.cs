// Histórico INVENTADO para as telas da apresentação. Nada é lido do PC: nem processos, nem discos, nem eventos.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core;
using Lastro.Core.Frames;
using Lastro.Core.Thermal;
using Lastro.Service;
using Lastro.Storage;

// Uso: Lastro.Vitrine <pasta nova> [dias] [--notebook]
var dir = Path.GetFullPath(args[0]);
var days = args.Length > 1 && int.TryParse(args[1], out var asked) ? asked : 35;
var notebook = Sim.Notebook = args.Contains("--notebook");
if (Directory.Exists(dir)) Directory.Delete(dir, true);
Directory.CreateDirectory(dir);
var watch = Stopwatch.StartNew();
using var store = new Store(Path.Combine(dir, "lastro.db"));
var sim = new Sim(store);
sim.History(days);
Console.WriteLine($"{days} dias em {watch.Elapsed.TotalSeconds:0} s, {new FileInfo(store.Path).Length / 1e6:0} MB");

var me = WindowsIdentity.GetCurrent().User!;
using var thermal = new ThermalHost([("Placa simulada", () => Sim.Board(ms => sim.Load(sim.Offset + ms)))], Path.Combine(dir, "sensores"), () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - sim.Offset, true);
using var rec = new Recorder(store, Path.Combine(dir, "backup"), Console.WriteLine, "vitrine", null, thermal);
const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
object? Get(string n) => typeof(Recorder).GetField(n, F)!.GetValue(rec);
void Set(string n, object? v) => typeof(Recorder).GetField(n, F)!.SetValue(rec, v);
var store1 = typeof(Recorder).GetMethod("ThermalStore", F)!; var done = typeof(Recorder).GetMethod("ThermalCommitted", F)!;
Set("_boot", sim.Boot); Set("_offset", sim.Offset); Set("_settings", Sim.Settings); Set("_processesOk", true); Set("_netWhy", null); Set("_engine", sim.Engine);
typeof(Recorder).GetMethod("ThermalBegin", F)!.Invoke(rec, [DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()]);
using var pipe = new PipeServer(PipeClient.Development, me, me, rec, Console.WriteLine);
pipe.Start();
Console.WriteLine("PRONTO");
var writes = (ConcurrentQueue<Action>)Get("_writes")!; var ready = (AutoResetEvent)Get("_writeReady")!;
var stop = Path.Combine(dir, "parar");
var asked2 = false; var tell = 0L;
while (!File.Exists(stop))
{
    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    rec.Agent(new(1000, false, false, 1, 1));
    store.HoldMinutes = 0;
    store.Transaction(() => { sim.Tick(now - sim.Offset, false); store1.Invoke(rec, [now]); });
    done.Invoke(rec, null);
    if (Sim.New && !asked2 && thermal.Suggest() is { } p) { asked2 = true; _ = Task.Run(async () => { await rec.ActivateProfile((await rec.SaveProfile(p, "user")).Revision!.Value); Console.WriteLine("MODO " + p.Name); }); }
    if (Sim.New && Environment.TickCount64 - tell > 10_000) { tell = Environment.TickCount64; foreach (var c in thermal.Now.Channels) Console.WriteLine($"{c.D.Name}: {c.State} {c.Muted} {c.Note}"); }
    // A bateria também é inventada: a do PC que gera as telas não aparece
    var drain = (now / 1000 % 5400) / 5400.0;
    Set("_portable", notebook); Set("_battery", (long.MaxValue / 2, notebook ? new Lastro.Core.Machine.BatteryState(Math.Round(86 - 50 * drain), false, false, -(6.5 + 14 * sim.Load(now).Cpu), 91, 143, 50.9, 56, (int)(330 - 200 * drain)) : null));
    Set("_netNow", sim.NetNow(now)); Set("_coreNow", (Environment.TickCount64 + 5000, (float[]?)sim.Cores(now), (double?)(4.1 + sim.Load(now).Cpu * 1.2)));
    SourceState S(string n) => new(n, true, "Lendo");
    Set("_status", new StatusReply([S("Energia da CPU"), S("Placa de vídeo"), S("Discos"), S("Rede"), S("Programas"), S("GPU por programa")], new FileInfo(store.Path).Length, now - 2 * 86_400_000L, null, .6, 82, 12, 3.1, false, null, null, 178));
    var due = Environment.TickCount64 + 2000;
    while (due - Environment.TickCount64 is > 0 and var w) { if (!ready.WaitOne((int)w)) break; while (writes.TryDequeue(out var a)) a(); }
}

sealed class Sim(Store s)
{
    public static bool Notebook;
    /// <summary>A ventoinha do notebook de exemplo: "comanda", "le" (só mostra) ou nada.</summary>
    public static readonly string? Fan = Environment.GetEnvironmentVariable("VITRINE_VENTOINHA");
    /// <summary>Placa que o Lastro nunca viu, com uma ventoinha que não obedece. Em notebook, uma ventoinha que só dá para ler.</summary>
    public static readonly bool New = Environment.GetEnvironmentVariable("VITRINE_NOVA") is not null;
    /// <summary>No notebook só há a temperatura do processador, a do SSD e um ponto do fabricante. Nenhuma ventoinha.</summary>
    public static IThermalProvider Board(Func<long, (double Cpu, double Gpu)> load)
    {
        var b = new FakeBoard { Load = load, Unproven = New, Laptop = Notebook && Fan is not null }; if (New) b.Stalled.Add("sim:/lpc/it8689e/control/2"); if (!Notebook) return b;
        if (Fan == "le") b.Missing.Add("sim:/lpc/laptop-exemplo/control/0");
        foreach (var x in b.Discover().Sensors.Where(x => x.Kind != SensorKind.Rpm || Fan is null).Where(x => x.Key is not ("sim:/amdcpu/0/temperature/2" or "sim:/nvme/0/temperature/0") && !(New && x is { Kind: SensorKind.Rpm, Name: "Processador" }))) b.Missing.Add(x.Key);
        if (Fan is null) foreach (var x in b.Discover().Controls) b.Missing.Add(x.Key);
        return b;
    }
    public static readonly ServiceSettings Settings = new(NetByApp: true, Destinations: true);
    private readonly Random _r = new(20);
    public long Boot { get; private set; }
    public long Offset { get; private set; }
    public MinuteEngine Engine = null!;
    private int _epoch;
    private long _bootNo, _rec;
    private long _cpu, _gpu, _idle, _tot, _rx, _tx;
    private readonly long[] _rd = new long[3], _wr = new long[3], _di = new long[3];
    private long[] _disks = [], _vol = [];
    private readonly Dictionary<string, long> _a = [];
    private IThermalProvider _board = Board(_ => default);
    private double _gpuC = 36;
    private long _slotRx, _slotTx;
    private readonly FrameMinuteBuilder _frames = new();
    private bool _synced;

    // O que está acontecendo em cada instante, decidido pela data e hora
    private sealed record Phase(string App, double Cpu, double Gpu, bool Away = false, bool Game = false, double Net = .3);
    private static double Noise(long k) { var x = (ulong)k * 0x9E3779B97F4A7C15; x ^= x >> 31; x *= 0xBF58476D1CE4E5B9; x ^= x >> 29; return (x >> 11) / (double)(1UL << 53); }
    private readonly long _end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private Phase At(long utc)
    {
        var ago = (_end - utc) / 60_000.0; // minutos antes do fim
        // Só para as animações: calmo, carga e calmo de novo, sem parar
        if (ago < 0 && Environment.GetEnvironmentVariable("VITRINE_PULSO") is not null) return (utc - _end) / 1000 % 64 is > 14 and < 40 ? new("Editor de vídeo", .8, .85, Net: 1.6) : new("Editor de código", .13, .08, Net: .5);
        if (ago < 200)
            return ago switch
            {
                < 24 => new(utc / 420_000 % 3 == 0 ? "Navegador" : "Editor de código", .13, .08, Net: .5), < 52 => new("Editor de vídeo", .78, .46, Net: .1), < 70 => new("Navegador", .1, .09, Net: 1.2),
                < 128 => new("Jogo de corrida", .42, .93, Game: true, Net: .15), < 146 => new("Navegador", .02, .02, true), _ => new("Editor de código", .17, .07),
            };
        var l = DateTimeOffset.FromUnixTimeMilliseconds(utc).ToLocalTime(); var h = l.Hour + l.Minute / 60.0; var d = l.DayOfYear;
        var pick = Noise(d * 1000 + (int)(h * 2)); var play = Noise(d * 77) < .62;
        if (h < 7.6 || h is > 12.2 and < 13.1 || h > 23.6) return new("Navegador", .015, .02, true, Net: .05);
        if (play && h is > 19.4 and < 22.3) { var race = Noise(d * 31) < .55; return new(race ? "Jogo de corrida" : "Jogo de aventura", race ? .4 : .5, race ? .92 : .97, Game: true, Net: .15); }
        if (pick < .1) return new("Navegador", .02, .02, true, Net: .05);
        if (pick < .4) return new("Editor de código", .16, .07); if (pick < .62) return new("Navegador", .1, .1, Net: 1.6);
        if (pick < .74) return new("Editor de vídeo", .7, .45, Net: .1); if (pick < .84) return new("Planilhas", .06, .05); if (pick < .93) return new("Assistente de IA local", .3, .88, Net: .05);
        return new("Bate-papo", .05, .05, Net: .6);
    }
    public (double Cpu, double Gpu) Load(long utc)
    {
        var p = At(utc); double N(long step, int salt) { var k = utc / step; var f = utc % step / (double)step; f = f * f * (3 - 2 * f); return Noise(k * 7919 + salt) * (1 - f) + Noise((k + 1) * 7919 + salt) * f; }
        var c = p.Cpu * (.55 + .6 * N(47_000, 1) + .3 * N(9_000, 2)); var g = p.Gpu * (p.Gpu > .5 ? .9 + .1 * N(31_000, 3) + .03 * N(6000, 5) : .4 + 1.2 * N(23_000, 4));
        return (Math.Clamp(c, .01, 1), Math.Clamp(g, 0, 1));
    }
    public float[] Cores(long utc) { var c = Load(utc).Cpu; return [.. Enumerable.Range(0, 16).Select(i => (float)Math.Clamp(100 * c * (.35 + 1.3 * Noise(utc / 2000 * 31 + i)), 0, 100))]; }

    private void Ev(long utc, string kind, int sev, params (string, string)[] f) =>
        s.AddEvents("Vitrine", ++_rec, [new("Vitrine", 1, _rec, utc, kind, sev, f.ToDictionary(x => x.Item1, x => x.Item2))], Boot > 0 ? Boot : null, Offset);

    private void Start(long utc, bool crashed)
    {
        s.Transaction(() =>
        {
            Offset = utc; Boot = s.EnsureBoot(++_bootNo, new(1000, 1000, utc + 1000));
            Ev(utc, "boot", 0); if (crashed) { Ev(utc + 3000, "boot_after_crash", 2, ("BugcheckCode", "0")); Ev(utc + 4000, "dirty_stop", 2); }
            var early = _end - utc > 12 * 86_400_000L;
            _epoch = s.EnsureEpoch(PcTime.Key(Boot, 1000), utc + 1000, new(StringComparer.Ordinal)
            {
                ["cpu/nome"] = "Processador de exemplo", ["cpu/nucleos"] = "16", ["gpu/nome"] = "Placa de vídeo de exemplo", ["gpu/driver"] = early ? "100.10" : "100.25", ["gpu/vram"] = "8 GB", ["gpu/limite"] = "180 W",
                ["placa/nome"] = "Placa-mãe de exemplo", ["placa/bios"] = "1.0", ["ram/gb"] = Notebook ? "16" : "32", ["windows/versao"] = "25H2", ["windows/build"] = "26200", ["disco/lista"] = "SSD de exemplo 1 TB, SSD de exemplo 2 TB, HD de exemplo 4 TB",
            });
            foreach (var (n, k) in new[] { ("Navegador", "app"), ("Editor de código", "app"), ("Editor de vídeo", "app"), ("Planilhas", "app"), ("Bate-papo", "app"), ("Player de música", "app"), ("Assistente de IA local", "ai"), ("Jogo de corrida", "game"), ("Jogo de aventura", "game"), ("Cópia na nuvem", "app"), ("Serviços do Windows", "service"), ("Gerenciador de janelas", "system") })
                _a[n] = s.AppId("vitrine:" + n, n, Name(n), k);
            _disks = [s.Component("nvme", "ex1", "SSD de exemplo 1 TB", utc), s.Component("nvme", "ex2", "SSD de exemplo 2 TB", utc), s.Component("sata", "ex3", "HD de exemplo 4 TB", utc)];
            _vol = [s.Component("volume", "C", "C:", utc), s.Component("volume", "D", "D:", utc), s.Component("volume", "E", "E:", utc)];
            s.RepairDeadBoots(Boot, 300); Engine = s.Resume(Boot, 300); if (Boot > 1) s.DismissGameHint(_a["Editor de vídeo"]);
        });
        _board = Board(ms => Load(Offset + ms)); _synced = false; _frames.Reset();
    }

    public void History(int days)
    {
        s.Transaction(() => { s.SetSetting("coleta", JsonSerializer.Serialize(Settings)); s.DestDays = 30; });
        var today = DateTime.Now.Date; long U(DateTime d) => new DateTimeOffset(d).ToUnixTimeMilliseconds();
        var crashed = false;
        for (var d = days; d >= 1; d--)
        {
            var day = today.AddDays(-d); var start = U(day.AddHours(7.2 + _r.NextDouble() * .5)); var last = d == 1; var crash = d == 5;
            var stop = last ? _end : crash ? U(day.AddHours(16.37)) : U(day.AddHours(23.2 + _r.NextDouble() * .5));
            Start(start, crashed); crashed = crash;
            var ms = 2000L;
            // Gerar leva minutos num PC lento: o último dia vai até agora, para os gráficos ao vivo não começarem com um buraco
            long Stop() => last ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : stop;
            while (Offset + ms < Stop()) s.Transaction(() => { for (var i = 0; i < 1800 && Offset + ms < Stop(); i++, ms += 2000) Tick(ms, true); });
            s.Transaction(() =>
            {
                if (!last) s.Add(Boot, Engine.Flush());
                if (d == 12) Ev(Offset + 3_600_000, "driver", 0, ("device", "Placa de vídeo de exemplo"), ("version", "100.25"));
                if (d is 20 or 9 or 2) Ev(Offset + 7_200_000, "update", 0, ("title", English ? "Example cumulative update" : "Atualização cumulativa de exemplo"));
                if (d == 7) Ev(Offset + 34_000_000, "app_hang", 1, ("app", "editor-exemplo.exe"), ("version", "4.2"));
                if (d == 3) { Ev(Offset + 45_000_000, "gpu_reset", 1, ("driver", English ? "example-driver" : "driver-exemplo")); Ev(Offset + 47_000_000, "gpu_reset", 1, ("driver", English ? "example-driver" : "driver-exemplo")); }
                if (!last && !crash) { Ev(stop - 4000, "stop_request", 0, ("type", "desligar")); Ev(stop, "shutdown", 0); }
                var free = new[] { 412.0 - (days - d) * 1.1, 903 - (days - d) * 2.4, 2210 - (days - d) * 6.5 }; var tot = new[] { 999.0, 1999, 3999 };
                for (var i = 0; i < 3; i++) s.AddVolume(_vol[i], Store.LocalDate(Offset + 40_000_000), (long)(free[i] * 1e9), (long)(tot[i] * 1e9));
                for (var i = 0; i < 2; i++) s.AddHealth(_disks[i], stop - 60_000, 2 + i, (long)((21.4 + i * 9) * 1e12) + _wr[i], (long)((30.2 + i * 12) * 1e12) + _rd[i], 3100 + (days - d) * 15, 7, 0);
                s.SaveGames(stop, 90); s.ResolveEnds(Boot); s.RunInsights(stop);
            });
        }
        s.Transaction(() =>
        {
            s.FlushRollUp();
            // Três medições do mesmo jogo, para a tela de comparação
            for (var i = 0; i < 3; i++)
            {
                var at = _end - (long)((2 + i * 6) * 86_400_000L); var fps = 142 - i * 13.0; var l = Enumerable.Range(0, 120).Select(x => (float)(1000 / fps * (.93 + .14 * Noise(x * 91 + i)))).ToArray();
                s.SaveBench(new(0, _a["Jogo de corrida"], "Jogo de corrida", at, at + 60_000, new(FrameMath.Method, (int)(fps * 60), 60_000, fps, fps * .74, fps * .58, 1000 / fps * .98, 1000 / (fps * .74), 28 + i * 5, 2 + i * 3, 41 + i * 30, 0, "Hardware: Independent Flip"),
                    203 - i * 4, 71 - i, 132 - i * 3, 66 + i * 2, 96, 41, l, i == 0 ? (English ? "After the new driver" : "Depois do driver novo") : i == 2 ? (English ? "Before the new driver" : "Antes do driver novo") : null), PcTime.Key(Boot, 1000), PcTime.Key(Boot, 61_000), _epoch);
            }
        });
    }

    // As mesmas pessoas inventadas, para a página em inglês
    private static readonly bool English = Environment.GetEnvironmentVariable("LASTRO_IDIOMA") == "en";
    private static string Domain(string d) => !English ? d : d switch
    {
        "noticias.example" => "news.example", "loja.example" => "shop.example", "musica.example" => "music.example", "conversa.example" => "chat.example",
        "nuvem.example" => "cloud.example", "atualizacoes.example" => "updates.example", "partidas.example" => "matches.example", _ => d,
    };
    private static string Name(string n) => !English ? n : n switch
    {
        "Navegador" => "Browser", "Editor de código" => "Code editor", "Editor de vídeo" => "Video editor", "Planilhas" => "Spreadsheets", "Bate-papo" => "Chat", "Player de música" => "Music player",
        "Assistente de IA local" => "Local AI assistant", "Jogo de corrida" => "Racing game", "Jogo de aventura" => "Adventure game", "Cópia na nuvem" => "Cloud backup", "Gerenciador de janelas" => "Window manager", _ => n,
    };
    private (string App, double Share)[] Uses(Phase p) => [(p.App, 1), ("Player de música", .12), ("Bate-papo", .14), ("Cópia na nuvem", .2), ("Serviços do Windows", .16), ("Navegador", .4), ("Gerenciador de janelas", .1)];
    private (long Id, long Rx, long Tx)[] Net(long utc, double sec)
    {
        var p = At(utc); var o = new Dictionary<long, (double, double)>();
        void Add(string a, double mbit, double up) { var v = o.GetValueOrDefault(_a[a]); var k = (.3 + 1.6 * Noise(utc / 10_000 * 13 + a.Length)) * sec * 125_000; o[_a[a]] = (v.Item1 + mbit * k, v.Item2 + up * k); }
        Add("Navegador", 9 * p.Net * (Noise(utc / 180_000) > .6 ? 2.6 : .5), .4 * p.Net); Add("Player de música", p.Away ? .01 : .3, .01); Add("Bate-papo", .15, .12);
        Add("Cópia na nuvem", .2, Noise(utc / 1_500_000 + 5) > .7 ? 11 : .15); Add("Serviços do Windows", Noise(utc / 2_700_000 + 9) > .9 ? 46 : .06, .03);
        if (p.Game) Add(p.App, .45, .22);
        return [.. o.Select(x => (x.Key, (long)x.Value.Item1 + 1, (long)x.Value.Item2 + 1))];
    }
    public NetNowReply NetNow(long utc) => new(utc, true, null, [.. Net(utc, 1).Select(x => new NetNowRow(x.Id, x.Rx, x.Tx))], false);

    public void Tick(long ms, bool history)
    {
        var utc = Offset + ms; var t = PcTime.Key(Boot, ms); var n = ms / 2000; var p = At(utc); var (c, g) = Load(utc);
        var cw = 34 + c * 128; var gw = 14 + g * 148;
        _cpu += (long)(cw * 2 / 3.6e-9); _gpu += (long)(gw * 2000);
        _tot += 640_000_000; _idle += (long)(640_000_000 * (1 - c));
        _gpuC += (33 + 34 * g - _gpuC) * .03;
        if (n % 5 == 0) { var net = Net(utc, 10); (_slotRx, _slotTx) = (net.Sum(x => x.Rx), net.Sum(x => x.Tx)); }
        _rx += _slotRx / 5; _tx += _slotTx / 5;
        var busy = p.App == "Editor de vídeo" ? 260 : 40;
        for (var i = 0; i < 3; i++) { _rd[i] += (long)(_r.NextDouble() * busy * 60_000 / (i + 1)); _wr[i] += (long)(_r.NextDouble() * busy * 90_000 / (i + 1)); _di[i] += 20_000_000 - _r.Next(busy * 12_000); }
        var temps = n % 15 == 0;
        var smp = new Sample
        {
            Clock = new(ms, ms, utc), EpochId = _epoch, State = p.Away ? UseState.NoInput : n / 45 % 6 == 5 ? UseState.Present : UseState.Input, Flags = p.Game ? SampleFlags.Game | SampleFlags.FullScreen : 0, FgAppId = _a[p.App],
            CpuPwh = _cpu, CpuSrc100ns = ms * 10_000, GpuMj = _gpu, GpuMw = (long)(gw * 1000), GpuC = (long)_gpuC, GpuUtil = (long)(g * 100), GpuFan = g > .4 ? (long)(28 + g * 30) : 0, GpuPstate = g > .3 ? 0 : 8, GpuClkMhz = (long)(600 + 2000 * Math.Min(1, g * 1.4)), GpuThr = g > .9 ? 4 : 0, VramMib = (long)(1100 + g * 5600),
            SysIdle100ns = _idle, SysTotal100ns = _tot, RamMib = (long)(9800 + c * 9000 + (p.Game ? 4200 : 0)), CommitMib = (long)(15_000 + c * 9000), Nvme0C = temps ? (long)(41 + c * 9) : null, Nvme1C = temps ? 38 + (long)(c * 6) : null,
            DiskRdB = _rd.Sum(), DiskWrB = _wr.Sum(), DiskBusyPm = _r.Next(busy), DiskBusyId = _disks[0], RxB = _rx, TxB = _tx, LinkMbps = 1000,
        };
        // Vídeo integrado: o Windows só informa o uso
        if (Notebook) smp = smp with { GpuMj = null, GpuMw = null, GpuC = null, GpuFan = null, GpuPstate = null, GpuClkMhz = null, VramMib = null, CpuPwh = _cpu / 6, RamMib = smp.RamMib / 2, CommitMib = smp.CommitMib / 2 };
        s.AddRaw(Boot, smp);
        if (n % 5 == 0)
        {
            foreach (var u in Uses(p).GroupBy(x => x.App).Select(x => (App: x.Key, Share: x.Max(y => y.Share))))
            {
                var main = u.App == p.App; var v = .6 + .8 * _r.NextDouble();
                s.AddAppTick(t, _a[u.App], (long)((main ? c * 16 * .75 : u.Share * .5) * 10_000 * v), main ? (long)(g * 9500) : _r.Next(120), (long)(busy * (main ? 40 : 3) * v), (long)(busy * (main ? 60 : 4) * v));
            }
            if (n % 60 == 0) foreach (var (k, id) in _a) if (k == p.App || !k.StartsWith("Jogo") && k is not ("Assistente de IA local" or "Editor de vídeo")) s.AddAppMem(t, id, 120_000, k == p.App ? (long)(1500 + c * 5000 + (p.Game ? 5200 : 0)) : 180 + k.Length * 37);
            for (var i = 0; i < 3; i++) s.AddDiskTick(t, _disks[i], _rd[i], _wr[i], _di[i], temps && i < 2 ? 40 + i : temps ? 34 : null);
            var net = Net(utc, 10);
            s.AddNet(t, new(ms, 10_000, 0, _slotRx, _slotTx, 0, 0, []), 0, 0, net.ToDictionary(x => x.Id, x => (x.Rx * 97 / 100, x.Tx * 97 / 100)));
            if (n % 150 == 0 && _end - utc < 30 * 86_400_000L)
                foreach (var (app, dom, w) in new[] { ("Navegador", "videos.example", .55), ("Navegador", "noticias.example", .1), ("Navegador", "loja.example", .06), ("Player de música", "musica.example", 1), ("Bate-papo", "conversa.example", 1), ("Cópia na nuvem", "nuvem.example", 1), ("Serviços do Windows", "atualizacoes.example", .9), ("Jogo de corrida", "partidas.example", 1) })
                    if (net.FirstOrDefault(x => x.Id == _a[app]) is { Id: > 0 } x) s.AddDest(utc / 3_600_000 * 3_600_000, x.Id, Domain(dom), 0, (long)(x.Rx * 30 * w), (long)(x.Tx * 30 * w));
        }
        s.Add(Boot, Engine.Add(smp));
        if (history && _end - utc < 9 * 86_400_000L)
        {
            if (!_synced) { _synced = true; s.ThermalSync(_board.Discover() with { Epoch = 1 }, Boot, ms - 1000, utc - 1000); }
            var (sr, cr) = _board.Read(ms);
            s.AddThermal(Boot, [new(n, 1, ms, sr.ToDictionary(x => x.Key), cr.ToDictionary(x => x.Key))], Offset);
        }
        if (p.Game)
        {
            var fps = (p.App == "Jogo de corrida" ? 138 : 94) * (.9 + .2 * Noise(utc / 20_000));
            for (var i = 0; i < fps * 2; i++) _frames.Add(new(0, 1000 / fps * (.9 + .2 * _r.NextDouble()) * (_r.Next(1500) == 0 ? 3.2 : 1), 1000 / fps, "Hardware: Independent Flip"));
            if (n % 30 == 0 && _frames.Take(_a[p.App], utc / 60_000 * 60_000) is { } m) s.AddFrameMinute(m);
        }
        if (n % 30 == 0) s.AddSelf(t, 360_000, 84_000, 124, 9, 1100);
        if (n % 300 == 0) { s.Clean(utc, 7, 90, 15); s.FlushRollUp(); }
    }
}
