namespace Lastro.Core.Thermal;

/// <summary>
/// Lembra o perfil que a pessoa ligou e diz quando tentar de novo: depois de reiniciar, de uma falha de leitura, de outro programa sair ou de uma medição.
/// Espera cada vez mais entre tentativas e desiste se não parar em pé. Quem devolve ao firmware de propósito apaga a lembrança.
/// </summary>
public sealed class ProfileKeeper
{
    public const int First = 15_000, MaxTries = 8; private const int Steady = 600_000, Window = 3_600_000;
    private readonly Queue<long> _tries = new();
    private long _lostAt = -1, _wait = First, _okSince = -1;
    public ThermalProfile? Wanted { get; private set; }
    public int Revision { get; private set; }
    public bool GaveUp { get; private set; }

    /// <param name="soon">Já estava ligado antes de o serviço abrir: não espera a primeira pausa.</param>
    public void Want(ThermalProfile p, int revision, bool soon = false) { (Wanted, Revision, GaveUp, _lostAt, _okSince) = (p, revision, false, -1, -1); _wait = soon ? 0 : First; _tries.Clear(); }
    public void Forget() { (Wanted, Revision, GaveUp, _lostAt) = (null, 0, false, -1); _tries.Clear(); }
    /// <summary>Troca um canal do que está ligado, sem mudar o perfil guardado.</summary>
    public void Override(Channel c) { if (Wanted is { } p) Wanted = p with { Channels = [.. p.Channels.Where(x => x.Control != c.Control), c] }; }

    /// <summary>Canais que o perfil pede, que podem ser comandados e que não estão conosco.</summary>
    public static bool Lost(ThermalProfile p, IEnumerable<ControlEngine.View> now) =>
        now.Any(v => v.D.Blocked is null && !v.Muted && v.State is (ChannelState.Firmware or ChannelState.Fault or ChannelState.Observe) && p.Channels.Any(c => c.Control == v.D.Key && c.Mode != ChannelMode.Firmware));

    /// <param name="ready">Dá para comandar agora: nada bloqueia, nenhuma medição, perfil sem erro.</param>
    /// <returns>Verdadeiro uma vez, na hora de ligar de novo.</returns>
    public bool Due(long now, bool ready, bool lost)
    {
        if (Wanted is null || GaveUp) return false;
        if (!lost)
        {
            _lostAt = -1;
            if (_okSince < 0) _okSince = now;
            else if (now - _okSince >= Steady) { _wait = First; _tries.Clear(); }
            return false;
        }
        _okSince = -1;
        if (!ready) { _lostAt = -1; return false; }
        if (_lostAt < 0) _lostAt = now;
        if (now - _lostAt < _wait) return false;
        while (_tries.Count > 0 && now - _tries.Peek() > Window) _tries.Dequeue();
        if (_tries.Count >= MaxTries) { GaveUp = true; return false; }
        _tries.Enqueue(now);
        (_lostAt, _wait) = (-1, Math.Min(300_000, Math.Max(First, _wait * 2)));
        return true;
    }
}
