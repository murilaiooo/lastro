using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Lastro.Core.Thermal;

namespace Lastro.Contracts;

// Conversa entre o serviço e o componente de sensores, que é o único com acesso à placa-mãe.
// Ele não abre o banco, não recebe caminho nem comando livre, e só conhece estes cinco pedidos.

/// <param name="WhyNoWrite">Por que não aceita comando de ventoinha. Nulo quando aceita.</param>
public sealed record BrokerHello(string Engine, bool Simulated, string? WhyNoWrite);
/// <param name="Epoch">A versão da lista de peças que quem pede já tem.</param>
/// <param name="Fast">Alguém está olhando ou o Lastro comanda: ler a cada segundo. Senão, a cada três.</param>
public sealed record BrokerReadRequest(int Epoch, bool Fast = false);
public sealed record BrokerReadReply(int Epoch, Inventory? Inventory, SensorReading[] Sensors, ControlReading[] Controls, string? WhyNoWrite);
public sealed record BrokerSetRequest(string Control, double Pct, int LeaseMs);
public sealed record BrokerReleaseRequest(string Control);

/// <summary>O componente é nativo e não gera código em tempo de execução: estes são os únicos formatos que ele conhece.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(BrokerHello))]
[System.Text.Json.Serialization.JsonSerializable(typeof(BrokerReadRequest))]
[System.Text.Json.Serialization.JsonSerializable(typeof(BrokerReadReply))]
[System.Text.Json.Serialization.JsonSerializable(typeof(BrokerSetRequest))]
[System.Text.Json.Serialization.JsonSerializable(typeof(BrokerReleaseRequest))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
public sealed partial class BrokerJson : System.Text.Json.Serialization.JsonSerializerContext
{
    public static byte[] Encode<T>(T v) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(v, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)Default.GetTypeInfo(typeof(T))!);
    public static T Read<T>(Frame f) => System.Text.Json.JsonSerializer.Deserialize(f.Body, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)Default.GetTypeInfo(typeof(T))!) ?? throw new InvalidDataException("Corpo vazio.");
}

/// <summary>O serviço usa isto como uma fonte qualquer. Todo pedido tem prazo curto.</summary>
public sealed class BrokerClient(string pipe, SecurityIdentifier[] owners) : IThermalProvider, IControlWriter
{
    public const string Installed = "Lastro.Sensores", Development = "Lastro.Sensores.dev";
    private readonly Lock _lock = new();
    private NamedPipeClientStream? _s; private uint _id; private int _epoch = -1;
    private Inventory _inv = Inventory.Empty;
    public string Name => "Placa-mãe e processador";
    public string? WhyNoWrite { get; private set; } = "O componente de sensores não respondeu";
    public bool Simulated { get; private set; }
    public string Engine { get; private set; } = "";
    public volatile bool Fast;
    /// <summary>A lista de peças que veio na última leitura em que ela mudou.</summary>
    public Inventory Known => _inv;

    private T Ask<T>(Op op, object? q, int ms)
    {
        lock (_lock)
        {
            try
            {
                using var limit = new CancellationTokenSource(ms);
                if (_s is not { IsConnected: true })
                {
                    _s?.Dispose();
                    _s = PipeClient.OpenLocal(pipe);
                    try { _s.ConnectAsync(200, limit.Token).GetAwaiter().GetResult(); } catch (TimeoutException) { throw new IOException("O componente de sensores não está instalado ou não está aberto"); }
                    // Só um processo de administrador consegue criar um canal com este dono: um impostor sem elevação não passa
                    if (_s.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier o || !owners.Contains(o)) throw new IOException("Outro programa está usando o nome do componente de sensores");
                    _epoch = -1;
                }
                var id = ++_id;
                var body = q is null ? [] : System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(q, BrokerJson.Default.GetTypeInfo(q.GetType())!);
                Frame.WriteAsync(_s, op, id, body, limit.Token).GetAwaiter().GetResult();
                var r = Frame.ReadAsync(_s, 1 << 20, limit.Token).GetAwaiter().GetResult() ?? throw new IOException("O componente de sensores fechou a conexão");
                if (r.Id != id) throw new InvalidDataException("Resposta fora de ordem");
                return r.Op == Op.Error ? throw new ServiceError(BrokerJson.Read<string>(r)) : BrokerJson.Read<T>(r);
            }
            catch (Exception e) when (e is not ServiceError)
            {
                _s?.Dispose(); _s = null;
                if (e is OperationCanceledException) throw new IOException("O componente de sensores demorou demais", e);
                throw;
            }
        }
    }

    public Inventory Discover()
    {
        var h = Ask<BrokerHello>(Op.BrokerHello, null, 3000);
        (Engine, Simulated, WhyNoWrite) = (h.Engine, h.Simulated, h.WhyNoWrite);
        Read(0);
        return _inv;
    }
    public (IReadOnlyList<SensorReading> Sensors, IReadOnlyList<ControlReading> Controls) Read(long nowMs)
    {
        var r = Ask<BrokerReadReply>(Op.BrokerRead, new BrokerReadRequest(_epoch, Fast), 1500);
        if (r.Inventory is { } i) _inv = i;
        (_epoch, WhyNoWrite) = (r.Epoch, r.WhyNoWrite);
        return (r.Sensors, r.Controls);
    }
    public WriteOutcome Set(string control, double pct, int leaseMs)
    {
        if (!double.IsFinite(pct)) return WriteOutcome.Rejected;
        try { return Ask<bool>(Op.BrokerSet, new BrokerSetRequest(control, pct, leaseMs), 4000) ? WriteOutcome.Done : WriteOutcome.Failed; }
        catch (ServiceError) { return WriteOutcome.Rejected; }
        catch (Exception e) when (e is IOException or InvalidDataException) { return WriteOutcome.Failed; }
    }
    public bool Release(string control)
    {
        try { return Ask<bool>(Op.BrokerRelease, new BrokerReleaseRequest(control), 3500); } catch (Exception e) when (e is IOException or InvalidDataException or ServiceError) { return false; }
    }
    /// <summary>A pessoa fechou o Lastro por completo: o componente devolve o que faltar e fecha também.</summary>
    public bool Quit()
    {
        try { return Ask<bool>(Op.BrokerQuit, null, 4500); } catch (Exception e) when (e is IOException or InvalidDataException or ServiceError) { return false; }
    }
    public void Dispose() { lock (_lock) { _s?.Dispose(); _s = null; } }
}
