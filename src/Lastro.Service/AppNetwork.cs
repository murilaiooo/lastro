using Lastro.Core;
using Lastro.Sources;

namespace Lastro.Service;

/// <summary>Liga, vigia e religa a leitura de rede por aplicativo. Só a thread do gravador chama.</summary>
internal sealed class AppNetwork(Func<NetLedger, INetworkTrace> start)
{
    private const int RetryMs = 60_000, MaxStepMs = 60_000;
    private NetLedger _ledger = new();
    private INetworkTrace? _trace;
    private NetReading? _last;
    private long _lastMs, _lastAwake, _retryAt;
    private string? _error;

    /// <summary>Nulo quando está lendo.</summary>
    public string? Error => _trace?.Error ?? _error;
    public bool Running => _trace is { Error: null };
    public bool Open => _trace is not null;
    public int DelayMs => _trace?.DelayMs ?? 0;
    public NetLedger Ledger => _ledger;

    /// <summary>Uma volta do gravador.</summary>
    /// <param name="awake">Tempo acordado: a diferença para ms é suspensão.</param>
    /// <returns>Verdadeiro se a leitura acabou de ligar e ainda não conhece os processos.</returns>
    public bool Step(bool on, long ms, long awake, NetReading? net, bool watching)
    {
        if (_trace is { Error: { } e }) { Close(); (_error, _retryAt) = (e, ms + RetryMs); }
        if (!on) { Close(); (_error, _retryAt) = (null, 0); return false; }
        if (_trace is null)
        {
            if (ms < _retryAt) return false;
            try { _trace = start(_ledger); _error = null; }
            catch (Exception x) { (_error, _retryAt) = (x.Message, ms + RetryMs); return false; }
            (_last, _lastMs, _lastAwake) = (net, ms, awake);
            return true;
        }
        var lost = _trace.Poll(watching) + _ledger.TakeLate();
        // O bloco perdido pode ter eventos de antes da última volta
        if (lost > 0) _ledger.Lost(Math.Max(ms - MaxStepMs, _lastMs - _trace.DelayMs), ms);
        // Suspensão não conta como tempo lido. Volta atrasada conta: a fonte continuou ouvindo
        if (ms - _lastMs is > 0 and <= MaxStepMs and var step && step - (awake - _lastAwake) < 1000)
        {
            _ledger.Listened(_lastMs, ms);
            if (net is { } n && _last is { } p && n.RxB >= p.RxB && n.TxB >= p.TxB) _ledger.Physical(_lastMs, ms, n.RxB - p.RxB, n.TxB - p.TxB);
        }
        else _ledger.Lost(ms - 2000, ms);
        (_last, _lastMs, _lastAwake) = (net, ms, awake);
        return false;
    }

    /// <summary>Desliga a sessão. O que já foi lido continua na fila e ainda pode ser gravado.</summary>
    public void Close() { _trace?.Dispose(); _trace = null; _last = null; }

    /// <summary>Programas que levam o tráfego da VPN pela placa. Os bytes deles já foram contados em quem usou a VPN.</summary>
    private static readonly HashSet<string> Carriers = new(StringComparer.OrdinalIgnoreCase)
        { "warp-svc.exe", "wireguard.exe", "openvpn.exe", "tailscaled.exe", "nordvpn-service.exe", "ProtonVPN.WireGuardService.exe", "mullvad-daemon.exe", "ExpressVPN.SystemService.exe", "Surfshark.Service.exe" };
    /// <summary>Só vale quando algum programa usou a VPN no mesmo trecho. Os bytes do próprio túnel não são transporte.</summary>
    public static bool Carries(NetUse u, bool tunnel) => tunnel && u.TunnelB == 0 && Carriers.Contains(u.Process.Image);
}
