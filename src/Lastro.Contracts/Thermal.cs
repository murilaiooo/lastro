using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Lastro.Core.Thermal;

namespace Lastro.Contracts;

// Térmica e ventilação. Os números vêm na unidade da tela: °C, RPM e %.

/// <param name="Id">Número no banco. Estável entre partidas.</param>
/// <param name="Why">Motivo da ausência. <see cref="Quality.Good"/> quando há valor.</param>
public sealed record SensorRow(long Id, string Key, SensorKind Kind, string Source, string Hardware, string Name, string? Alias, bool Favorite, bool Hidden, double? Value, Quality Why, long AgeMs, int CadenceMs, bool Present)
{
    [JsonIgnore] public string Title => Alias ?? Name;
}
/// <param name="Mode">Estado do canal.</param>
/// <param name="Proven">Falso quando o comando nunca foi conferido numa peça igual a esta.</param>
/// <param name="NameId">Sensor que guarda o nome dado pela pessoa a este controle.</param>
/// <param name="AskedPct">O que o Lastro pediu. Nulo quando quem manda é o firmware.</param>
public sealed record ControlRow(string Key, string Source, string Hardware, string Name, string? Alias, string? Rpm, double? DutyPct, double? RpmNow, ControlOwner Owner, ChannelState Mode, string? Curve, double? AskedPct, double MinPct, double MaxPct, bool CanZero, bool Critical, string? Blocked, bool Calibrated, string? Note, long? NameId, bool Proven = true);
/// <param name="Control">Nulo quando o controle existe e está autorizado. Senão, por que está desligado.</param>
/// <param name="Simulated">Placa de mentira: nada aqui é deste PC.</param>
/// <param name="Profile">Revisão do perfil que vale agora.</param>
public sealed record ThermalLive(long Seq, int Epoch, long UtcMs, SensorRow[] Sensors, ControlRow[] Controls, string? Control, bool Simulated, int? Profile, SourceState[] Sources, AlertRow[] Alerts, SinkRow[] Nodes);
/// <summary>Valor de agora de uma curva ou de um sensor criado pela pessoa.</summary>
public sealed record SinkRow(string Id, double? Value, string? Why);
public sealed record AlertRow(string Rule, string Text, int Severity, long SinceUtcMs, bool Silenced);

public sealed record ThermalSeriesRequest(long[] Ids, long FromUtcMs, int StepS, int Count);
/// <param name="Mean">Números de 4 bytes em sequência, um por passo. NaN é ausência.</param>
/// <param name="Cover">De 0 a 1: quanto do passo teve leitura.</param>
public sealed record SensorLine(long Id, byte[] Mean, byte[] Min, byte[] Max, byte[] Cover)
{
    public static byte[] Pack(float[] v) => MemoryMarshal.AsBytes(v.AsSpan()).ToArray();
    public static float[] Unpack(byte[] b) => MemoryMarshal.Cast<byte, float>(b).ToArray();
}
/// <param name="ResolutionS">Maior trecho que entrou na conta: 0 são as leituras.</param>
public sealed record ThermalSeriesReply(long FromUtcMs, int StepS, int ResolutionS, SensorLine[] Lines);
public sealed record SensorStat(long Id, double Min, double Max, double Mean, double First, double Last, long MinUtcMs, long MaxUtcMs, long CovMs);
public sealed record ThermalEventRow(long Id, long UtcMs, long? EndUtcMs, string Kind, int Severity, string? Subject, string Detail);
public sealed record SensorEditRequest(long Id, string? Alias, bool Favorite, bool Hidden);

/// <param name="Cost">Bytes que a cota conta, por camada: leituras, minuto, hora, dia.</param>
/// <param name="OldestUtcMs">Dado mais antigo de cada camada.</param>
/// <param name="PinnedCost">Guardado em volta de quedas, alertas e sessões. Nunca sai sozinho.</param>
/// <param name="JournalBytes">Quadros dentro do detalhe de 2 s. Fora da cota: vencem com ele.</param>
public sealed record ThermalStorage(long[] Cost, long[] Blocks, long?[] OldestUtcMs, long PinnedCost, long FixedCost, long JournalBytes, QuotaPolicy Policy, QuotaPolicy? Waiting, long? WaitingUtcMs, bool QuotaBlocked, bool VolumeLow,
    long DbBytes, long FreeInDb, long WalBytes, long BackupBytes, long VolumeFree, long VolumeTotal, Rate Rate, ThermalEventRow? LastClean)
{
    [JsonIgnore] public long Used => Cost.Sum() + FixedCost;
}
/// <param name="MinimumBytes">Menor limite que funciona com o que está protegido.</param>
public sealed record QuotaPreview(long FreedBytes, long BlocksOut, long?[] OldestAfterUtcMs, bool Blocked, long MinimumBytes, bool Shrinks);

public sealed record ProfileRow(int Revision, string Profile, string Name, string Origin, long CreatedUtcMs, long? ApprovedUtcMs, bool Active);
/// <summary>O perfil viaja como texto: é o mesmo formato do arquivo exportado.</summary>
public sealed record ProfileSave(string Json, string Origin);
public sealed record SilenceRequest(string Rule, int Minutes);
public sealed record ThermalStatsRequest(long[] Ids, long FromUtcMs, long ToUtcMs);
public sealed record ProfileCheck(ProfileIssue[] Issues, int? Revision) { [JsonIgnore] public bool Ok => !Issues.Any(i => i.Fatal); }
public sealed record RevisionRequest(int Revision);
public sealed record ManualRequest(string Control, double Pct);
/// <param name="Control">Nulo devolve todos.</param>
public sealed record ReleaseRequest(string? Control);
/// <param name="Rpm">Medidor a usar quando o controle não diz qual é o dele.</param>
public sealed record CalibrateRequest(string Control, string? Rpm = null);
public sealed record PairRequest(string Control);
public sealed record CalibrationStatus(string Control, string Step, double Done, CalibrationResult? Result, string? Error, bool Running, bool Simulated, PairingResult? Pairing = null);
public sealed record CalibrationNow(CalibrationStatus? Status);
