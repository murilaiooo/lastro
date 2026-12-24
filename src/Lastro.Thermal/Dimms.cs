using Lastro.Core.Thermal;

namespace Lastro.Thermal;

/// <summary>
/// Temperatura dos pentes DDR5 pelo barramento SMBus principal, a cada 5 s, numa thread própria.
/// Só leitura: daqui não sai nenhum comando de escrita, e o barramento só é tocado com a trava que os outros monitores respeitam.
/// </summary>
internal sealed class Dimms : IDisposable
{
    private const int CadenceMs = 5000, Read = 1, ByteData = 2, WordData = 3, GiveUp = 5;
    private readonly PawnModule _io = new("SmbusPIIX4.bin");
    private readonly SharedLock _bus = new(@"Global\Access_SMBUS.HTP.Method");
    private readonly ManualResetEventSlim _stop = new();
    private readonly (int Address, SensorDescriptor Sensor)[] _found;
    private readonly Thread _thread;
    private volatile SensorReading[] _last;
    public IEnumerable<SensorDescriptor> Sensors => _found.Select(d => d.Sensor);
    public SensorReading[] Last => _last;

    public Dimms(string source, Func<long> clock)
    {
        try
        {
            if (!_bus.Enter(1000)) throw new TimeoutException("Outro programa está segurando o barramento da memória");
            try
            {
                if (_io.Call("ioctl_piix4_port_sel"u8, [-1], true) != 0) throw new InvalidOperationException("Outro programa trocou a porta do barramento da memória");
                _found = [.. Enumerable.Range(Spd5118.First, Spd5118.Count).Where(a => Ask(a, Spd5118.Type, WordData) is { } t && Spd5118.Is(t) && Ask(a, Spd5118.Capability, ByteData) is { } c && Spd5118.HasSensor(c))
                    .Select(a => (a, new SensorDescriptor($"lhm:/memory/dimm/{a - Spd5118.First}/temperature/0", SensorKind.Temperature, source, "Memória", $"Pente {a - Spd5118.First + 1}", CadenceMs)))];
            }
            finally { _bus.Leave(); }
            if (_found.Length == 0) throw new NotSupportedException("Nenhum pente de memória com sensor respondeu");
        }
        catch { _io.Dispose(); _bus.Dispose(); throw; }
        _last = [.. _found.Select(d => new SensorReading(d.Sensor.Key, null, Quality.Missing, clock()))];
        _thread = new(() =>
        {
            // Barramento que recusa várias vezes seguidas é deixado em paz até o componente reabrir
            for (var fails = 0; fails < GiveUp && !_stop.IsSet; _stop.Wait(CadenceMs)) fails = Round(clock) ? 0 : fails + 1;
            if (!_stop.IsSet) _last = [.. _found.Select(d => new SensorReading(d.Sensor.Key, null, Quality.Disconnected, clock()))];
        }) { Name = "Memória", IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private int? Ask(int address, byte register, int protocol)
    {
        try { return (int)_io.Call("ioctl_smbus_xfer"u8, [address, Read, register, protocol], true); } catch (IOException) { return null; }
    }

    /// <returns>Falso quando nenhum pente respondeu. Barramento ocupado por outro programa não conta como falha.</returns>
    private bool Round(Func<long> clock)
    {
        if (!_bus.Enter(200)) { _last = [.. _found.Select(d => new SensorReading(d.Sensor.Key, null, Quality.Timeout, clock()))]; return true; }
        var next = new SensorReading[_found.Length]; var any = false;
        try
        {
            for (var i = 0; i < next.Length; i++)
            {
                var (a, s) = _found[i];
                // Confere quem respondeu a cada vez: se outro programa trocou a porta ou a página, a leitura não vale
                var t = Ask(a, Spd5118.Type, WordData) is { } id && Spd5118.Is(id) ? Ask(a, Spd5118.Temperature, WordData) : null;
                any |= t is not null;
                next[i] = SensorReading.Of(s, t is { } w ? Spd5118.Celsius(w) : null, clock());
            }
        }
        finally { _bus.Leave(); }
        _last = next;
        return any;
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(2000)) { _io.Dispose(); _bus.Dispose(); }
    }
}
