using Lastro.Core;
using Lastro.Storage;
#if !ANTES
using Lastro.Core.Thermal;
#endif

namespace Lastro.Bench;

/// <summary>
/// Um PC falso e determinístico, na mesma ordem de chamadas do gravador. Nada vem do PC real.
/// Proporções tiradas dos bancos de desenvolvimento: 22 programas ativos a cada 10 s, 40 abertos, 4 discos.
/// </summary>
public sealed class FakePc
{
    public const int Apps = 40, Active = 22, Disks = 4;
    private Store _s;
    private readonly Random _r = new(20261214);
    private readonly long _boot, _offset;
    private readonly int _epoch;
    private readonly long[] _apps, _disks;
    private MinuteEngine _engine;
    private readonly long[] _rd = new long[Disks], _wr = new long[Disks], _idle = new long[Disks];
    private long _cpu, _gpu, _sysIdle, _sysTotal, _rx, _tx;
    public long Ms { get; private set; } = 60_000;
    public long Utc => _offset + Ms;
    public long Boot => _boot;
    public bool Net { get; init; } = true;
    public int RawDays { get; init; } = 7;
#if !ANTES
    /// <summary>Sensores falsos: 60 % temperatura, 20 % rotação, 20 % acionamento. Zero desliga a térmica.</summary>
    public int Sensors { get; init; }
    private Lastro.Core.Thermal.Inventory? _inv;
    private double[] _val = [];
    private long _seq;
    private ThermalSnapshot Look(long ms)
    {
        var d = new Dictionary<string, SensorReading>(Sensors);
        for (var i = 0; i < Sensors; i++)
        {
            var x = _inv!.Sensors[i];
            // Passeio com volta ao centro, no passo de cada chip: 0,125 °C, 1 °C, RPM com ruído, acionamento quase parado
            var (mid, step, grid) = x.Kind switch { SensorKind.Temperature => (45.0 + i % 20, i % 3 == 0 ? .8 : .3, i % 2 == 0 ? .125 : 1), SensorKind.Rpm => (900.0 + i * 13, 9, 1), _ => (40.0, _r.Next(20) == 0 ? 2 : 0, .4) };
            _val[i] += (mid - _val[i]) * .01 + (_r.NextDouble() - .5) * 2 * step;
            d[x.Key] = SensorReading.Of(x, Math.Round(_val[i] / grid) * grid, ms);
        }
        return new(++_seq, 1, ms, d, new Dictionary<string, ControlReading>());
    }
    private void Thermal()
    {
        if (Sensors == 0) return;
        if (_inv is null)
        {
            _inv = new(1, [.. Enumerable.Range(0, Sensors).Select(i => new SensorDescriptor("falso:" + i, (i % 5) switch { 3 => SensorKind.Rpm, 4 => SensorKind.Duty, _ => SensorKind.Temperature }, "FALSO", "FALSO", "FALSO " + i, 5000))], []);
            _val = [.. Enumerable.Range(0, Sensors).Select(i => 45.0)];
            _s.ThermalSync(_inv, _boot, Ms - 2000, _offset + Ms - 2000);
        }
        _s.AddThermal(_boot, [Look(Ms - 1000), Look(Ms)], _offset);
    }
#endif

    public FakePc(Store s, long startUtc)
    {
        _s = s; _offset = startUtc;
        long boot = 0; int epoch = 0; long[] apps = [], disks = []; MinuteEngine engine = null!;
        s.Transaction(() =>
        {
            boot = s.EnsureBoot(1, new(Ms, Ms, _offset + Ms));
            epoch = s.EnsureEpoch(PcTime.Key(boot, Ms), _offset + Ms, new(StringComparer.Ordinal) { ["cpu/nome"] = "FALSO", ["gpu/nome"] = "FALSO" });
            apps = [.. Enumerable.Range(0, Apps).Select(i => s.AppId("falso:" + i, $"falso{i}.exe", "FALSO " + i, i < 2 ? "game" : "app"))];
            disks = [.. Enumerable.Range(0, Disks).Select(i => s.Component("nvme", "falso" + i, "FALSO " + i, _offset))];
            engine = s.Resume(boot, 300);
        });
        (_boot, _epoch, _apps, _disks, _engine) = (boot, epoch, apps, disks, engine);
    }

#if ANTES
    public void Reopen(Store s) { _s = s; s.Transaction(() => _engine = s.Resume(_boot, 300)); }
#else
    public void Reopen(Store s) { _s = s; _inv = null; s.HoldMinutes = 9; s.Transaction(() => _engine = s.Resume(_boot, 300)); }
#endif

    /// <summary>Uma volta de 2 s. Chamar dentro de uma transação.</summary>
    public void Tick()
    {
        Ms += 2000 + _r.Next(-8, 9);
        var t = PcTime.Key(_boot, Ms);
        var n = Ms / 2000;
        _cpu += (long)((60 + 40 * Math.Sin(n / 200.0) + _r.Next(10)) * 2 / 3.6e-9); _gpu += (30 + _r.Next(40)) * 2000;
        _sysTotal += 640_000_000; _sysIdle += 600_000_000 - _r.Next(60_000_000);
        _rx += _r.Next(400_000); _tx += _r.Next(80_000);
        for (var i = 0; i < Disks; i++) { _rd[i] += _r.Next(500_000); _wr[i] += _r.Next(900_000); _idle[i] += 19_900_000; }
        var temps = n % 15 == 0;
        var s = new Sample
        {
            Clock = new(Ms, Ms, _offset + Ms), EpochId = _epoch, State = n / 900 % 3 == 2 ? UseState.NoInput : UseState.Input, FgAppId = _apps[(int)(n / 40 % 6)],
            CpuPwh = _cpu, CpuSrc100ns = Ms * 10_000, GpuMj = _gpu, GpuMw = 30_000 + _r.Next(40_000), GpuC = 45 + _r.Next(5), GpuUtil = _r.Next(60), GpuFan = 30, GpuPstate = 0, GpuClkMhz = 2500, GpuThr = 4, VramMib = 1800 + _r.Next(100),
            SysIdle100ns = _sysIdle, SysTotal100ns = _sysTotal, RamMib = 14_000 + _r.Next(300), CommitMib = 22_000 + _r.Next(300), Nvme0C = temps ? 45 : null, Nvme1C = temps ? 41 : null,
            DiskRdB = _rd.Sum(), DiskWrB = _wr.Sum(), DiskBusyPm = _r.Next(90), DiskBusyId = _disks[0], RxB = _rx, TxB = _tx, LinkMbps = 1000,
        };
        _s.AddRaw(_boot, s);
#if !ANTES
        Thermal();
#endif
        if (n % 5 == 0)
        {
            for (var i = 0; i < Active; i++) _s.AddAppTick(t, _apps[(i * 7 + (int)(n / 5) % 3) % Apps], _r.Next(900), _r.Next(20), _r.Next(3000), _r.Next(3000));
            if (n % 60 == 0) foreach (var a in _apps) _s.AddAppMem(t, a, 120_000, 50 + _r.Next(700));
            for (var i = 0; i < Disks; i++) _s.AddDiskTick(t, _disks[i], _rd[i], _wr[i], _idle[i], temps ? 40 + i : null);
        }
        if (Net && n % 15 == 0)
            for (var k = 2; k >= 0; k--)
                _s.AddNet(t - k * 10_000, new(Ms - k * 10_000, 10_000, 0, 1_900_000, 380_000, 0, 0, []), 0, 0, Enumerable.Range(0, 6).ToDictionary(i => _apps[i * 5], i => ((long)_r.Next(90_000) + 1, (long)_r.Next(9_000))));
        _s.Add(_boot, _engine.Add(s));
        if (n % 30 == 0)
        {
#if ANTES
            _s.Clean(_offset + Ms, RawDays, 90);
            if (n % 300 == 0) _s.FlushRollUp();
#else
            if (n % 300 == 0) { _s.Clean(_offset + Ms, RawDays, 90, 15); _s.ThermalClean(_offset + Ms); _s.FlushRollUp(); }
#endif
            _s.AddSelf(t, 100_000, 60_000, 250, 10, 900);
        }
    }
}
