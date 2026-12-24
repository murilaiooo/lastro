using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lastro.Core;

namespace Lastro.Sources;

/// <summary>Quem entrega os bytes por processo. Existe para o teste poder trocar o Windows por uma fonte conhecida.</summary>
public interface INetworkTrace : IDisposable
{
    /// <summary>Nulo enquanto a leitura está de pé.</summary>
    string? Error { get; }
    /// <summary>Quanto os dados podem atrasar.</summary>
    int DelayMs { get; }
    /// <summary>Confere a sessão e acerta o relógio. Chamado a cada volta do gravador.</summary>
    /// <param name="watching">Alguém está olhando a velocidade de agora.</param>
    /// <returns>Eventos que o Windows avisou ter perdido desde a última vez.</returns>
    long Poll(bool watching);
}

/// <summary>
/// Sessão própria do ETW, em tempo real, com dois provedores do Windows: bytes de TCP e UDP por processo e início de processo.
/// Não lê conteúdo. O endereço remoto só serve, na memória, para separar o que não saiu do PC, e nunca é guardado.
/// </summary>
public sealed unsafe class NetworkTrace : INetworkTrace
{
    private static readonly Guid Network = new("7dd42a49-5329-4832-8dfd-43d979153a88"), Processes = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716"),
        Dns = new("1c95126e-7eea-49a9-a3fe-a378b03ddb4d"); // Microsoft-Windows-DNS-Client
    private const int PropsSize = 120, NameAt = PropsSize, BufferKb = 64, MinBuffers = 64, MaxBuffers = 256;
    private const ulong Invalid = ulong.MaxValue;

    private readonly NetLedger _ledger;
    private readonly string _name;
    private readonly Thread _thread;
    private GCHandle _self;
    private ulong _session, _consumer;
    private volatile string? _error;
    private volatile bool _closing;
    private int _flush = 5;
    private uint _lostBefore;
    private long _nextAddresses;
    private volatile UInt128[] _tunnels = [];
    private volatile ClockPair _clock = ClockPair.Now();

    /// <summary>Liga o carimbo do ETW, que é o contador de desempenho, ao tempo desde a partida.</summary>
    private sealed record ClockPair(long Qpc, long Ms)
    {
        public static ClockPair Now() => new(Stopwatch.GetTimestamp(), Clock.Now().InterruptMs);
        public long At(long qpc) => Ms + (long)((qpc - Qpc) * 1000.0 / Stopwatch.Frequency);
    }

    public string? Error => _error;
    public int DelayMs => _flush * 1000 + 1500;

    public NetworkTrace(NetLedger ledger, string session)
    {
        (_ledger, _name) = (ledger, session);
        var rc = Start();
        if (rc == 183) { StopOrphan(session); rc = Start(); } // sobrou da última queda do próprio Lastro
        if (rc != 0) throw new InvalidOperationException(Why(rc));
        _self = GCHandle.Alloc(this);
        try
        {
            Enable(Network, 0x10 | 0x20, [10, 11, 26, 27, 42, 43, 58, 59]);
            Enable(Processes, 0x10, [1]);
            // Só com o histórico de destinos ligado: o nome pedido e os endereços da resposta, nada mais
            if (ledger.Dest is { } dest)
                try { Enable(Dns, 0x8000000000000000, [3008]); dest.Error = null; }
                catch (InvalidOperationException e) { dest.Error = e.Message.Replace("leitura de rede por aplicativo", "leitura dos nomes de destino"); }
            Open();
        }
        catch { Control(1); _self.Free(); throw; }
        _thread = new(Consume) { Name = "Rede por aplicativo", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private static string Why(int rc) => rc == 5 ? "O Windows não autorizou a leitura de rede por aplicativo para esta conta" : $"O Windows recusou a leitura de rede por aplicativo: {new Win32Exception(rc).Message} ({rc})";

    /// <summary>Encerra uma sessão que sobrou com o nosso nome. Nunca toca na de outro programa.</summary>
    public static void StopOrphan(string session)
    {
        var p = stackalloc byte[PropsSize + 256];
        Props(p, 0, session);
        fixed (char* n = session) _ = ControlTraceW(0, n, p, 1);
    }

    private static void Props(byte* p, int flush, string name)
    {
        new Span<byte>(p, PropsSize + 256).Clear();
        *(int*)p = PropsSize + 256;
        *(int*)(p + 40) = 1;            // carimbo pelo contador de desempenho
        *(int*)(p + 44) = 0x00020000;   // WNODE_FLAG_TRACED_GUID
        (*(int*)(p + 48), *(int*)(p + 52), *(int*)(p + 56)) = (BufferKb, MinBuffers, MaxBuffers);
        *(int*)(p + 64) = 0x100;        // tempo real, sem arquivo
        *(int*)(p + 68) = flush;
        *(int*)(p + 116) = NameAt;
        name.AsSpan().CopyTo(new Span<char>(p + NameAt, 127));
    }

    private int Start()
    {
        var p = stackalloc byte[PropsSize + 256];
        Props(p, _flush, _name);
        fixed (char* n = _name) return StartTraceW(out _session, n, p);
    }

    private int Control(int code, byte* props = null)
    {
        var own = stackalloc byte[PropsSize + 256];
        if (props == null) { props = own; Props(props, _flush, _name); }
        return ControlTraceW(_session, null, props, code);
    }

    private void Enable(Guid provider, ulong keyword, ReadOnlySpan<ushort> ids)
    {
        // Só os eventos usados saem do núcleo: cópia de TCP e retransmissão nem chegam aqui
        var f = stackalloc byte[4 + 2 * ids.Length];
        (f[0], f[1], *(ushort*)(f + 2)) = (1, 0, (ushort)ids.Length);
        ids.CopyTo(new Span<ushort>(f + 4, ids.Length));
        var d = stackalloc ulong[2];
        (d[0], ((uint*)d)[2], ((uint*)d)[3]) = ((ulong)f, (uint)(4 + 2 * ids.Length), 0x80000200);
        var e = stackalloc byte[48];
        new Span<byte>(e, 48).Clear();
        (*(int*)e, *(ulong*)(e + 32), *(int*)(e + 40)) = (2, (ulong)d, 1);
        var rc = EnableTraceEx2(_session, &provider, 1, 4, keyword, 0, 0, e);
        if (rc == 87) rc = EnableTraceEx2(_session, &provider, 1, 4, keyword, 0, 0, null); // sem filtro a conta é a mesma, só custa mais
        if (rc != 0) throw new InvalidOperationException(Why(rc));
    }

    private void Open()
    {
        var log = stackalloc byte[448];
        new Span<byte>(log, 448).Clear();
        fixed (char* n = _name)
        {
            *(char**)(log + 8) = n;
            *(uint*)(log + 28) = 0x100 | 0x1000 | 0x10000000; // tempo real, carimbo cru, EVENT_RECORD
            *(delegate* unmanaged[Stdcall]<byte*, void>*)(log + 424) = &OnEvent;
            *(nint*)(log + 440) = GCHandle.ToIntPtr(_self);
            _consumer = OpenTraceW(log);
        }
        if (_consumer == Invalid) throw new InvalidOperationException(Why(Marshal.GetLastPInvokeError()));
    }

    private void Consume()
    {
        var h = _consumer;
        var rc = ProcessTrace(&h, 1, null, null);
        if (!_closing) _error = $"A leitura de rede por aplicativo parou, código {rc}";
    }

    // Um evento por pacote ou bloco de pacotes: nada de alocar, buscar nome ou escrever aqui
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnEvent(byte* r)
    {
        try { (GCHandle.FromIntPtr(*(nint*)(r + 104)).Target as NetworkTrace)?.Handle(r); }
        catch (Exception) { /* daqui nada pode escapar: derrubaria o serviço inteiro */ }
    }

    private void Handle(byte* r)
    {
        int id = *(ushort*)(r + 40), len = *(ushort*)(r + 86);
        var d = *(byte**)(r + 96);
        var ms = _clock.At(*(long*)(r + 16));
        if (id == 1) { if (*(Guid*)(r + 24) == Processes) Born(d, len, r[42]); return; }
        if (id == 3008) { if (*(Guid*)(r + 24) == Dns && _ledger.Dest is { } dest) Resolved(dest, *(int*)(r + 12), d, len, ms); return; }
        if (*(Guid*)(r + 24) != Network) return;
        var six = id is 26 or 27 or 58 or 59;
        if (!six && id is not (10 or 11 or 42 or 43) || len < (six ? 40 : 16)) return;
        // PID e tamanho, depois os dois endereços. Qual é o local varia com o evento: compara os dois
        long size = *(uint*)(d + 4);
        UInt128 a, b;
        if (six) (a, b) = (Six(d + 8), Six(d + 24)); else (a, b) = (*(uint*)(d + 8), *(uint*)(d + 12));
        if (a == b || Loop(a, six) || Loop(b, six)) return; // não saiu do PC
        var tunnel = false;
        foreach (var t in _tunnels) if (t == a || t == b) { tunnel = true; break; }
        var sent = id is 10 or 26 or 42 or 58;
        _ledger.Bytes(*(int*)d, ms, sent ? 0 : size, sent ? size : 0, tunnel);
        _ledger.Dest?.Bytes(*(int*)d, a, b, sent ? 0 : size, sent ? size : 0);
    }

    /// <summary>
    /// Evento 3008, pedido de DNS concluído: nome, tipo (4), opções (8), estado (4), resultados. Raro perto dos pacotes,
    /// por isso pode alocar. Só respostas com sucesso.
    /// </summary>
    private static void Resolved(DestLedger dest, int pid, byte* d, int len, long ms)
    {
        var text = new ReadOnlySpan<char>(d, len / 2);
        var end = text.IndexOf('\0');
        if (end <= 0) return;
        var at = (end + 1) * 2;
        if (at + 16 > len || *(uint*)(d + at + 12) != 0) return;
        var rest = new ReadOnlySpan<char>(d + at + 16, (len - at - 16) / 2);
        var stop = rest.IndexOf('\0');
        dest.Resolved(pid, new(text[..end]), new(stop < 0 ? rest : rest[..stop]), ms);
    }

    private static UInt128 Six(byte* p) => new(*(ulong*)(p + 8), *(ulong*)p);
    private static readonly UInt128 One = new(0x0100000000000000, 0); // ::1
    /// <summary>Endereço na ordem da rede: em IPv4 o primeiro número é o byte baixo.</summary>
    private static bool Loop(UInt128 x, bool six) => six
        ? x == One || (ulong)x == 0 && (uint)(ulong)(x >> 64) == 0xFFFF0000 && (byte)(x >> 96) == 127
        : (byte)x == 127;

    private void Born(byte* d, int len, int version)
    {
        // v0 a v2 começam com pid, hora, pai. A v3 acrescentou números de sequência e o nível de integridade no meio
        int created = version >= 3 ? 12 : 4, parent = version >= 3 ? 20 : 12, session = version >= 3 ? 32 : 16, image;
        if (len < 56) return;
        if (version >= 3) image = 48 + 8 + 4 * d[49]; else image = version == 0 ? 20 : 24;
        if (image + 4 > len) return;
        var text = new ReadOnlySpan<char>(d + image, (len - image) / 2);
        var end = text.IndexOf('\0');
        if (end < 0) return;
        var name = text[..end];
        name = name[(name.LastIndexOf('\\') + 1)..]; // só o nome: a pasta não sai daqui
        var create = *(long*)(d + created);
        _ledger.Started(new(*(int*)d, create, *(int*)(d + session), new(name), StartMs(create)), *(int*)(d + parent));
    }

    /// <summary>Hora civil de criação, trazida para o tempo desde a partida.</summary>
    public static long StartMs(long fileTime) => Clock.Now().InterruptMs - Math.Max(0, (DateTime.UtcNow.ToFileTimeUtc() - fileTime) / 10_000);

    public long Poll(bool watching)
    {
        if (_error is not null) return 0;
        _clock = ClockPair.Now();
        var now = Environment.TickCount64;
        if (now >= _nextAddresses) { _nextAddresses = now + 10_000; _tunnels = Tunnels(); }
        var flush = watching ? 1 : 5;
        var p = stackalloc byte[PropsSize + 256];
        Props(p, flush, _name);
        var rc = Control(flush != _flush ? 2 : 0, p);
        if (rc != 0) { _error = Why(rc); return 0; }
        _flush = flush;
        var lost = *(uint*)(p + 88) + *(uint*)(p + 100); // eventos e blocos que não couberam
        var d = lost >= _lostBefore ? lost - _lostBefore : lost;
        _lostBefore = lost;
        return d;
    }

    /// <summary>Endereços das placas de VPN. Comutador virtual fica de fora: com ele, a placa virtual é a saída normal do PC.</summary>
    private static UInt128[] Tunnels()
    {
        if (GetUnicastIpAddressTable(0, out var t) != 0) return [];
        try
        {
            var l = new List<UInt128>();
            for (var i = 0; i < *(int*)t; i++)
            {
                var r = t + 8 + (nint)i * 80; // MIB_UNICASTIPADDRESS_ROW: endereço em 0, LUID em 32
                if ((*(ulong*)(r + 32) >> 48) is not (23 or 53 or 131)) continue; // PPP, virtual do fabricante, túnel
                l.Add(*(ushort*)r == 2 ? *(uint*)(r + 4) : Six(r + 8));
            }
            return [.. l];
        }
        finally { FreeMibTable(t); }
    }

    public void Dispose()
    {
        if (_closing) return;
        _closing = true;
        Control(1);
        _ = CloseTrace(_consumer);
        // Sem a thread parada, o Windows ainda pode chamar de volta: aí a alça fica
        if (_thread.Join(5000)) _self.Free();
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode)] private static extern int StartTraceW(out ulong session, char* name, byte* props);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] private static extern int ControlTraceW(ulong session, char* name, byte* props, int code);
    [DllImport("advapi32")] private static extern int EnableTraceEx2(ulong session, Guid* provider, int code, byte level, ulong any, ulong all, int timeout, byte* parameters);
    [DllImport("advapi32", SetLastError = true)] private static extern ulong OpenTraceW(byte* log);
    [DllImport("advapi32")] private static extern int ProcessTrace(ulong* handles, int count, long* from, long* to);
    [DllImport("advapi32")] private static extern int CloseTrace(ulong h);
    [DllImport("iphlpapi")] private static extern int GetUnicastIpAddressTable(ushort family, out byte* table);
    [DllImport("iphlpapi")] private static extern void FreeMibTable(byte* t);
}
