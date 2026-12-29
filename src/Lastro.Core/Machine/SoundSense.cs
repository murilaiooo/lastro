namespace Lastro.Core.Machine;

/// <summary>O que o som está fazendo num instante. Só estes números chegam ao desenho: o som mesmo é descartado assim que é medido.</summary>
/// <param name="Drive">O quanto a música está cheia agora, perto do que ela costuma ser.</param>
/// <param name="Here">1 com som, 0 em silêncio, passando devagar de um ao outro.</param>
/// <param name="Turn">Quanto as faixas já giraram. Os médios aceleram.</param>
/// <param name="Tint">Passeio pelas cores, que anda com a música.</param>
/// <param name="Beats">As últimas batidas: há quantos segundos, com que força e qual é o número dela.</param>
public sealed record SoundFrame(double T, double Bass, double Mid, double High, double Drive, double Here, double Turn, double Tint, (double Age, double Force, int No)[] Beats)
{
    /// <summary>O que a balada mostra agora.</summary>
    public PartyScene Party { get; init; } = new((LedBoard.Music, 0), (LedBoard.Music, 0), 1);
    /// <summary>Uma música de mentira, para a miniatura e para as telas de exemplo.</summary>
    public static SoundFrame Demo(double t)
    {
        const double Step = .54; t = Math.Max(0, t); var n = (int)(t / Step); var age = t - n * Step; var phrase = .5 - .5 * Math.Cos(t * .5);
        double Fall(double x, double rate) => Math.Exp(-x * rate);
        return new(t, Fall(age, 5), .35 + .4 * phrase + .2 * Math.Sin(t * 2.3), .25 + .6 * Fall((t + Step / 2) % Step, 9), .6 + .4 * phrase, 1, t * 1.6 + .5 * Math.Sin(t), t * .05 + n * .06,
            [.. Enumerable.Range(0, Math.Min(4, n + 1)).Select(k => (age + k * Step, (n - k) % 4 == 0 ? 1 : .8, n - k))])
        { Party = new(PartyScene.Nth(n / 8 - 1), PartyScene.Nth(n / 8), n < 8 ? 1 : Math.Min(1, (t - n / 8 * 8 * Step) / PartyScene.Melt)) };
    }
}

/// <summary>De um efeito e umas cores para outros, e quanto da passagem já foi, de 0 a 1.</summary>
public sealed record PartyScene((int Effect, double Tint) From, (int Effect, double Tint) To, double Mix)
{
    public const double Melt = .7;
    public static readonly int[] All = [LedBoard.Music, LightArt.Bars, LightArt.Chase, LightArt.Fireworks, LightArt.Bonfire];
    public static (int, double) Nth(int n) => (All[Math.Max(0, n) % All.Length], Math.Max(0, n) * 3.1);
}

/// <summary>Escolhe a próxima cena da balada. Passa por todos os efeitos antes de repetir, em ordem sorteada, e só troca em cima de uma batida.</summary>
internal sealed class PartyMix(Random dice)
{
    private readonly List<int> _left = []; private (int Effect, double Tint) _from, _to; private double _at = -9; private int _beats; private bool _ready;
    public PartyScene Now(double clock) { if (!_ready) Turn(clock - 9); var x = Math.Clamp((clock - _at) / PartyScene.Melt, 0, 1); return new(_from, _to, x * x * (3 - 2 * x)); }
    /// <param name="lift">A música acabou de crescer: é a virada.</param>
    public void Beat(double clock, bool lift) { _beats++; var age = clock - _at; if (_beats >= 16 && age >= 7 || lift && age >= 5) Turn(clock); }
    /// <summary>Música sem batida também troca, só que mais devagar.</summary>
    public void Pass(double clock) { if (clock - _at > 25) Turn(clock); }
    private void Turn(double clock)
    {
        if (_left.Count == 0) { _left.AddRange(PartyScene.All); for (var i = _left.Count - 1; i > 0; i--) { var j = dice.Next(i + 1); (_left[i], _left[j]) = (_left[j], _left[i]); } if (_ready && _left[^1] == _to.Effect) (_left[0], _left[^1]) = (_left[^1], _left[0]); }
        (_from, _to, _at, _beats, _ready) = (_to, (_left[^1], dice.NextDouble() * 12), clock, 0, true); _left.RemoveAt(_left.Count - 1); if (_from.Effect == 0) _from = _to;
    }
}

/// <summary>
/// Separa graves, médios e agudos e acha a batida. Mede em passos de 5 ms com filtros curtos, para a luz não chegar depois do som.
/// Cada faixa é comparada com o que ela mesma fez nos últimos segundos: música baixa e música alta acendem igual.
/// </summary>
public sealed class SoundSense(Random? dice = null)
{
    private static readonly double[] Centers = [55, 95, 280, 620, 1300, 2600, 5200, 9500];
    private const double Quiet = 2e-4; // 74 dB abaixo do máximo: ruído de placa de som, não música
    /// <summary>O menor tempo entre duas batidas. Também limita os clarões a pouco mais de três por segundo.</summary>
    public const double Rest = .3;
    private readonly Band[] _bands = [.. Centers.Select(_ => new Band())]; private readonly Onset _kick = new(), _any = new(); private readonly List<(double At, double Force, int No)> _beats = [];
    private int _rate, _hop, _have, _count; private double _total, _sum, _clock, _loud, _long, _here, _turn, _tint, _aim, _bass, _mid, _high, _kicked = -9, _last = -9;

    /// <param name="data">Amostras de -1 a 1, com os canais intercalados.</param>
    public void Feed(ReadOnlySpan<float> data, int channels, int rate)
    {
        if (channels < 1 || rate < 8000) return;
        if (rate != _rate) { (_rate, _hop, _have) = (rate, rate / 200, 0); for (var b = 0; b < _bands.Length; b++) _bands[b].Tune(Math.Min(Centers[b], rate * .42), rate, b < 2 ? .010 : .006); }
        for (var i = 0; i + channels <= data.Length; i += channels)
        {
            double x = 0; for (var c = 0; c < channels; c++) x += data[i + c];
            x /= Math.Min(channels, 2); if (!double.IsFinite(x)) x = 0; x = Math.Clamp(x, -4, 4); _sum += x * x; foreach (var b in _bands) b.Take(x);
            if (++_have < _hop) continue;
            _total = Math.Sqrt(_sum / _have); (_have, _sum) = (0, 0); Step(_hop / (double)_rate);
        }
    }
    /// <summary>Sem nada tocando, o Windows não entrega nem silêncio. O tempo passa por aqui.</summary>
    public void Idle(double seconds)
    {
        for (var left = Math.Clamp(seconds, 0, 1); left > 1e-9; left -= .005) { foreach (var b in _bands) b.Hush(); _total = 0; Step(Math.Min(.005, left)); }
    }

    private void Step(double dt)
    {
        _clock += dt; var on = _total > Quiet; _here = Near(_here, on ? 1 : 0, dt, on ? .12 : .9);
        var top = _bands.Max(b => b.Now); for (var b = 0; b < _bands.Length; b++) _bands[b].Level(dt, on, top * (b < 6 ? .08 : .05));
        _loud = Near(_loud, _total, dt, .35); _long = Math.Max(Near(_long, _total, dt, 9), _loud * .5); var drive = on && _long > 0 ? Math.Clamp(_loud / _long * .72, 0, 1) : 0;
        double low = Math.Max(_bands[0].Out, _bands[1].Out), mid = (_bands[2].Out + _bands[3].Out + _bands[4].Out + _bands[5].Out) / 4, high = Math.Max(_bands[6].Out, _bands[7].Out);
        _bass = Near(_bass, low, dt, low > _bass ? .035 : .2); _mid = Near(_mid, Math.Min(1, mid * 1.25), dt, mid * 1.25 > _mid ? .06 : .3); _high = Near(_high, high, dt, high > _high ? .035 : .16); _drive = Near(_drive, drive, dt, .25);
        // O bumbo manda. Em música sem ele, vale o ataque de qualquer instrumento
        var kick = _kick.Hit(Math.Sqrt(_bands[0].Power + _bands[1].Power), dt, on); var any = _any.Hit(Math.Sqrt(_bands.Sum(b => b.Power)), dt, on); if (kick > 0) _kicked = _clock;
        var hit = kick > 0 ? kick : _clock - _kicked > 1.6 ? any * .8 : 0;
        if (hit > 0 && _clock - _last >= Rest) { _last = _clock; _beats.Insert(0, (_clock, Math.Clamp(.55 + hit / 22, .55, 1), _count++)); if (_beats.Count > 4) _beats.RemoveAt(4); _aim += .07; _party.Beat(_clock, _drive > _slow + .25); }
        _slow = Near(_slow, _drive, dt, 4); if (on) _party.Pass(_clock);
        _turn += dt * (.35 + 3.2 * _mid) * (.3 + .7 * _here); _aim += dt * .035; _tint = Near(_tint, _aim, dt, .25);
    }
    private double _drive, _slow; private readonly PartyMix _party = new(dice ?? new Random());
    public SoundFrame Now() => new(_clock, _bass, _mid, _high, _drive, _here, _turn, _tint, [.. _beats.Select(b => (_clock - b.At, b.Force, b.No))]) { Party = _party.Now(_clock) };
    private static double Near(double from, double to, double dt, double tau) => from + (to - from) * (1 - Math.Exp(-dt / tau));

    /// <summary>Um filtro que deixa passar uma faixa e a régua que se ajusta a ela.</summary>
    private sealed class Band
    {
        private double _b0, _a1, _a2, _x1, _x2, _y1, _y2, _z1, _z2, _k, _hi, _lo;
        public double Power { get; private set; }
        public double Now => Math.Sqrt(Power);
        public double Out { get; private set; }
        public void Tune(double center, int rate, double tau)
        {
            var w = 2 * Math.PI * center / rate; var alpha = Math.Sin(w) / 2.6; var a0 = 1 + alpha; (_b0, _a1, _a2) = (alpha / a0, -2 * Math.Cos(w) / a0, (1 - alpha) / a0); _k = 1 - Math.Exp(-1 / (tau * rate)); (_x1, _x2, _y1, _y2, _z1, _z2, Power) = (0, 0, 0, 0, 0, 0, 0);
        }
        public void Take(double x) { var y = _b0 * (x - _x2) - _a1 * _y1 - _a2 * _y2; var z = _b0 * (y - _y2) - _a1 * _z1 - _a2 * _z2; (_x2, _x1, _y2, _y1, _z2, _z1) = (_x1, x, _y1, y, _z1, z); Power += (z * z - Power) * _k; /* dois filtros iguais em fila: o grave não vaza para os médios */ }
        public void Hush() { (_x1, _x2, _y1, _y2, _z1, _z2) = (0, 0, 0, 0, 0, 0); Power *= .6; }
        public void Level(double dt, bool on, double least)
        {
            if (!on) { Out = Near(Out, 0, dt, .1); return; }
            var e = Now; _hi = e > _hi ? Near(_hi, e, dt, .015) : Near(_hi, e, dt, 7); _lo = e < _lo ? Near(_lo, e, dt, .05) : Near(_lo, e, dt, 5);
            var hi = Math.Max(_hi, least); Out = Math.Clamp((e - _lo) / Math.Max(hi - _lo, hi * .45), 0, 1); // faixa quase vazia ou nota parada não vira festa
        }
    }
    /// <summary>Um ataque é o som subir de repente, em decibéis, mais do que costuma subir nesta música.</summary>
    private sealed class Onset
    {
        private readonly double[] _past = new double[10]; private int _at; private double _usual = 8, _peak; private bool _down = true;
        /// <returns>Quantos decibéis subiu, ou zero.</returns>
        public double Hit(double e, double dt, bool on)
        {
            _peak = Math.Max(e, _peak * Math.Exp(-dt / 4)); var db = 20 * Math.Log10(e + _peak * .03 + 1e-7); var up = db - _past.Min(); _past[_at] = db; _at = (_at + 1) % _past.Length;
            _usual = Near(_usual, 6, dt, 6); if (!on) { _down = false; return 0; }
            if (up < 1.5) _down = true;
            if (!_down || e < _peak * .3 || up < Math.Max(3.5, _usual * .5)) return 0;
            _down = false; _usual = Math.Max(_usual, Math.Min(up, 20)); return up;
        }
    }
}
