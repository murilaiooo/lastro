using System.Runtime.InteropServices;

namespace Lastro.Core;

public interface INetProcessIdentity
{
    int Pid { get; }
    long CreateTime { get; }
    int Session { get; }
    string Image { get; }
}

/// <param name="CreateTime">FILETIME. Com o PID, identifica o processo mesmo quando o número é reutilizado.</param>
/// <param name="StartMs">Início, em milissegundos desde a partida.</param>
/// <param name="Parent">Quem abriu, quando a fonte viu o início.</param>
public sealed record NetProcess(int Pid, long CreateTime, int Session, string Image, long StartMs, NetProcess? Parent = null);

/// <param name="TunnelB">Parte que passou por uma VPN.</param>
public readonly record struct NetUse(NetProcess Process, long RxB, long TxB, long TunnelB);

/// <summary>Um trecho de 10 s. Cobertura e perda não se somam: trecho com evento perdido conta só como perda.</summary>
/// <param name="RxB">Bytes da placa física enquanto a leitura por programa estava ligada.</param>
/// <param name="UnRxB">Bytes vistos na mesma camada dos programas, mas sem processo conhecido.</param>
public sealed record NetSlot(long EndMs, long CovMs, long LostMs, long RxB, long TxB, long UnRxB, long UnTxB, IReadOnlyList<NetUse> Uses)
{
    public bool Tunnel => Uses.Any(u => u.TunnelB > 0);
}

/// <summary>
/// Junta os eventos de rede em trechos de 10 s por processo. Recebe da thread da fonte e entrega à do gravador.
/// O trecho só sai depois que o atraso da fonte passou, e espera um pouco mais por quem ainda não tem nome.
/// </summary>
public sealed class NetLedger
{
    public const int SlotMs = 10_000, SettleMs = 9_000, NameMs = 30_000;
    private const int SubMs = 2_000, Ring = 8, KeepMs = 60_000;

    private sealed class Life
    {
        public NetProcess? P;
        public bool Listed;
        public long StartMs, FirstMs = long.MaxValue, LastMs, TunnelMs = long.MinValue / 2;
        public Life? Before;
        public readonly long[] SubAt = new long[Ring], SubRx = new long[Ring], SubTx = new long[Ring];
    }
    private struct Sum { public long Rx, Tx, Tunnel; }
    private sealed class Slot
    {
        public long Cov, Rx, Tx, UnRx, UnTx;
        public bool Lost;
        public readonly Dictionary<Life, Sum> Uses = [];
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Life> _lives = [];
    private readonly SortedDictionary<long, Slot> _slots = [];
    private long _released = long.MinValue, _late, _tunnelAt = long.MinValue / 2;

    // (10 k, 10 (k+1)]: o trecho leva o nome do fim, como as outras amostras
    private static long Index(long ms) => ms <= 0 ? 0 : (ms - 1) / SlotMs;
    private Slot At(long index) { if (!_slots.TryGetValue(index, out var s)) _slots[index] = s = new(); return s; }

    /// <summary>Destinos por domínio, quando a pessoa ligou. A fonte de rede alimenta junto com os bytes.</summary>
    public DestLedger? Dest { get; set; }

    /// <summary>O processo conhecido com esse número agora, para dar nome aos destinos.</summary>
    public NetProcess? Process(int pid) { lock (_gate) return _lives.TryGetValue(pid, out var l) ? l.P : null; }

    public void Started(NetProcess p, int parentPid)
    {
        lock (_gate)
        {
            // Só vale se o pai nasceu antes: o número dele pode já ser de outro processo
            if (_lives.TryGetValue(parentPid, out var l) && l.P is { } up && up.CreateTime <= p.CreateTime && up.Session == p.Session) p = p with { Parent = up };
            Meet(p);
        }
    }

    /// <summary>Uma única referência de tempo para a lista. Só cria identidade para processo novo ou corrigido.</summary>
    public void KnownSnapshot<T>(List<T> all, long nowMs, long fileTime) where T : struct, INetProcessIdentity
    {
        lock (_gate)
        {
            foreach (var p in all)
            {
                if (_lives.TryGetValue(p.Pid, out var life) && life.P?.CreateTime == p.CreateTime)
                {
                    life.Listed = true;
                    continue;
                }
                var start = nowMs - Math.Max(0, (fileTime - p.CreateTime) / 10_000);
                ListProcess(new(p.Pid, p.CreateTime, p.Session, p.Image, start));
            }
            FinishList(nowMs);
        }
    }

    /// <summary>A lista completa de processos, lida de tempos em tempos. Preenche quem nasceu antes da sessão.</summary>
    public void Known(IReadOnlyCollection<NetProcess> all, long nowMs)
    {
        lock (_gate)
        {
            foreach (var p in all) ListProcess(p);
            FinishList(nowMs);
        }
    }

    private void ListProcess(NetProcess p)
    {
        Meet(p);
        var life = _lives[p.Pid];
        life.Listed = true;
        // A hora da lista é a chave dos nomes: a do evento pode diferir na última casa.
        if (life.P is { } q && q.CreateTime != p.CreateTime && Math.Abs(q.CreateTime - p.CreateTime) < 100_000)
            life.P = q with { CreateTime = p.CreateTime };
    }

    private void FinishList(long nowMs)
    {
        // Dictionary permite remover durante a enumeração no .NET 10.
        foreach (var (pid, life) in _lives)
        {
            if (!life.Listed && Math.Max(life.LastMs, life.StartMs) < nowMs - KeepMs) _lives.Remove(pid);
            life.Listed = false;
        }
    }

    private void Meet(NetProcess p)
    {
        if (!_lives.TryGetValue(p.Pid, out var l)) { _lives[p.Pid] = new() { P = p, StartMs = p.StartMs }; return; }
        if (l.P is null)
        {
            // Bytes que chegaram antes do nome são dele se ele já existia
            if (p.StartMs <= l.FirstMs + SubMs) { (l.P, l.StartMs) = (p, p.StartMs); return; }
        }
        else if (p.CreateTime - l.P.CreateTime < 100_000) return; // o mesmo, ou um aviso atrasado
        if (l.Before is { } old && old.LastMs < p.StartMs - KeepMs) l.Before = null;
        _lives[p.Pid] = new() { P = p, StartMs = p.StartMs, Before = l };
    }

    /// <param name="ms">Hora do evento na fonte, não a de chegada.</param>
    public void Bytes(int pid, long ms, long rx, long tx, bool tunnel)
    {
        lock (_gate)
        {
            var index = Index(ms);
            if (index <= _released) { _late++; return; }
            var slot = At(index);
            if (tunnel) _tunnelAt = Math.Max(_tunnelAt, ms);
            if (pid is 0 or -1) { slot.UnRx += rx; slot.UnTx += tx; return; }
            if (!_lives.TryGetValue(pid, out var l)) _lives[pid] = l = new();
            while (l.StartMs > ms + 50 && l.Before is { } b) l = b;
            (l.FirstMs, l.LastMs) = (Math.Min(l.FirstMs, ms), Math.Max(l.LastMs, ms));
            ref var u = ref CollectionsMarshal.GetValueRefOrAddDefault(slot.Uses, l, out _);
            u.Rx += rx; u.Tx += tx;
            if (tunnel) { u.Tunnel += rx + tx; l.TunnelMs = Math.Max(l.TunnelMs, ms); }
            var sub = ms / SubMs;
            var i = (int)(sub % Ring);
            if (l.SubAt[i] != sub) (l.SubAt[i], l.SubRx[i], l.SubTx[i]) = (sub, 0, 0);
            l.SubRx[i] += rx; l.SubTx[i] += tx;
        }
    }

    /// <summary>A fonte esteve de pé neste trecho.</summary>
    public void Listened(long fromMs, long toMs)
    {
        lock (_gate) Split(fromMs, toMs, (s, part) => s.Cov += part);
    }

    /// <summary>A fonte avisou que perdeu eventos. O que chegou fica, e ninguém multiplica para compensar.</summary>
    public void Lost(long fromMs, long toMs)
    {
        lock (_gate) Split(fromMs, toMs, (s, _) => s.Lost = true);
    }

    /// <summary>Bytes da placa física no mesmo trecho, para comparar com a soma dos programas.</summary>
    public void Physical(long fromMs, long toMs, long rx, long tx)
    {
        if (toMs <= fromMs) return;
        lock (_gate)
        {
            long given = 0, gaveRx = 0, gaveTx = 0;
            Split(fromMs, toMs, (s, part) =>
            {
                given += part;
                long r = (long)((Int128)rx * given / (toMs - fromMs)), t = (long)((Int128)tx * given / (toMs - fromMs));
                s.Rx += r - gaveRx; s.Tx += t - gaveTx;
                (gaveRx, gaveTx) = (r, t);
            });
        }
    }

    private void Split(long from, long to, Action<Slot, long> each)
    {
        for (var i = Math.Max(Index(from + 1), _released + 1); i * SlotMs < to; i++)
            if (Math.Min(to, (i + 1) * SlotMs) - Math.Max(from, i * SlotMs) is > 0 and var part) each(At(i), part);
    }

    /// <summary>Eventos que chegaram depois de o trecho ter saído. Contam como perda.</summary>
    public long TakeLate() { lock (_gate) { var n = _late; _late = 0; return n; } }
    public bool TunnelActive(long nowMs) { lock (_gate) return nowMs - _tunnelAt < SlotMs; }

    /// <param name="named">Este processo já tem nome?</param>
    /// <param name="all">Ao parar: sai tudo, sem esperar, com a hora da última amostra gravada. Depois dela não há minuto que receba.</param>
    public List<NetSlot> Take(long nowMs, Func<NetProcess, bool> named, bool all = false)
    {
        var done = new List<NetSlot>();
        lock (_gate)
        {
            while (_slots.Count > 0)
            {
                var (index, s) = _slots.First();
                var end = (index + 1) * SlotMs;
                if (!all && (end + SettleMs > nowMs || nowMs < end + NameMs && s.Uses.Keys.Any(l => l.P is null || !named(l.P)))) break;
                _slots.Remove(index);
                _released = index;
                if (s.Cov == 0) continue;
                var uses = new List<NetUse>(s.Uses.Count);
                foreach (var (l, u) in s.Uses)
                    if (l.P is { } p) uses.Add(new(p, u.Rx, u.Tx, u.Tunnel));
                    else { s.UnRx += u.Rx; s.UnTx += u.Tx; }
                done.Add(new(all ? Math.Min(end, nowMs) : end, s.Lost ? 0 : s.Cov, s.Lost ? s.Cov : 0, s.Rx, s.Tx, s.UnRx, s.UnTx, uses));
            }
        }
        return done;
    }

    /// <summary>Velocidade de cada processo nos últimos 4 s já completos, em bytes por segundo.</summary>
    /// <param name="delayMs">Quanto a fonte pode atrasar.</param>
    public List<(NetProcess Process, double Rx, double Tx, bool Tunnel)> Rates(long nowMs, int delayMs)
    {
        var r = new List<(NetProcess, double, double, bool)>();
        lock (_gate)
        {
            var last = (nowMs - delayMs) / SubMs - 1;
            foreach (var l in _lives.Values)
            {
                if (l.P is null || l.LastMs / SubMs < last - 1) continue;
                long rx = 0, tx = 0;
                for (var k = last - 1; k <= last; k++) if (k > 0 && (int)(k % Ring) is var i && l.SubAt[i] == k) { rx += l.SubRx[i]; tx += l.SubTx[i]; }
                if (rx + tx > 0) r.Add((l.P, rx * 1000.0 / (2 * SubMs), tx * 1000.0 / (2 * SubMs), nowMs - l.TunnelMs < SlotMs));
            }
        }
        return r;
    }
}
