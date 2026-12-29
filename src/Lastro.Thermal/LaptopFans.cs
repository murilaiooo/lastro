using Lastro.Core.Thermal;

namespace Lastro.Thermal;

/// <summary>
/// Rotação das ventoinhas de notebook, pela porta que o próprio fabricante oferece no WMI. Só pergunta: nenhum valor é gravado, e quem manda nelas é o firmware.
/// Roda em thread própria, porque o firmware pode demorar. Ventoinha que nunca girou não aparece.
/// </summary>
internal sealed class LaptopFans : IDisposable
{
    private const int CadenceMs = 5000, StaleMs = 20_000;
    private readonly string _source, _maker; private readonly Func<Wmi, int?[]> _ask; private readonly Func<long> _clock; private readonly string _space;
    private readonly ManualResetEventSlim _stop = new(); private readonly Thread _thread;
    private volatile State _now = new([], 0);
    private sealed record State(int?[] Rpm, long At);
    private volatile int _seen; // um bit por ventoinha que já girou

    private LaptopFans(string maker, string source, string space, Func<Wmi, int?[]> ask, Func<long> clock)
    {
        (_maker, _source, _space, _ask, _clock) = (maker, source, space, ask, clock);
        _thread = new(Loop) { Name = "Ventoinhas do notebook", IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Loop()
    {
        Wmi? wmi = null; var fails = 0;
        while (!_stop.IsSet)
        {
            try
            {
                wmi ??= new(_space);
                var r = _ask(wmi);
                for (var i = 0; i < Math.Min(r.Length, 8); i++) if (r[i] > 0) _seen |= 1 << i;
                if (r.Length > 0) (_now, fails) = (new(r, _clock()), 0); else fails++;
            }
            catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException or OutOfMemoryException) { wmi?.Dispose(); wmi = null; fails++; }
            // Modelo que não oferece a leitura: pergunta cada vez menos
            _stop.Wait(fails < 3 ? CadenceMs : fails < 10 ? 60_000 : 900_000);
        }
        wmi?.Dispose();
    }

    private IEnumerable<int> Known => Enumerable.Range(0, 8).Where(i => (_seen >> i & 1) != 0);
    private string Key(int i) => $"lastro:/laptop/{_maker}/fan/{i}";
    public IEnumerable<SensorDescriptor> Sensors => Known.Select(i => new SensorDescriptor(Key(i), SensorKind.Rpm, _source, "Notebook", $"Ventoinha {i + 1}", CadenceMs));
    public IEnumerable<SensorReading> Last
    {
        get
        {
            var (now, at) = (_now, _clock());
            return Known.Select(i => at - now.At > StaleMs ? new SensorReading(Key(i), null, Quality.Timeout, at) : i < now.Rpm.Length && now.Rpm[i] is { } v ? new(Key(i), v, Quality.Good, now.At) : new(Key(i), null, Quality.Missing, at));
        }
    }

    public static LaptopFans Open(string maker, string source, Func<long> clock)
    {
        bool Is(string name) => maker.Contains(name, StringComparison.OrdinalIgnoreCase);
        const string Root = @"ROOT\WMI";
        LaptopFans New(string id, Func<Wmi, int?[]> ask, string space = Root) => new(id, source, space, ask, clock);
        if (Is("LENOVO")) return New("lenovo", w => Each(w, "LENOVO_OTHER_METHOD", "GetFeatureValue", Enumerable.Range(0, 4).Select(LaptopRpm.LenovoAsk), (i, a) => i.Put("IDs", a), o => LaptopRpm.Lenovo(o.Number("value"))));
        if (Is("ASUS")) return New("asus", w => Each(w, "AsusAtkWmi_WMNB", "DSTS", LaptopRpm.AsusAsk, (i, a) => i.Put("Device_ID", a), o => LaptopRpm.Asus(o.Number("device_status"))));
        if (Is("Acer")) return New("acer", w => Each(w, "AcerGamingFunction", "GetGamingSysInfo", LaptopRpm.AcerAsk, (i, a) => i.Put("gmInput", a), o => LaptopRpm.Acer(o.Number("gmOutput"))));
        if (Is("Dell") || Is("Alienware")) return New("dell", w => One(w, "DDVWmiMethodFunction", "FanSensorInformation", i => i.Put("arg2", 0), o => LaptopRpm.Dell(o.Bytes("RawData"))));
        if (Is("Micro-Star") || Is("MSI")) return New("msi", w =>
        {
            using var shape = w.Class("Package_32"); if (shape is null) return [];
            using var ask = shape.New(); ask.Put("Bytes", new byte[32]);
            return One(w, "MSI_ACPI", "Get_Fan", i => i.Put("Data", ask), o => { using var d = o.Inner("Data"); return LaptopRpm.Msi(d?.Bytes("Bytes")); });
        });
        if (Is("HP") || Is("Hewlett")) return New("hp", w =>
        {
            using var shape = w.Class("hpqBDataIn"); if (shape is null) return [];
            return Each(w, "hpqBIntM", "hpqBIOSInt4", [0u, 1u], (i, a) =>
            {
                using var ask = shape.New();
                ask.Put("Sign", "SECU"u8.ToArray()).Put("Command", 0x20008).Put("CommandType", 0x11).Put("Size", 4).Put("hpqBData", [(byte)a, 0, 0, 0]);
                i.Put("InData", ask);
            }, o => { using var d = o.Inner("OutData"); return d?.Number("rwReturnCode") == 0 ? LaptopRpm.Hp(d.Bytes("Data")) : null; });
        });
        throw new NotSupportedException("Este fabricante não oferece a rotação das ventoinhas");
    }

    private static int?[] Each(Wmi w, string type, string method, IEnumerable<uint> asks, Action<Wmi.Item, uint> fill, Func<Wmi.Item, int?> read) =>
        With(w, type, method, (path, shape) => asks.Select(a => { using var i = shape.New(); fill(i, a); using var o = w.Run(path, method, i); return o is null ? null : read(o); }).ToArray());
    private static int?[] One(Wmi w, string type, string method, Action<Wmi.Item> fill, Func<Wmi.Item, int?[]> read) =>
        With(w, type, method, (path, shape) => { using var i = shape.New(); fill(i); using var o = w.Run(path, method, i); return o is null ? [] : read(o); });
    private static int?[] With(Wmi w, string type, string method, Func<string, Wmi.Item, int?[]> talk)
    {
        using var c = w.Class(type); using var shape = c?.Method(method);
        if (shape is null) return [];
        var all = w.Query("SELECT * FROM " + type);
        try { return all.FirstOrDefault()?.Text("__PATH") is { } path && talk(path, shape) is var r && r.Any(x => x is not null) ? r : []; }
        finally { foreach (var x in all) x.Dispose(); }
    }
    public void Dispose() { _stop.Set(); _thread.Join(1000); }
}
