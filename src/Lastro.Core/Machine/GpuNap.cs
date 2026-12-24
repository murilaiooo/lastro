namespace Lastro.Core.Machine;

/// <summary>
/// Em notebook com duas placas de vídeo, a mais forte dorme quando ninguém a usa. Perguntar a temperatura a acordaria, e a bateria pagaria por isso.
/// Aqui se decide quando deixar de perguntar. Dormindo não há leitura, e a tela diz por quê.
/// </summary>
public sealed class GpuNap
{
    public const int CalmMs = 20_000, NapMs = 60_000;
    private readonly Lock _lock = new();
    private long? _calm; private long _until = long.MinValue; private bool _quiet;
    /// <summary>Na última pergunta, a placa estava dormindo ou descansando.</summary>
    public bool Resting { get; private set; }

    /// <param name="asleep">O que o Windows diz do estado de energia da placa. Nulo quando não sabe.</param>
    public bool Skip(long ms, bool? asleep)
    {
        lock (_lock)
        {
            if (asleep == true) { (_quiet, _calm) = (true, null); return Resting = true; }
            return Resting = ms < _until;
        }
    }
    /// <summary>Uma leitura feita com a placa acordada.</summary>
    public void Saw(long ms, long? util)
    {
        lock (_lock)
        {
            if (util is not 0) { (_calm, _quiet) = (null, false); return; }
            _calm ??= ms;
            // Parada há um tempo: um minuto sem perguntas, para ela poder dormir. Se continuar parada depois disso, descansa de novo já
            if (!_quiet && ms - _calm < CalmMs) return;
            (_until, _calm, _quiet) = (ms + NapMs, null, true);
        }
    }
}
