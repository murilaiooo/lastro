using Lastro.Core.Thermal;
using Microsoft.Win32;

namespace Lastro.Thermal;

/// <summary>
/// As peças que exigem administrador: temperatura do processador, da memória e dos discos SATA, chip de ventoinhas da placa-mãe e ventoinhas da NVIDIA.
/// Cada parte falha sozinha. As chaves começam com "lhm:" porque o histórico já gravado e os arquivos importados usam esses identificadores.
/// </summary>
internal sealed class HardwareBoard : IThermalProvider, IControlWriter
{
    private const string Cpu = "lhm:/amdcpu/0/temperature/", Intel = "lastro:/intelcpu/0/temperature/0", Lpc = "lhm:/lpc/nct6687d/", SourceName = "Placa-mãe e processador", GpuSource = "Placa de vídeo";
    private static readonly string[] TempNames = [Nct6687.CpuName, "Placa-mãe", "Reguladores (VRM)", "Chipset", "Soquete do processador", "Entrada 5 do chip (não confirmada)", "Conector M.2 1"];
    private static readonly string[] FanNames = ["Processador", "Bomba", "Gabinete 1", "Gabinete 2", "Gabinete 3", "Gabinete 4", "Gabinete 5", "Gabinete 6"];
    public const int Idle = 3000, Active = 1000;

    private readonly AmdCpu? _cpu; private readonly IntelCpu? _intel;
    private readonly LpcBus? _bus; private readonly Nct6687? _chip;
    private readonly GpuFans? _gpu;
    private readonly AtaDisks? _disks;
    private readonly Dimms? _dimms;
    private readonly string _maker, _board, _print, _cpuName;
    private readonly byte?[] _wrote = new byte?[Nct6687.Channels];
    private readonly HashSet<int> _ccds = [];
    private readonly Action<string> _log;
    private byte _seen; private int _chipFails; private long _voltsAt = long.MinValue / 2; private double[]? _volts;
    private const int VoltsMs = 10_000;
    private readonly bool _boardListed;
    public string Name => SourceName;
    /// <summary>Por que nenhuma ventoinha pode ser comandada. Nulo quando pode.</summary>
    public string? Blocked { get; set; }
    /// <summary>Conectores em que alguma ventoinha já girou. Os outros não aparecem.</summary>
    public byte Seen => _seen;

    public HardwareBoard(byte seen, Action<string> log, Func<long> clock)
    {
        (_seen, _log) = ((byte)(seen | 1), log);
        using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        using var c = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        (_maker, _board) = (k?.GetValue("BaseBoardManufacturer") as string ?? "", k?.GetValue("BaseBoardProduct") as string ?? "Placa-mãe");
        _cpuName = (c?.GetValue("ProcessorNameString") as string)?.Trim() ?? "Processador";
        _print = $"{_board}/{k?.GetValue("BIOSVersion")}/nct6687d";
        _boardListed = Listed;
        // Peça que não existe neste PC é normal. Peça que falhou pode ser o driver ainda abrindo: aí vale tentar de novo
        var failed = false;
        T? Try<T>(string what, Func<T> open) where T : class { try { return open(); } catch (Exception e) { failed |= e is not (NotSupportedException or DllNotFoundException); log($"{what}: {e.Message}"); return null; } }
        var pawn = Pawn; if (!pawn) log("O driver PawnIO não está instalado: sem temperatura do processador e sem ventoinhas da placa-mãe.");
        var amd = AmdCpu.Id().Family != 0;
        _cpu = pawn && amd ? Try("Processador", () => new AmdCpu()) : null; _intel = pawn && !amd ? Try("Processador", () => new IntelCpu()) : null;
        _bus = _boardListed ? Try("Placa-mãe", () => new LpcBus()) : null;
        if (!_boardListed) log($"Placa-mãe {_maker} {_board} fora da lista conferida. As ventoinhas dela não são lidas nem comandadas.");
        _chip = _bus is null ? null : new(_bus);
        // Em notebook quem cuida das ventoinhas é o controlador do fabricante, e perguntar à placa de vídeo a tiraria do descanso
        if (Portable) log("Notebook: as ventoinhas ficam com o fabricante.");
        _gpu = Portable ? null : Try("Ventoinhas da placa de vídeo", () => new GpuFans());
        _disks = Try("Discos SATA", () => new AtaDisks("Discos", clock));
        _dimms = _cpu is null ? null : Try("Memória", () => new Dimms(SourceName, clock));
        if (failed && _cpu is null && _intel is null && _chip is null && _gpu is null) throw new InvalidOperationException("Nenhuma peça respondeu");
    }

    /// <summary>A placa-mãe está na lista das conferidas, e o driver está aqui para falar com ela.</summary>
    public static bool Listed { get { using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"); return Pawn && Nct6687.Supported(k?.GetValue("BaseBoardManufacturer") as string, k?.GetValue("BaseBoardProduct") as string); } }
    /// <summary>Notebook ou tablet, segundo o próprio Windows.</summary>
    public static bool Portable { get; } = PowerDeterminePlatformRoleEx(2) is 2 or 8;
    [System.Runtime.InteropServices.DllImport("powrprof.dll")] private static extern int PowerDeterminePlatformRoleEx(uint version);
    /// <summary>O driver está instalado? Sem ele sobram as peças que o Windows e a NVIDIA abrem sozinhos.</summary>
    public static bool Pawn { get { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"); return k is not null; } }

    public Inventory Discover()
    {
        var s = new List<SensorDescriptor>(); var c = new List<ControlDescriptor>();
        if (_cpu is not null)
        {
            s.Add(new(Cpu + 2, SensorKind.Temperature, SourceName, _cpuName, "Processador (Tctl)", Idle));
            foreach (var i in _ccds.Order()) s.Add(new(Cpu + (3 + i), SensorKind.Temperature, SourceName, _cpuName, $"Bloco de núcleos {i + 1}", Idle));
        }
        if (_intel is not null) s.Add(new(Intel, SensorKind.Temperature, SourceName, _cpuName, "Processador", Idle));
        if (_chip is not null)
        {
            for (var i = 0; i < Nct6687.Sensors; i++) s.Add(new($"{Lpc}temperature/{i}", SensorKind.Temperature, SourceName, _board, TempNames[i], Idle));
            for (var i = 0; i < Nct6687.Channels; i++)
            {
                if ((_seen >> i & 1) == 0) continue;
                s.Add(new($"{Lpc}fan/{i}", SensorKind.Rpm, SourceName, _board, FanNames[i], Idle));
                s.Add(new($"{Lpc}control/{i}/duty", SensorKind.Duty, SourceName, _board, FanNames[i], Idle));
                var critical = i <= 1;
                c.Add(new($"{Lpc}control/{i}", SourceName, _board, FanNames[i], $"{Lpc}fan/{i}", critical ? 20 : 0, 100, !critical, critical, Blocked, $"{_print}/{i}"));
            }
        }
        if (_chip is not null) for (var i = 0; i < Nct6687.Rails.Length; i++) s.Add(new($"{Lpc}voltage/{i}", SensorKind.Voltage, SourceName, _board, Nct6687.Rails[i].Name, VoltsMs));
        if (_gpu is not null)
            foreach (var f in _gpu.Fans) c.Add(new(f.Key, GpuSource, f.Card, f.Name, f.Rpm, f.Min, f.Max, true, false, Blocked, f.Print));
        if (_dimms is not null) s.AddRange(_dimms.Sensors);
        if (_disks is not null) s.AddRange(_disks.Sensors);
        return new(0, s, c);
    }

    public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long now)
    {
        var s = new List<SensorReading>(40); var c = new List<ControlReading>(12);
        void Add(string key, SensorKind kind, double? v) =>
            s.Add(v is not { } x || double.IsNaN(x) ? new(key, null, Quality.Missing, now) : Scale.Plausible(kind, x) ? new(key, Scale.Store(kind, x), Quality.Good, now) : new(key, null, Quality.Invalid, now));
        if (_cpu is not null)
            try
            {
                var (t, ccd) = _cpu.Read();
                Add(Cpu + 2, SensorKind.Temperature, t);
                for (var i = 0; i < ccd.Length; i++)
                {
                    if (!double.IsNaN(ccd[i])) _ccds.Add(i);
                    if (_ccds.Contains(i)) Add(Cpu + (3 + i), SensorKind.Temperature, ccd[i]);
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or InvalidOperationException)
            {
                s.Add(new(Cpu + 2, null, Quality.Timeout, now));
                foreach (var i in _ccds) s.Add(new(Cpu + (3 + i), null, Quality.Timeout, now));
            }
        if (_intel is not null)
            try { Add(Intel, SensorKind.Temperature, _intel.Read()); }
            catch (IOException) { s.Add(new(Intel, null, Quality.Timeout, now)); }
        if (_chip is not null)
            try
            {
                var r = _chip.Read(); _chipFails = 0;
                for (var i = 0; i < r.Temps.Length; i++) Add($"{Lpc}temperature/{i}", SensorKind.Temperature, r.Temps[i]);
                for (var i = 0; i < Nct6687.Channels; i++)
                {
                    if (r.Rpm[i] > 0) _seen |= (byte)(1 << i);
                    if ((_seen >> i & 1) == 0) continue;
                    Add($"{Lpc}fan/{i}", SensorKind.Rpm, r.Rpm[i]);
                    var duty = Nct6687.ToPct(r.Duty[i]);
                    Add($"{Lpc}control/{i}/duty", SensorKind.Duty, duty);
                    c.Add(new($"{Lpc}control/{i}", duty, EcOwner.Of((r.Manual >> i & 1) != 0, r.Command[i], _wrote[i]), Quality.Good, now));
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or InvalidOperationException)
            {
                if (_chipFails++ is 0 or 100) _log("Placa-mãe: " + e.Message);
                foreach (var d in Discover().Sensors.Where(d => d.Key.StartsWith(Lpc, StringComparison.Ordinal))) s.Add(new(d.Key, null, Quality.Timeout, now));
                for (var i = 0; i < Nct6687.Channels; i++) if ((_seen >> i & 1) != 0) c.Add(new($"{Lpc}control/{i}", null, ControlOwner.Unknown, Quality.Timeout, now));
            }
        if (_chip is not null)
        {
            if (now - _voltsAt >= VoltsMs)
                try { _voltsAt = now; _volts = _chip.Volts(); }
                catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or InvalidOperationException) { _volts = null; }
            for (var i = 0; i < Nct6687.Rails.Length; i++) s.Add(_volts is { } v ? double.IsNaN(v[i]) ? new($"{Lpc}voltage/{i}", null, Quality.Invalid, _voltsAt) : new($"{Lpc}voltage/{i}", Scale.Store(SensorKind.Voltage, v[i]), Quality.Good, _voltsAt) : new($"{Lpc}voltage/{i}", null, Quality.Timeout, now));
        }
        for (var i = 0; i < (_gpu?.Fans.Length ?? 0); i++) c.Add(_gpu!.Read(i, now));
        if (_dimms is not null) s.AddRange(_dimms.Last);
        if (_disks is not null) s.AddRange(_disks.Last);
        return (s, c);
    }

    private (int Board, int Gpu) Where(string control)
    {
        if (control.StartsWith(Lpc + "control/", StringComparison.Ordinal) && int.TryParse(control.AsSpan(Lpc.Length + 8), out var i) && i is >= 0 and < Nct6687.Channels && _chip is not null) return (i, -1);
        return (-1, _gpu is null ? -1 : Array.FindIndex(_gpu.Fans, f => f.Key == control));
    }
    public Held Bit(string control) => Where(control) switch { ( >= 0 and var b, _) => new((byte)(1 << b), 0), (_, >= 0 and var g) => new(0, (byte)(1 << g)), _ => default };

    public WriteOutcome Set(string control, double pct, int leaseMs)
    {
        if (Blocked is not null) return WriteOutcome.Rejected;
        switch (Where(control))
        {
            case ( >= 0 and var i, _):
                var v = Nct6687.ToByte(pct);
                if (_wrote[i] == v && (_chip!.Manual() >> i & 1) != 0) return WriteOutcome.Done;
                if (_wrote[i] is null && (_chip!.Manual() >> i & 1) != 0) return WriteOutcome.Rejected; // outro programa já está neste canal
                var before = _wrote[i];
                _wrote[i] = v;
                if (_chip!.Set(i, v)) return WriteOutcome.Done;
                // Sem confirmação não dá para saber o que ficou. Tenta voltar já
                if (_chip.Release((byte)(1 << i))) _wrote[i] = null; else _wrote[i] = before ?? v;
                return WriteOutcome.Failed;
            case (_, >= 0 and var g): return _gpu!.Set(g, pct) ? WriteOutcome.Done : WriteOutcome.Failed;
            default: return WriteOutcome.Rejected;
        }
    }

    public bool Release(string control)
    {
        switch (Where(control))
        {
            case ( >= 0 and var i, _): if (!_chip!.Release((byte)(1 << i))) return false; _wrote[i] = null; return true;
            case (_, >= 0 and var g): return _gpu!.Release(g);
            default: return false;
        }
    }

    public void Dispose() { _cpu?.Dispose(); _intel?.Dispose(); _bus?.Dispose(); _gpu?.Dispose(); _disks?.Dispose(); _dimms?.Dispose(); }
}
