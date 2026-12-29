using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Lastro.Core.Thermal;

namespace Lastro.Sources;

/// <summary>
/// Placas NVIDIA sem elevação: temperatura, rotação e acionamento de cada ventoinha. Só leitura.
/// Todas as placas, cada uma pela identidade dela, e não pela ordem. A energia fica em outra fonte: se uma falha, a outra segue.
/// </summary>
public sealed class NvmlThermal : IThermalProvider
{
    // A identidade vale até a próxima descoberta. Valores e qualidade são sempre novos.
    private sealed record Card(nint Dev, string Key, string Name, int Fans, string Print, double? Limit)
    {
        public SensorDescriptor Temperature { get; } = new(Key + "/temperature/0", SensorKind.Temperature, "Placa de vídeo", Name, "Núcleo", 5000, Limit);
        public Fan[] Channels { get; } = Enumerable.Range(0, Fans).Select(i =>
        {
            var label = Fans == 1 ? "Ventoinha" : $"Ventoinha {i + 1}";
            return new Fan(new($"{Key}/fan/{i}", SensorKind.Rpm, "Placa de vídeo", Name, label, 5000),
                new($"{Key}/duty/{i}", SensorKind.Duty, "Placa de vídeo", Name, label, 5000), $"{Key}/control/{i}");
        }).ToArray();
    }
    private sealed record Fan(SensorDescriptor Rpm, SensorDescriptor Duty, string Control);
    private List<Card> _cards = [];
    // A chave é a mesma do histórico já gravado
    private static readonly SensorDescriptor MemoryKey = new("lhm:/gpu-nvidia/0/temperature/3", SensorKind.Temperature, "Placa de vídeo", "", "Memória", 5000);
    private NvMemoryTemperature? _memory; private SensorDescriptor? _memorySensor; private bool _looked;
    private HashSet<string> _rpmKnown = new(StringComparer.Ordinal);
    public string Name => "Placa de vídeo";

    public NvmlThermal()
    {
        if (!GpuMeter.Nvml) throw new InvalidOperationException("Este PC não tem placa NVIDIA");
        NvidiaGpu.Load();
        Check(nvmlInit_v2());
    }

    private void RefreshCards()
    {
            var cards = new List<Card>();
            Check(nvmlDeviceGetCount_v2(out var n));
            var b = new byte[96];
            for (uint i = 0; i < n; i++)
            {
                Check(nvmlDeviceGetHandleByIndex_v2(i, out var d));
                Check(nvmlDeviceGetUUID(d, b, b.Length));
                // O número de série não sai daqui: a chave leva só um resumo curto
                var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Text(b))))[..8];
                var name = nvmlDeviceGetName(d, b, b.Length) == 0 ? Text(b) : "Placa NVIDIA";
                var bios = nvmlDeviceGetVbiosVersion(d, b, b.Length) == 0 ? Text(b) : "";
                var key = "nvml:" + id;
                if (cards.Any(c => c.Key == key)) throw new InvalidOperationException("Identidade NVIDIA duplicada");
                var rc = nvmlDeviceGetNumFans(d, out var fans);
                var count = rc == 0 ? (int)Math.Min(fans, 8) : rc == 3 ? 0 : _cards.FirstOrDefault(c => c.Key == key)?.Fans ?? 0;
                cards.Add(new(d, key, name, count, $"{name}/{bios}/{id}", Limit(d)));
            }
            cards.Sort((a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
            _cards = cards;
    }

    public Core.Thermal.Inventory Discover()
    {
        RefreshCards();
        var s = new List<SensorDescriptor>(); var c = new List<ControlDescriptor>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in _cards)
        {
            s.Add(g.Temperature);
            for (uint i = 0; i < g.Fans; i++)
            {
                var channel = g.Channels[i];
                var rpmKey = channel.Rpm.Key;
                var rpm = Rpm(g.Dev, i) is not null || _rpmKnown.Contains(rpmKey);
                if (rpm) known.Add(rpmKey);
                if (rpm) s.Add(channel.Rpm);
                s.Add(channel.Duty);
                c.Add(new(channel.Control, Name, g.Name, channel.Duty.Name, rpm ? rpmKey : null, 0, 100, false, false,
                    "Comandar a placa de vídeo exige o componente de sensores", g.Print));
            }
        }
        _rpmKnown = known;
        if (!_looked && _cards.Count == 1)
        {
            _looked = true;
            _memory = NvMemoryTemperature.Open(_cards[0].Name);
            _memorySensor = _memory is null ? null : MemoryKey with { Hardware = _cards[0].Name };
        }
        if (_memorySensor is { } m) s.Add(m);
        return new(0, s, c);
    }

    public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long now)
    {
        // Em notebook com duas placas, perguntar acordaria a que está dormindo
        if (Hybrid.Skip()) return Sleeping(now);
        int fans = 0;
        foreach (var card in _cards) fans += card.Fans;
        var s = new List<SensorReading>(_cards.Count + 2 * fans);
        var c = new List<ControlReading>(fans);
        var ok = false;
        void Add(SensorDescriptor sensor, double? v) { ok |= v is not null; s.Add(SensorReading.Of(sensor, v, now)); }
        foreach (var g in _cards)
        {
            Add(g.Temperature, nvmlDeviceGetTemperature(g.Dev, 0, out var t) == 0 ? t : null);
            for (uint i = 0; i < g.Fans; i++)
            {
                var channel = g.Channels[i];
                Add(channel.Rpm, Rpm(g.Dev, i));
                double? duty = nvmlDeviceGetFanSpeed_v2(g.Dev, i, out var p) == 0 && p <= 100 ? p : null;
                Add(channel.Duty, duty);
                // Política 0 é a automática da placa. 1 quer dizer que algum programa fixou a velocidade
                var owner = nvmlPolicy(g.Dev, i) switch { 0 => ControlOwner.Firmware, 1 => ControlOwner.Other, _ => ControlOwner.Unknown };
                c.Add(new(channel.Control, duty, owner, duty is null ? Quality.Missing : Quality.Good, now));
            }
        }
        if (_memorySensor is { } memory) Add(memory, _memory!.Read());
        return ok || _cards.Count == 0 ? (s, c) : throw new InvalidOperationException("A placa de vídeo parou de responder");
    }

    private (IReadOnlyList<SensorReading>, IReadOnlyList<ControlReading>) Sleeping(long now)
    {
        var s = new List<SensorReading>();
        void Add(SensorDescriptor d) => s.Add(new(d.Key, null, Quality.Asleep, now));
        foreach (var g in _cards) { Add(g.Temperature); foreach (var f in g.Channels) { Add(f.Rpm); Add(f.Duty); } }
        if (_memorySensor is { } m) Add(m);
        return (s, [.. _cards.SelectMany(g => g.Channels).Select(f => new ControlReading(f.Control, null, ControlOwner.Unknown, Quality.Asleep, now))]);
    }

    /// <summary>A própria placa diz até onde pode trabalhar (3) ou, nas que não dizem, a partir de quando ela se segura (1).</summary>
    private static double? Limit(nint dev)
    {
        foreach (var kind in new[] { 3, 1 })
            try { if (nvmlDeviceGetTemperatureThreshold(dev, kind, out var c) == 0 && c is >= 70 and <= 110) return c; } catch (EntryPointNotFoundException) { return null; }
        return null;
    }
    private static double? Rpm(nint dev, uint fan)
    {
        var f = new FanRpm { Version = (uint)Marshal.SizeOf<FanRpm>() | 1u << 24, Fan = fan };
        try { return nvmlDeviceGetFanSpeedRPM(dev, ref f) == 0 ? f.Rpm : null; } catch (EntryPointNotFoundException) { return null; } // driver antigo
    }
    private static int? nvmlPolicy(nint dev, uint fan) { try { return nvmlDeviceGetFanControlPolicy_v2(dev, fan, out var p) == 0 ? (int)p : null; } catch (EntryPointNotFoundException) { return null; } }

    public void Dispose() => _ = nvmlShutdown();
    private static string Text(byte[] b) => Encoding.ASCII.GetString(b, 0, Math.Max(0, Array.IndexOf(b, (byte)0)));
    private static void Check(int rc) { if (rc != 0) throw new InvalidOperationException($"A NVML devolveu o código {rc}"); }
    private struct FanRpm { public uint Version, Fan, Rpm; }
    [DllImport("nvml")] private static extern int nvmlInit_v2();
    [DllImport("nvml")] private static extern int nvmlShutdown();
    [DllImport("nvml")] private static extern int nvmlDeviceGetCount_v2(out uint n);
    [DllImport("nvml")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint dev);
    [DllImport("nvml")] private static extern int nvmlDeviceGetUUID(nint dev, byte[] uuid, int len);
    [DllImport("nvml")] private static extern int nvmlDeviceGetName(nint dev, byte[] name, int len);
    [DllImport("nvml")] private static extern int nvmlDeviceGetVbiosVersion(nint dev, byte[] v, int len);
    [DllImport("nvml")] private static extern int nvmlDeviceGetNumFans(nint dev, out uint n);
    [DllImport("nvml")] private static extern int nvmlDeviceGetTemperature(nint dev, int sensor, out uint c);
    [DllImport("nvml")] private static extern int nvmlDeviceGetTemperatureThreshold(nint dev, int kind, out uint c);
    [DllImport("nvml")] private static extern int nvmlDeviceGetFanSpeed_v2(nint dev, uint fan, out uint pct);
    [DllImport("nvml")] private static extern int nvmlDeviceGetFanSpeedRPM(nint dev, ref FanRpm f);
    [DllImport("nvml")] private static extern int nvmlDeviceGetFanControlPolicy_v2(nint dev, uint fan, out uint policy);
}

/// <summary>Temperatura dos SSDs NVMe pela página de saúde, a cada 30 s. Os discos SATA pedem administrador e vêm do componente de sensores.</summary>
public sealed class NvmeThermal : IThermalProvider
{
    private const int CadenceMs = 30_000;
    private readonly (PhysicalDisk Disk, SensorDescriptor Sensor)[] _disks;
    private SensorReading[] _last = [];
    private long _next;
    public string Name => "Discos";
    public NvmeThermal()
    {
        var all = PhysicalDisk.All();
        var disks = new List<(PhysicalDisk, SensorDescriptor)>();
        foreach (var disk in all)
        {
            if (!disk.Nvme) { disk.Dispose(); continue; }
            var key = $"nvme:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(disk.Model + disk.Serial)))[..8]}/temperature/0";
            disks.Add((disk, new(key, SensorKind.Temperature, Name, disk.Model, "Temperatura", CadenceMs)));
        }
        _disks = [.. disks];
        if (_disks.Length == 0) throw new InvalidOperationException("Este PC não tem SSD NVMe");
    }
    public Core.Thermal.Inventory Discover() => new(0, [.. _disks.Select(d => d.Sensor)], []);
    public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long now)
    {
        if (now >= _next)
        {
            _next = now + CadenceMs - 900;
            _last = new SensorReading[_disks.Length];
            for (var i = 0; i < _disks.Length; i++)
            {
                var (disk, sensor) = _disks[i];
                _last[i] = SensorReading.Of(sensor, disk.Health()?.TempC, now);
            }
        }
        return (_last, []);
    }
    public void Dispose() { foreach (var (d, _) in _disks) d.Dispose(); }
}

/// <summary>Arquivos .sensor: a primeira linha é um número em °C. Só nomes simples, dentro de uma pasta fixa, sem atalhos.</summary>
public sealed class SensorFiles(string folder)
{
    private readonly Dictionary<string, (long At, DateTime Modified, Value Reading)> _seen = new(StringComparer.OrdinalIgnoreCase);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    public string Folder => folder;
    public Value Read(FileSensor f, long now)
    {
        if (!ThermalProfile.SafeFile(f.File) || f.StaleS is < 2 or > 3600) return Value.None("Nome ou validade de arquivo recusados");
        var name = f.File.Split('.', 2)[0].TrimEnd();
        if (name.Equals("CON", StringComparison.OrdinalIgnoreCase) || name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AUX", StringComparison.OrdinalIgnoreCase) || name.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            name.Length == 4 && char.IsAsciiDigit(name[3]) && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)))
            return Value.None("Nome de arquivo reservado");

        if (!_seen.TryGetValue(f.File, out var entry) || now < entry.At || now - entry.At >= 1000)
        {
            var (modified, reading) = ReadFile(f.File);
            if (_seen.Count >= 128) _seen.Clear();
            _seen[f.File] = entry = (now, modified, reading);
        }
        if (entry.Reading.V is null) return entry.Reading;
        var age = DateTime.UtcNow - entry.Modified;
        return age < TimeSpan.Zero ? Value.None("O arquivo do sensor tem data futura")
            : age.TotalSeconds > f.StaleS ? Value.None("O arquivo do sensor está velho") : entry.Reading;
    }

    private (DateTime Modified, Value Reading) ReadFile(string file)
    {
        try
        {
            const uint noFollow = 0x00200000, backupSemantics = 0x02000000, openExisting = 3, genericRead = 0x80000000;
            const uint shareRead = 1, shareWrite = 2;
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (root is not { Length: 3 } || root[1] != ':') return (default, Value.None("A pasta do sensor precisa ser local"));
            // O handle da pasta impede que ela seja trocada entre validação e abertura.
            using var directory = Native.CreateFileW(folder, 0x80, shareRead | shareWrite, 0, openExisting, noFollow | backupSemantics, 0);
            if (directory.IsInvalid || (File.GetAttributes(directory) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline)) != FileAttributes.Directory)
                return (default, Value.None("A pasta do sensor não é uma pasta local disponível"));
            using var handle = Native.CreateFileW(Path.Combine(folder, file), genericRead, shareRead, 0, openExisting, noFollow, 0);
            if (handle.IsInvalid) return (default, Value.None("O arquivo do sensor não abriu"));
            if ((File.GetAttributes(handle) & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Offline)) != 0)
                return (default, Value.None("O arquivo do sensor não é um arquivo local disponível"));
            var modified = File.GetLastWriteTimeUtc(handle);
            using var stream = new FileStream(handle, FileAccess.Read, 64);
            Span<byte> buffer = stackalloc byte[257];
            var n = stream.ReadAtLeast(buffer, buffer.Length, false);
            var newline = buffer[..n].IndexOf((byte)'\n');
            var length = newline < 0 ? n : newline;
            if (length > 256) return (modified, Value.None("A primeira linha do sensor é grande demais"));
            var line = StrictUtf8.GetString(buffer[..length]).TrimStart('\uFEFF').Trim();
            return (modified, double.TryParse(line, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var c)
                && Scale.Plausible(SensorKind.Temperature, c) ? new(c) : Value.None("O arquivo do sensor não tem um número válido"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return (default, Value.None("O arquivo do sensor não pôde ser lido"));
        }
    }
}
