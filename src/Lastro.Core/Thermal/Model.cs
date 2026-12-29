namespace Lastro.Core.Thermal;

/// <summary>Escala do valor guardado: milésimos de grau, RPM inteiro, décimos de por cento, milésimos de volt.</summary>
public enum SensorKind { Temperature = 1, Rpm = 2, Duty = 3, Voltage = 4 }

/// <summary>Por que não há valor, ou por que ele não serve para decidir. Zero é "bom".</summary>
public enum Quality : byte { Good = 0, Missing = 1, Stale = 2, Invalid = 3, Timeout = 4, AccessDenied = 5, Asleep = 6, Disconnected = 7, NotSupported = 8, Paused = 9 }

public static class Scale
{
    public static double Of(SensorKind k) => k switch { SensorKind.Temperature or SensorKind.Voltage => 1000, SensorKind.Rpm => 1, _ => 10 };
    public static long Store(SensorKind k, double v) => (long)Math.Round(v * Of(k));
    public static double Show(SensorKind k, double stored) => stored / Of(k);
    /// <summary>Leitura que a física não permite. O chip responde isto quando o pino está solto.</summary>
    public static bool Plausible(SensorKind k, double v) => double.IsFinite(v) && k switch
    {
        SensorKind.Temperature => v is > -40 and < 150 && v != 0,
        SensorKind.Rpm => v is >= 0 and < 30_000,
        SensorKind.Voltage => v is > .2 and < 16,
        _ => v is >= 0 and <= 100,
    };
}

/// <param name="Key">Identidade estável: origem, peça e canal. Não muda entre partidas nem com a ordem em que o Windows acha as peças.</param>
/// <param name="LimitC">Até quanto o fabricante deixa esta peça trabalhar. Nulo quando não se sabe.</param>
public sealed record SensorDescriptor(string Key, SensorKind Kind, string Source, string Hardware, string Name, int CadenceMs, double? LimitC = null);

/// <param name="Value">Na escala de <see cref="Scale"/>. Nulo sempre vem com motivo.</param>
/// <param name="AtMs">Tempo do PC em que a fonte foi lida.</param>
public sealed record SensorReading(string Key, long? Value, Quality Why, long AtMs)
{
    public static SensorReading Of(SensorDescriptor d, double? v, long at) =>
        v is not { } x ? new(d.Key, null, Quality.Missing, at) : Scale.Plausible(d.Kind, x) ? new(d.Key, Scale.Store(d.Kind, x), Quality.Good, at) : new(d.Key, null, Quality.Invalid, at);
}

public enum ControlOwner { Unknown, Firmware, Lastro, Other }

/// <param name="Rpm">Tacômetro do mesmo canal, quando a fonte informa.</param>
/// <param name="CanZero">O equipamento aceita parar. Falso até prova em contrário.</param>
/// <param name="Critical">Processador ou bomba: nunca para.</param>
/// <param name="Blocked">Por que o Lastro não pode comandar. Nulo quando pode.</param>
/// <param name="Print">Placa, BIOS, chip e canal. Perfil e calibração só valem com a mesma impressão.</param>
/// <param name="Proven">Falso quando o comando nunca foi conferido numa peça igual. O motor confere na hora se a ventoinha obedece, e a tela avisa.</param>
public sealed record ControlDescriptor(string Key, string Source, string Hardware, string Name, string? Rpm, double MinPct, double MaxPct, bool CanZero, bool Critical, string? Blocked, string Print, bool Proven = true);

public sealed record ControlReading(string Key, double? DutyPct, ControlOwner Owner, Quality Why, long AtMs);

public sealed record Inventory(int Epoch, IReadOnlyList<SensorDescriptor> Sensors, IReadOnlyList<ControlDescriptor> Controls)
{
    public static readonly Inventory Empty = new(0, [], []);
}

/// <summary>Um retrato inteiro, publicado de uma vez. Quem lê nunca vê metade de um e metade de outro.</summary>
public sealed record ThermalSnapshot(long Seq, int Epoch, long AtMs, IReadOnlyDictionary<string, SensorReading> Sensors, IReadOnlyDictionary<string, ControlReading> Controls)
{
    public static readonly ThermalSnapshot Empty = new(0, 0, 0, new Dictionary<string, SensorReading>(), new Dictionary<string, ControlReading>());
}

/// <summary>Fonte de sensores. Só leitura: quem sabe escrever implementa também <see cref="IControlWriter"/>.</summary>
public interface IThermalProvider : IDisposable
{
    string Name { get; }
    Inventory Discover();
    /// <summary>Lê só o que venceu. Nunca acorda disco parado.</summary>
    (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long nowMs);
}

public enum WriteOutcome { Done, Rejected, Failed }

/// <summary>
/// Comando de ventoinha. Só existe do lado autorizado. O empréstimo vence sozinho: sem renovação, quem tem o hardware devolve ao firmware.
/// </summary>
public interface IControlWriter
{
    WriteOutcome Set(string control, double pct, int leaseMs);
    /// <returns>Verdadeiro quando o equipamento confirma que o firmware voltou a mandar.</returns>
    bool Release(string control);
}

public interface IThermalClock { long Ms { get; } }

/// <summary>De que peça é o sensor, pela chave da fonte.</summary>
public static class SensorGroup
{
    /// <summary>Entrada do chip que parece solta. Aparece na lista de sensores, mas não entra em resumo nem em máxima.</summary>
    public static bool Unsure(string name) => name.Contains("não confirmada", StringComparison.OrdinalIgnoreCase);
    /// <summary>Ventoinha comandada pelo firmware de um notebook.</summary>
    public static bool Laptop(string key) => key.Contains("/" + LaptopChip.Prefix, StringComparison.Ordinal);
    /// <returns>cpu, gpu, nvme ou board.</returns>
    public static string Of(string key) => key.Contains("cpu/", StringComparison.OrdinalIgnoreCase) ? "cpu" : key.StartsWith("nvml:", StringComparison.Ordinal) || key.Contains("gpu", StringComparison.OrdinalIgnoreCase) || key.Contains("NVApi", StringComparison.Ordinal) ? "gpu" : key.Contains("nvme", StringComparison.OrdinalIgnoreCase) || key.StartsWith("sata:", StringComparison.Ordinal) ? "nvme" : "board";
}
