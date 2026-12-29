namespace Lastro.Core.Thermal;

/// <summary>
/// Placa de mentira, com física simples e falhas a pedido. Serve aos testes e ao modo simulado.
/// Nada aqui encosta em peça de verdade, e a tela sempre diz que é simulação.
/// </summary>
public sealed class FakeBoard : IThermalProvider, IControlWriter
{
    private sealed class Fan { public required string Id, Name; public double MaxRpm, StartPct, StopPct, Pct, Rpm; public bool Zero, Critical, Spinning = true; public double? Asked; public bool Tach = true; public string Rpm_ => "sim:" + Id.Replace("/control/", "/fan/"); public string Key => "sim:" + Id; }
    private readonly List<Fan> _fans =
    [
        new() { Id = "/lpc/it8689e/control/0", Name = "Processador", MaxRpm = 2100, StartPct = 18, StopPct = 12, Critical = true },
        new() { Id = "/lpc/it8689e/control/1", Name = "Gabinete frente", MaxRpm = 1500, StartPct = 24, StopPct = 16, Zero = true },
        new() { Id = "/lpc/it8689e/control/2", Name = "Gabinete trás", MaxRpm = 1400, StartPct = 26, StopPct = 18, Zero = true },
        new() { Id = "/lpc/it8689e/control/3", Name = "Conector sem medidor", MaxRpm = 1200, StartPct = 20, StopPct = 15, Tach = false },
        new() { Id = "NVApiWrapper/0-GB206-A/control/0", Name = "Placa de vídeo 1", MaxRpm = 3200, StartPct = 30, StopPct = 25, Zero = true },
        new() { Id = "NVApiWrapper/0-GB206-A/control/1", Name = "Placa de vídeo 2", MaxRpm = 3200, StartPct = 30, StopPct = 25, Zero = true },
    ];
    private readonly LeaseTable _leases = new();
    private readonly Lock _lock = new();
    private long _last = -1, _now;
    private double _cpu = 42, _ccd = 40, _gpu = 38, _hot = 46, _ssd = 41, _vrm = 44;

    public string Name => "Placa simulada";
    /// <summary>Finge um notebook com uma ventoinha só.</summary>
    public bool Laptop { init { if (value) { _fans.Clear(); _fans.Add(new() { Id = "/lpc/laptop-exemplo/control/0", Name = "Ventoinha", MaxRpm = 4600, StartPct = 12, StopPct = 6, Critical = true }); Unproven = true; } } }
    /// <summary>Carga de 0 a 1 do processador e da placa de vídeo em cada instante.</summary>
    public Func<long, (double Cpu, double Gpu)> Load = ms => { var m = ms / 60_000.0; return (Math.Clamp(.22 + .2 * Math.Sin(m / 3) + (m % 17 > 12 ? .45 : 0), 0, 1), Math.Clamp(m % 23 > 11 ? .8 + .1 * Math.Sin(m) : .06, 0, 1)); };
    // Falhas
    public bool FailWrites, RejectWrites, FailRelease, FreezeReadings, HangReads; public int Print = 1; public int CadenceMs = 5000; public int ExtraSensors;
    /// <summary>Finge uma placa-mãe que o Lastro nunca viu.</summary>
    public bool Unproven;
    public readonly HashSet<string> Stalled = [], Missing = [], Taken = [];
    public int Writes, Releases;
    public double? Asked(string control) { lock (_lock) return _fans.First(f => f.Key == control).Asked; }
    public double? ForceCpu;

    public Inventory Discover()
    {
        lock (_lock)
        {
            SensorDescriptor T(string id, string hw, string name) => new("sim:" + id, SensorKind.Temperature, Name, hw, name, CadenceMs);
            List<SensorDescriptor> s =
            [
                T("/amdcpu/0/temperature/2", "Processador simulado", "Tctl/Tdie"), T("/amdcpu/0/temperature/3", "Processador simulado", "CCD1"), T("/gpu/0/temperature/0", "Placa de vídeo simulada", "Núcleo"),
                T("/gpu/0/temperature/2", "Placa de vídeo simulada", "Ponto mais quente"), T("/nvme/0/temperature/0", "SSD simulado", "Composta"), T("/lpc/it8689e/temperature/1", "Placa-mãe simulada", "VRM"),
            ];
            foreach (var f in _fans)
            {
                var hw = f.Id.StartsWith("NV", StringComparison.Ordinal) ? "Placa de vídeo simulada" : "Placa-mãe simulada";
                if (f.Tach) s.Add(new(f.Rpm_, SensorKind.Rpm, Name, hw, f.Name, CadenceMs));
                s.Add(new(f.Key + "/duty", SensorKind.Duty, Name, hw, f.Name, CadenceMs));
            }
            s.Add(new("sim:/lpc/it8689e/voltage/0", SensorKind.Voltage, Name, "Placa-mãe simulada", "Linha de 12 V", CadenceMs));
            for (var i = 0; i < ExtraSensors; i++) s.Add(T("/extra/" + i, "Extra", "Sensor " + i));
            return new(0, [.. s.Where(x => !Missing.Contains(x.Key))], [.. _fans.Where(f => !Missing.Contains(f.Key)).Select(f => new ControlDescriptor(f.Key, Name, f.Id.StartsWith("NV", StringComparison.Ordinal) ? "Placa de vídeo simulada" : "Placa-mãe simulada", f.Name, f.Tach ? f.Rpm_ : null, f.Critical ? 20 : 0, 100, f.Zero, f.Critical, null, $"simulada-{Print}/{f.Id}", !Unproven || f.Id.StartsWith("NV", StringComparison.Ordinal)))]);
        }
    }

    private void Step(long now)
    {
        if (_last < 0) _last = now;
        // Passos de até 0,5 s: a conta não depende de quantas vezes alguém lê
        for (; _last < now; _last += Math.Min(500, now - _last))
        {
            var dt = Math.Min(500, now - _last) / 1000.0;
            var (c, g) = Load(_last);
            foreach (var f in _fans)
            {
                var gpu = f.Id.StartsWith("NV", StringComparison.Ordinal);
                f.Pct = f.Asked ?? (gpu ? _gpu < 50 ? 0 : Math.Clamp((_gpu - 50) * 2.4 + 30, 0, 100) : Math.Clamp((_cpu - 40) * 1.5 + 30, 30, 100));
                if (Stalled.Contains(f.Key)) f.Spinning = false; else if (f.Pct < f.StopPct) f.Spinning = false; else if (f.Pct >= f.StartPct) f.Spinning = true;
                f.Rpm += ((f.Spinning ? f.MaxRpm * Math.Pow(Math.Max(f.Pct, f.StopPct) / 100, .85) : 0) - f.Rpm) * Math.Min(1, dt / .9);
                if (f.Rpm < 20) f.Rpm = 0;
            }
            double Air(int i) { var f = _fans[Math.Min(i, _fans.Count - 1)]; return f.Rpm / f.MaxRpm; }
            var box = .5 * Air(1) + .5 * Air(2);
            void To(ref double v, double target, double tau) => v += (target - v) * Math.Min(1, dt / tau);
            To(ref _cpu, 30 + 4 * (1 - box) + c * 62 / (.45 + .75 * Air(0)), 7); To(ref _ccd, _cpu - 2 - 3 * c, 3);
            To(ref _gpu, 31 + 5 * (1 - box) + g * 46 / (.4 + .7 * (Air(4) + Air(5)) / 2), 22); To(ref _hot, _gpu + 4 + 12 * g, 4);
            To(ref _ssd, 38 + 6 * (1 - box) + 5 * c, 90); To(ref _vrm, 36 + 10 * (1 - box) + 20 * c, 45);
        }
        _last = now;
        foreach (var id in _leases.Expired(now)) { var f = _fans.First(x => x.Key == id); if (FailRelease) continue; f.Asked = null; _leases.Drop(id); Releases++; }
    }

    public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long nowMs)
    {
        if (HangReads) Thread.Sleep(2000);
        lock (_lock)
        {
            if (!FreezeReadings) _now = nowMs;
            Step(nowMs);
            var inv = Discover(); var at = _now;
            double Round(double v) => Math.Round(v * 8) / 8;
            double? Val(SensorDescriptor d) => d.Key switch
            {
                "sim:/amdcpu/0/temperature/2" => Round(ForceCpu ?? _cpu), "sim:/amdcpu/0/temperature/3" => Round(_ccd), "sim:/gpu/0/temperature/0" => Math.Round(_gpu), "sim:/gpu/0/temperature/2" => Round(_hot),
                "sim:/nvme/0/temperature/0" => Math.Round(_ssd), "sim:/lpc/it8689e/temperature/1" => Math.Round(_vrm),
                _ when d.Kind == SensorKind.Voltage => 12.1,
                _ when d.Kind == SensorKind.Rpm => Math.Round(_fans.First(f => f.Rpm_ == d.Key).Rpm), _ when d.Kind == SensorKind.Duty => Math.Round(_fans.First(f => f.Key + "/duty" == d.Key).Pct, 1),
                _ => 40 + Math.Round(8 * (1.2 * Math.Sin(at / 400_000.0 + d.Key.Length * 7 + d.Key[^1]) + _cpu / 40)) / 8,
            };
            return ([.. inv.Sensors.Select(d => SensorReading.Of(d, Val(d), at))],
                [.. _fans.Where(f => !Missing.Contains(f.Key)).Select(f => new ControlReading(f.Key, Math.Round(f.Pct, 1), Taken.Contains(f.Key) ? ControlOwner.Other : f.Asked is null ? ControlOwner.Firmware : ControlOwner.Lastro, Quality.Good, at))]);
        }
    }

    public WriteOutcome Set(string control, double pct, int leaseMs)
    {
        lock (_lock)
        {
            if (RejectWrites) return WriteOutcome.Rejected;
            if (FailWrites || _fans.FirstOrDefault(f => f.Key == control) is not { } f) return WriteOutcome.Failed;
            if (f.Critical && pct < 20) return WriteOutcome.Rejected;
            f.Asked = Math.Clamp(pct, 0, 100); Writes++;
            _leases.Renew(control, Math.Max(_last, 0), leaseMs);
            return WriteOutcome.Done;
        }
    }
    public bool Release(string control)
    {
        lock (_lock)
        {
            if (FailRelease || _fans.FirstOrDefault(f => f.Key == control) is not { } f) return false;
            f.Asked = null; _leases.Drop(control); Releases++;
            return true;
        }
    }
    public void Dispose() { }
}
