namespace Lastro.Core.Machine;

/// <summary>Onde uma ventoinha está, vista de lado, em raios de ventoinha. X cresce para a direita e Y para baixo.</summary>
/// <param name="Wire">Conector: 1 ou 2.</param>
/// <param name="At">Posição na fila do conector, a partir de 0. Duas ventoinhas no mesmo lugar repetem a mesma luz.</param>
public sealed record FanSpot(string Name, double X, double Y, int Wire = 1, int At = 0);

/// <summary>O que a pessoa diz de cada ventoinha: em que conector, em que lugar da fila e onde no gabinete (<see cref="LightArt.Places"/>).</summary>
public sealed record FanSeat(int Wire, int At, int Place);

/// <summary>
/// Desenhos do próprio Lastro, que tratam todas as ventoinhas como uma tela só. Cada quadro depende só do tempo, então o desenho da janela
/// e o que vai para a placa saem da mesma conta.
/// </summary>
public static class LightArt
{
    public const int Aurora = -4, Fire = -5, Eight = -6, Duel = -7, Galaxy = -8, Storm = -9, Rain = -10, Heart = -11, Neon = -12, Show = -13,
        Bow = -14, Meteor = -15, Pair = -16, Breath = -17, Wave = -18, Planets = -19, Radar = -20, Lava = -21, Fireflies = -22;
    public static bool Is(int effect) => effect is LedBoard.Temperature or LedBoard.Music or (<= Aurora and >= Locate);
    /// <summary>A ordem do espetáculo, que troca de desenho a cada <see cref="Scene"/> segundos.</summary>
    public static readonly int[] Scenes = [Neon, Eight, Lava, Duel, Aurora, Pair, Planets, Bow, Fire, Breath, Galaxy, Fireflies, Rain, Wave, Storm, Heart, Radar];
    public const double Scene = 28; private const double Melt = 2.5;
    /// <summary>Cada quadro é a média deste tanto de segundos, com mais peso no meio. É o que impede uma luz de saltar.</summary>
    private const double Blur = .42; private const int Takes = 42;

    /// <summary>Acende cada ventoinha de uma cor parada, para a pessoa dizer onde ela está. Não aparece na lista de efeitos.</summary>
    public const int Locate = -23;
    public static readonly (string Name, byte R, byte G, byte B)[] Flags = [("rosa", 255, 0, 110), ("azul", 0, 40, 255), ("verde", 0, 255, 30), ("amarela", 255, 190, 0), ("vermelha", 255, 0, 0), ("branca", 220, 220, 220), ("ciano", 0, 230, 255), ("roxa", 130, 0, 255)];
    /// <summary>A cor de cada lugar da fila em <see cref="Locate"/>.</summary>
    public static int Flag(int wire, int at) => (wire == 1 ? 4 : 0) + Math.Clamp(at, 0, MostSeats - 1);

    /// <summary>Lugares de um gabinete visto de lado, com a frente à direita. A ordem é a dos papéis nos desenhos.</summary>
    public static readonly string[] Places = ["Frente, em cima", "Frente, no meio", "Frente, embaixo", "Teto, na frente", "Teto, atrás", "Trás", "Embaixo, na frente", "Embaixo, atrás"];
    public const int MostSeats = 4;
    /// <summary>Arranjo de quem ainda não disse onde estão as ventoinhas: duas na frente e uma atrás.</summary>
    public static readonly FanSeat[] Usual = [new(2, 0, 0), new(2, 1, 2), new(1, 0, 5)];
    public static readonly FanSpot[] Home = Arrange(Usual);

    /// <summary>Do lugar escolhido para a posição no desenho. O que não faz sentido é ignorado; sem nada, vale o arranjo comum.</summary>
    public static FanSpot[] Arrange(IReadOnlyList<FanSeat>? seats)
    {
        var l = (seats ?? []).Where(s => s is not null && s.Wire is 1 or 2 && s.At is >= 0 and < MostSeats && s.Place >= 0 && s.Place < Places.Length).DistinctBy(s => (s.Wire, s.At)).OrderBy(s => s.Place).ThenByDescending(s => s.Wire).ThenBy(s => s.At).ToArray();
        if (l.Length == 0) return Arrange(Usual);
        const double Half = 1.07, Back = -4.2; bool Has(int p) => l.Any(s => s.Place == p); var tall = Has(1) && (Has(0) || Has(2)) ? 2 * Half : Half;
        (double X, double Y) At(int p) => p switch { 0 => (0, -tall), 1 => (0, 0), 2 => (0, tall), 3 => (-1.7, -tall - 2.3), 4 => (-1.7 - 2 * Half, -tall - 2.3), 5 => (Back, -tall), 6 => (-1.7, tall + 2.3), _ => (-1.7 - 2 * Half, tall + 2.3) };
        return [.. l.Select(s => new FanSpot(Places[s.Place], At(s.Place).X, At(s.Place).Y, s.Wire, s.At))];
    }

    /// <summary>As duas filas de luzes, prontas para a placa. Lugar sem ventoinha conhecida repete a última do mesmo fio.</summary>
    public static ((byte R, byte G, byte B)[] One, (byte R, byte G, byte B)[] Two) Wires((byte R, byte G, byte B)[][] frame, IReadOnlyList<FanSpot> fans)
    {
        (byte, byte, byte)[] Wire(int w)
        {
            var row = new (byte, byte, byte)[LedBoard.Row]; (byte, byte, byte)[]? last = null;
            for (int at = 0, i = 0; i < row.Length; at++)
            {
                for (var f = 0; f < fans.Count; f++) if (fans[f].Wire == w && fans[f].At == at) last = frame[f];
                if (last is not { Length: > 0 }) break;
                for (var k = 0; k < last.Length && i < row.Length; k++) row[i++] = (Lamp[last[k].Item1], Lamp[last[k].Item2], Lamp[last[k].Item3]);
            }
            return row;
        }
        return (Wire(1), Wire(2));
    }

    /// <summary>A tela já corrige as cores; a luz da ventoinha não. Sem esta curva, laranja vira amarelo e as sombras ficam lavadas.</summary>
    private static readonly byte[] Lamp = [.. Enumerable.Range(0, 256).Select(i => (byte)Math.Round(255 * Math.Pow(i / 255.0, 1.8)))];

    /// <summary>As cores de cada desenho, da sombra ao brilho.</summary>
    private static Ink[] Palette(int effect) => effect switch
    {
        Aurora => [new(0, .95, .35), new(0, .8, .7), new(.5, .1, 1), new(1, .15, .6)],
        Fire => [new(.28, 0, .14), new(.8, .05, 0), new(1, .36, 0), new(1, .84, .36)],
        Eight => [new(.3, 0, .9), new(.95, 0, .55), new(1, .4, .1), new(1, .88, .65)],
        Galaxy => [new(.3, .02, .02), new(.9, .2, .02), new(1, .55, .1), new(1, .93, .75)],
        Rain => [new(1, .05, .55), new(.6, .1, 1), new(0, .9, .85), new(1, .75, .15)],
        Heart => [new(.32, 0, .4), new(.85, 0, .16), new(1, .1, .12), new(1, .6, .5)],
        Breath => [new(.02, .1, .45), new(0, .5, .62), new(.1, .95, .72), new(.88, 1, .95)],
        Wave => [new(.32, 0, .3), new(.88, .05, .32), new(1, .45, .32), new(1, .87, .62)],
        Radar => [new(0, .2, .1), new(0, .65, .25), new(.2, 1, .4), new(.75, 1, .7)],
        Lava => [new(.27, 0, .45), new(.85, 0, .38), new(1, .28, .02), new(1, .78, .22)],
        Fireflies => [new(0, .16, .1), new(.35, .7, .05), new(1, .78, .1), new(1, .95, .55)],
        Storm => [new(.12, .02, .3), new(.3, .08, .6), new(.1, .45, .55), new(.92, .84, 1)],
        _ => [new(.45, 0, .85), new(1, .05, .45), new(1, .5, .1), new(1, .9, .6)],
    };
    /// <summary>A cor da pessoa vira uma família: uma sombra, ela mesma, uma vizinha e um brilho.</summary>
    private static Ink[] Family(Ink c) { var h = Tint(c); return [Mix(c, LightPreview.Hue(Mod(h - .09, 1)), .6) * .32, c, Mix(c, LightPreview.Hue(Mod(h + .09, 1)), .55), Mix(c, new(1, 1, 1), .62)]; }
    private static double Tint(Ink c)
    {
        double hi = Math.Max(c.R, Math.Max(c.G, c.B)), d = hi - Math.Min(c.R, Math.Min(c.G, c.B)); if (d < 1e-6) return 0;
        return Mod((hi == c.R ? (c.G - c.B) / d : hi == c.G ? 2 + (c.B - c.R) / d : 4 + (c.R - c.G) / d) / 6, 1);
    }
    private static Ink Shade(Ink[] p, double u) { u = Clamp(u) * (p.Length - 1); var i = Math.Min((int)u, p.Length - 2); return Mix(p[i], p[i + 1], u - i); }

    private const double Turn = 2 * Math.PI;
    private readonly record struct Ink(double R, double G, double B)
    {
        public static Ink operator *(Ink c, double k) => new(c.R * k, c.G * k, c.B * k);
        public static Ink operator +(Ink a, Ink b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
        public static implicit operator Ink((byte R, byte G, byte B) c) => new(c.R / 255.0, c.G / 255.0, c.B / 255.0);
    }
    private static Ink Mix(Ink a, Ink b, double k) => a * (1 - k) + b * k;
    private static double Clamp(double x) => Math.Clamp(x, 0, 1);
    private static double Mod(double a, double m) => a - Math.Floor(a / m) * m;
    private static double Ease(double x) { x = Clamp(x); return x * x * (3 - 2 * x); }

    /// <summary>Acaso que se repete: o mesmo número de entrada dá sempre o mesmo resultado, de 0 a 1.</summary>
    private static double Dice(int a, int b = 0, int c = 0)
    {
        unchecked { var h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2246822519u; h = (h ^ h >> 13) * 1274126177u; h ^= h >> 16; h *= 2654435769u; return (h ^ h >> 15) / (double)uint.MaxValue; }
    }
    /// <summary>Acaso macio, sem degraus, de 0 a 1.</summary>
    private static double Cloud(double x, double y, double z)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y), k = (int)Math.Floor(z); double u = Ease(x - i), v = Ease(y - j), w = Ease(z - k);
        double Row(int b, int c) => Dice(i, b, c) * (1 - u) + Dice(i + 1, b, c) * u;
        double Sheet(int c) => Row(j, c) * (1 - v) + Row(j + 1, c) * v;
        return Sheet(k) * (1 - w) + Sheet(k + 1) * w;
    }

    /// <summary>Um quadro inteiro: para cada ventoinha, a cor de cada luz.</summary>
    /// <param name="t">Segundos desde o começo.</param>
    /// <param name="leds">Luzes por ventoinha.</param>
    /// <param name="level">Temperatura em °C ou volume de 0 a 1, para os dois que seguem o PC. Nulo mostra um passeio; NaN é "ainda sem leitura".</param>
    public static (byte R, byte G, byte B)[][] Frame(LightSetup s, double t, IReadOnlyList<FanSpot> fans, int leds, double? level = null)
    {
        var o = new (byte, byte, byte)[fans.Count][]; if (fans.Count == 0) return o;
        if (s.Effect == Locate) return [.. fans.Select(f => { var c = Flags[Flag(f.Wire, f.At)]; return Enumerable.Repeat((c.R, c.G, c.B), leds).ToArray(); })];
        if (s.Effect == Show)
        {
            // Uma cena se dissolve na outra
            t = Math.Max(0, t); var k = (int)(t / Scene); var x = t - k * Scene; LightSetup Of(int j) => s with { Effect = Scenes[j % Scenes.Length], Rainbow = true, R = 255, G = 0, B = 60 };
            var now = Frame(Of(k), x + (k > 0 ? Melt : 0), fans, leds); var into = Ease((x - Scene + Melt) / Melt); if (into <= 0) return now; var next = Frame(Of(k + 1), x - Scene + Melt, fans, leds);
            return [.. now.Select((f, i) => f.Select((c, j) => { var d = next[i][j]; byte M(byte a, byte b) => (byte)Math.Round(a + (b - a) * into); return (M(c.R, d.R), M(c.G, d.G), M(c.B, d.B)); }).ToArray())];
        }
        var pace = s.Speed switch { 0 => .5, 2 => 1.4, _ => .8 };
        var takes = new (Brush Paint, double Weight)[Takes]; for (var k = 0; k < Takes; k++) { var at = (k + .5) / Takes; var when = Math.Max(0, t + (at - .5) * Blur); takes[k] = (Painter(s, when * pace, when, fans, level), (1 - Math.Cos(Turn * at)) / Takes); }
        var power = Math.Clamp(s.Bright, 0, 10) / 10.0;
        for (var f = 0; f < fans.Count; f++)
        {
            o[f] = new (byte, byte, byte)[leds];
            for (var i = 0; i < leds; i++)
            {
                var a = Angle(i, leds); Ink c = default; foreach (var (paint, w) in takes) { var x = paint(f, i, a, fans[f].X + .7 * Math.Sin(a), fans[f].Y - .7 * Math.Cos(a)); c += new Ink(Clamp(x.R), Clamp(x.G), Clamp(x.B)) * w; } c *= power;
                static byte B(double x) => (byte)Math.Round(255 * Clamp(x)); o[f][i] = (B(c.R), B(c.G), B(c.B));
            }
        }
        return o;
    }
    /// <summary>Ângulo de cada luz a partir do topo, no sentido do relógio. A primeira fica logo à esquerda do topo.</summary>
    private static double Angle(int i, int n) => (i + .5) / n * Turn - .79;

    private delegate Ink Brush(int fan, int led, double angle, double x, double y);

    private static Brush Painter(LightSetup s, double v, double t, IReadOnlyList<FanSpot> fans, double? level)
    {
        double top = fans.Min(f => f.Y) - .7, low = fans.Max(f => f.Y) + .7, left = fans.Min(f => f.X) - .7, right = fans.Max(f => f.X) + .7, mx = fans.Average(f => f.X), my = fans.Average(f => f.Y);
        double Up(double y) => (low - y) / (low - top); Ink mine = (s.R, s.G, s.B), white = new(1, 1, 1);
        var own = s.Rainbow; var inks = own ? Palette(s.Effect) : Family(mine); Ink Tone(double u) => Shade(inks, u); Ink across = LightPreview.Hue(Mod(Tint(mine) + .5, 1)); // a cor oposta à da pessoa
        switch (s.Effect)
        {
            case Aurora:
                // Cortinas que se dobram, com a barra de baixo mais viva e estrelas nas falhas
                return (f, i, _, x, y) =>
                {
                    var fold = Cloud(x * .45 + v * .16, y * .35 - v * .1, v * .13); var veil = Ease((Cloud(x * .8 - v * .22, y * .55 + v * .3, 9 + v * .2) - .22) * 1.9);
                    var star = Math.Pow(.5 + .5 * Math.Sin(v * 1.3 + Dice(f, i, 5) * 40), 12) * (1 - veil) * .35; return Tone((fold - .22) * 1.8) * (.04 + .96 * veil) + white * star;
                };
            case Fire:
                return (f, _, _, x, y) =>
                {
                    // Longe do fogo só chega o clarão, que treme junto
                    if (f > 1) { var glow = .3 + .5 * Cloud(v * 1.7, 3, x * .3) + .18 * Cloud(v * 3.4, 8, y); return Tone(.25 + glow * .45) * glow; }
                    var heat = Clamp(1.12 - .8 * Up(y) + (Cloud(x * 1.5, y * 1.3 + v * 2.4, v * .9) - .5) * 1.2 + (Cloud(x * 3, y * 2.6 + v * 4.2, 7 + v) - .5) * .4 - .1);
                    var spark = Math.Pow(Cloud(x * 2.4, y * 2 + v * 3.2, 20 + v * .5), 7) * 3 * Up(y); return Tone(heat) * Ease(heat * 1.7) + Tone(.9) * spark;
                };
            case Eight:
            {
                // A cabeça queima branca e a cauda esfria: ouro, magenta, violeta. O caminho guarda um resto de brasa
                var (legs, all) = Route(fans); var head = v * 4.2;
                return (f, i, a, x, y) =>
                {
                    double best = 0, near = 9; foreach (var p in Along(legs, f, a)) { var d = Mod(head - p, all); if (d < near) near = d; }
                    best = near < 6 ? Math.Pow(1 - near / 6, 1.7) : 0; return Mix(Tone(best * 1.05), white, Clamp(1 - near / .6) * .5) * (best * 1.45) + Tone(.1) * (.1 * Cloud(x * 2, y * 2, v * .8));
                };
            }
            case Pair:
            {
                // Duas luzes passeiam pelo mesmo caminho, separadas. Quando caem na mesma ventoinha, dançam juntas
                var (legs, all) = Route(fans); var walk = v * 2.7 + .9 * Math.Sin(v * .8); var half = fans.Count == 1 ? Math.PI : all / 2 + Math.PI; Ink one = own ? new(1, .3, .12) : mine, two = own ? new(0, .85, .75) : across;
                double Glow(int f, double a, double at, double wide) { var k = 0.0; foreach (var p in Along(legs, f, a)) { var d = Math.IEEERemainder(at - p, all); k = Math.Max(k, Math.Exp(-d * d / (2 * wide * wide))); } return k; }
                return (f, _, a, _, _) =>
                {
                    double p = Glow(f, a, walk, .95), q = Glow(f, a, walk + half, .95), heart = Glow(f, a, walk, .35) + Glow(f, a, walk + half, .35);
                    return one * p + two * q + white * (.35 * heart) + new Ink(.9, .6, 1) * (.6 * p * q);
                };
            }
            case Duel:
            {
                // Fogo e gelo aceleram, batem no meio, e um dos dois toma o gabinete inteiro
                const double Round = 10.5, Crash = 4.6; var n = (int)Math.Floor(v / Round); var x = v - n * Round; var spin = x < Crash ? 1.6 * x + .5 * x * x * x / 3 : 0; var order = Enumerable.Range(0, fans.Count).OrderBy(i => fans[i].Y).ThenBy(i => fans[i].X).ToArray(); var rank = new int[fans.Count]; for (var i = 0; i < order.Length; i++) rank[order[i]] = i;
                Ink fire = new(1, .22, .02), ice = new(.25, .82, 1); var win = Dice(n, 41) < .5 ? fire : ice;
                return (f, i, a, px, py) =>
                {
                    var one = rank[f] < (fans.Count + 1) / 2; var side = one ? fire : ice;
                    if (x < Crash) { var d = Mod(one ? spin - a : spin + a, Turn); var k = Math.Pow(1 - d / Turn, 2.4 - x * .3); return Mix(side, white, Clamp(1 - d / .5) * x / 7) * (k * Clamp(x * 1.5)) + side * (.05 * x); }
                    var far = Math.Sqrt((px - mx) * (px - mx) + (py - my) * (py - my)); var y = x - Crash - far * .07; if (y < 0) return side * .25;
                    var glow = Ease(y / .3) * Math.Exp(-Math.Max(0, y - .3) * 2.2); var take = Ease((y - .5) / 1.4) * (1 - Ease((y - 3.3) / 1.9)); var smoke = Ease(Cloud(px * 1.4 + v * .5, py * 1.4 - v * 1.2, v * .8) * 1.7 - .3); var rest = one ? ice : fire;
                    return Mix(new(1, .55, .8), white, glow) * glow + Mix(win * .22, Mix(win, white, .12), smoke) * take + rest * (.35 * Math.Exp(-y * 1.1) * (1 - glow) * Dice(f, i));
                };
            }
            case Galaxy:
            {
                // Buraco negro: o vazio fica entre as ventoinhas da frente, e o lado que vem na nossa direção brilha mais
                double cx = fans[0].X, cy = fans.Count > 1 ? (fans[0].Y + fans[1].Y) / 2 : fans[0].Y; var swallow = Mod(v, 11); var flare = Ease((swallow - 7) / 1.3) * (1 - Ease((swallow - 8.3) / 2.4));
                return (f, i, _, x, y) =>
                {
                    if (f > 1)
                    {
                        // Estrelas esticadas, puxadas para a frente
                        var pull = Math.Pow(Cloud(x * 1.1 - v * 1.5, y * 2.6, 3), 2.6) * 1.9; var lost = Ease((x - fans[f].X + 1.1) / 2 + .35); return Mix(new(.28, .05, .6), new(1, .8, .6), pull * lost) * (.1 + pull * lost) + white * (flare * .12);
                    }
                    var th = Math.Atan2(y - cy, x - cx); var turn = th - v * 1.5; var gas = Cloud(Math.Cos(turn) * 1.7 + 5, Math.Sin(turn) * 1.7 + 5, v * .35); var near = Math.Pow(.5 + .5 * Math.Cos(th - 2.6), 1.3);
                    var hot = (.18 + .82 * near) * (.35 + 1.05 * gas) + flare * .6; return Tone(hot * .95) * Ease(hot * 1.5);
                };
            }
            case Storm:
            {
                const double Slot = 3.2; var k = (int)Math.Floor(v / Slot); var x = v - k * Slot; var hit = Dice(k, 1) < .72; double at = left + Dice(k, 2) * (right - left), late = .2 + Dice(k, 3) * .8;
                return (_, _, _, px, py) =>
                {
                    var cloud = Cloud(px * .7 + v * .4, py * .7, v * .3); var night = Tone(cloud * .72) * (.18 + .55 * cloud); if (!hit) return night;
                    var y = x - late - (1 - Up(py)) * .09; if (y < 0) return night;
                    var road = at + (Cloud(py * 1.1, k, 5) - .5) * 2.4; var near = Math.Exp(-Math.Pow((px - road) / .75, 2)); var flash = Ease(y / .3) * Math.Exp(-Math.Max(0, y - .3) * 3.2);
                    var after = Ease(y / .5) * Math.Exp(-Math.Max(0, y - .5) * 1.4); return night + Tone(1) * (flash * (.16 + near)) + Tone(.33) * (after * .5);
                };
            }
            case Rain:
                // Cada gota tem a cor de um letreiro, e o chão molhado, embaixo, devolve todas misturadas
                return (_, _, _, x, y) =>
                {
                    var floor = Ease((.3 - Up(y)) / .3) * (.35 + .5 * Cloud(x * 1.2, v * .9, 4)); Ink c = Tone(Cloud(x * .8 + v * .25, v * .3, 2) * 1.3 - .15) * (.05 + floor); var wide = right - left; var drops = Math.Max(3, (int)Math.Ceiling(wide * 1.5)); var fall = low - top + 2.6;
                    for (var j = 0; j < drops; j++)
                    {
                        var pace = 2.2 + 1.4 * Dice(j, 11); var run = v * pace / fall + Dice(j, 12); var n = (int)Math.Floor(run); var at = left + (j + Dice(j, n, 13)) / drops * wide; var d = top + (run - n) * fall - y;
                        if (d < 0 || d > 2.1) continue;
                        var k = Math.Pow(1 - d / 2.1, 1.5) * Math.Exp(-Math.Pow((x - at) / .5, 2)); c += Mix(Tone(Dice(j, n, 14)), white, Clamp(1 - d / .4) * .35) * (k * 1.4);
                    }
                    return c;
                };
            case Neon:
            {
                // Uma noite de verão em 28 segundos. A primeira ventoinha é o céu, a segunda é o mar e as outras são a cidade
                var x = Mod(v, 28); double dusk = Ease((x - 8) / 5) * (1 - Ease((x - 24.5) / 3.5)), chase = Ease((x - 17.5) / 2) * (1 - Ease((x - 22) / 2)), sun = Ease((x - 1) / 10) * (1 - Ease((x - 14) / 9)); // volta para cima de noite, sem ninguém ver
                Ink gold = new(1, .62, .05), coral = new(1, .16, .06), pink = new(1, .02, .42), violet = new(.42, 0, 1), aqua = new(0, .85, 1), deep = new(.03, .05, .5), red = new(1, 0, .02), blue = new(0, .08, 1);
                Ink Siren(double a, int way) => Mix(red, blue, .5 + .5 * Math.Sin(a * way + v * 3.4));
                double Run(double a, double pace, double tail) { var d = Mod(v * pace - a, Turn); return d < tail ? Math.Pow(1 - d / tail, 1.8) : 0; }
                return (f, i, a, px, py) =>
                {
                    var up = Math.Cos(a); // 1 no topo da própria ventoinha, -1 embaixo
                    if (f == 0)
                    {
                        var height = .5 + .5 * up; var sky = height > .5 ? Mix(pink, violet, (height - .5) * 2 * (.35 + .65 * sun)) : Mix(coral, pink, height * 2); var disc = Math.Exp(-Math.Pow((up - (1 - 2.5 * sun)) / .5, 2));
                        var night = Mix(new(.12, 0, .5), pink, .35 + .35 * Math.Sin(v * .8 + a)) * .3 + pink * Run(a, 2.6, 2.6) + aqua * Run(a + Math.PI, 2.6, 2.6);
                        return Mix(Mix(Mix(sky * .8, gold, disc * (1 - sun * .4)), night, dusk), Siren(a, 1), chase);
                    }
                    if (f == 1)
                    {
                        var wave = Cloud(px * 1.8 + v * .5, py * 3 + v * 1.1, v * .5); var path = Math.Exp(-Math.Pow(Math.Sin(a) / .55, 2)) * (.5 + .5 * up); var sea = Mix(violet, pink, .5 + .5 * up) * (.3 + .75 * wave) + gold * (path * (1 - sun) * (.4 + wave)) + coral * (path * sun * wave);
                        var night = Mix(deep, aqua, Ease((wave - .3) * 2)) * (.45 + .4 * wave) + pink * (.75 * Run(-a, 2.6, 2.2));
                        return Mix(Mix(sea, night, dusk), Siren(a, -1), chase);
                    }
                    // Letreiros: rosa e azul se misturam e dão a volta devagar, respirando
                    var sign = Mix(pink, aqua, Ease(.5 + .8 * Math.Sin(a + v * 1.1))) * (.8 + .2 * Math.Sin(v * 1.7));
                    var day = Mix(coral, pink, .5 + .5 * Math.Sin(a + v * .7)) * .7; return Mix(Mix(day, sign, Math.Max(dusk, .15 + .45 * sun)), Siren(a, 1), chase);
                };
            }
            case Bow:
            {
                // Prisma: a luz branca vem de trás e se abre em cores nas ventoinhas da frente
                var cy = fans.Count > 1 ? (fans[0].Y + fans[1].Y) / 2 : fans[0].Y; var tall = fans.Count > 1 ? .62 : .62;
                return (f, _, _, x, y) =>
                {
                    if (f > 1) { var beam = Math.Pow(.5 + .5 * Math.Cos(x * 1.5 - v * 2.4), 2); return new Ink(1, .93, .84) * (.16 + .8 * beam); }
                    double dx = x - fans[0].X + 1.7, dy = y - cy; var u = .5 + Math.Atan2(dy, dx) * tall + .06 * Math.Sin(v * .6); var ray = .5 + .5 * Math.Cos(Math.Sqrt(dx * dx + dy * dy) * 1.5 - v * 2.4);
                    return (own ? (Ink)LightPreview.Hue(Clamp(u) * .82) : Tone(u)) * (.42 + .58 * ray) + white * (.18 * Math.Pow(ray, 6));
                };
            }
            case Meteor:
            {
                // Mesmo passo e mesma pausa do Meteoro da placa: 0,57 s por ventoinha e volta a cada 7,1 s no devagar. Na pausa fica só a brasa de onde ele caiu
                const double Lap = .57; var pace = t * (s.Speed switch { 0 => 1, 2 => 2.35, _ => 1.41 }); var round = fans.Count == 1 ? 2.2 : 7.1; var n = (int)Math.Floor(pace / round); var x = pace - n * round; var last = fans.Count - 1;
                if (own) inks = (n % 3) switch { 0 => [new(.35, 0, .85), new(1, .05, .45), new(1, .5, .08), new(1, .9, .6)], 1 => [new(.12, .1, .7), new(0, .6, .7), new(.2, 1, .6), new(.9, 1, .8)], _ => [new(.4, 0, .5), new(1, .08, .08), new(1, .3, .5), new(1, .85, .9)] };
                // De trás para a frente: a cidade vem por último na lista, então o caminho começa nela
                int Step(int f) => f < 2 ? fans.Count > 2 ? f + fans.Count - 2 : f : last - f;
                return (f, _, a, px, py) =>
                {
                    var turn = Mod(a + .79, Turn) / Turn; var d = x - (Step(f) + turn) * Lap; var k = d is < 0 or > .95 ? 0 : Math.Pow(1 - d / .95, 1.6); var c = Mix(Tone(k), white, Clamp(1 - d / .1) * .5) * (k * 1.4);
                    var y = x - (last + 1) * Lap - (last - Step(f)) * .22; var ember = y < 0 ? 0 : Ease(y / .35) * Math.Exp(-y * 1.05) * (.35 + .65 * Cloud(px * 2, py * 2, pace * 1.6)); return c + Tone(.4 + .3 * ember) * (ember * (Step(f) == last ? .75 : .22));
                };
            }
            case Breath:
            {
                // Maré: a água sobe com espuma na borda e, quando desce, deixa a areia molhada
                var x = Mod(v / 9, 1); var tide = .5 - .5 * Math.Cos(Turn * x); var sand = own ? new Ink(1, .52, .2) : across;
                return (_, _, _, px, py) =>
                {
                    var deep = tide * 1.2 - .08 + .07 * Math.Sin(px * 1.6 + v * 1.9) + .04 * Math.Sin(v * 3.1 - px) - Up(py); var water = Ease(deep / .16 + .5); var foam = Math.Exp(-Math.Pow(deep / .085, 2)); var light = Cloud(px * 1.8 + v * .5, py * 1.8 - v * .4, v * .5);
                    return Mix(sand * (.12 + .4 * Ease(1 + deep * 1.6)), Tone(.72 - deep * .8 + (light - .5) * .5) * (.4 + .75 * light), water) + Tone(1) * (foam * .7);
                };
            }
            case Wave:
                // Seda: duas ondulações se cruzam, e o brilho corre pelas dobras
                return (_, _, _, x, y) =>
                {
                    var n = Math.Sin(x * .55 + y * 1.15 - v * 1.15 + 2 * Cloud(x * .5, y * .5, v * .25)); var m = Math.Sin(x * .85 - y * .8 + v * .75); var fold = .5 + .25 * (n + m); return Tone(fold * 1.1 - .05) * (.22 + .78 * Ease(.5 + .5 * n)) + white * (.4 * Math.Pow(fold, 9));
                };
            case Planets:
            {
                // Eclipse: a de cima é o Sol, a de baixo é o horizonte e as de trás são o céu, que escurece e mostra as estrelas
                var x = Mod(v, 22); var moon = 2.3 - 4.6 * Clamp((x - 2) / 17); var dark = Ease(1.15 - Math.Abs(moon) / 1.35); var gem = Math.Exp(-Math.Pow((moon + .62) / .17, 2));
                return (f, i, a, px, py) =>
                {
                    double hx = .8 * Math.Sin(a), hy = -.8 * Math.Cos(a);
                    if (f == 0)
                    {
                        var far = Math.Sqrt((hx - moon) * (hx - moon) + hy * hy); var hidden = Ease((1.2 - far) / .4); var crown = Ease(1.5 - Math.Abs(moon) / .42) * (.22 + .3 * Cloud(Math.Cos(a - v * .3) * 1.6 + 4, Math.Sin(a - v * .3) * 1.6 + 4, v * .5));
                        var side = Math.IEEERemainder(a - Math.PI / 2, Turn); return Mix(new(1, .55, .08), new(1, .85, .45), .5 + .5 * Math.Sin(a * 2 + v)) * (1 - hidden) + new Ink(1, .6, .85) * crown + white * (gem * Math.Exp(-side * side / .5));
                    }
                    if (f == 1) { var line = Math.Exp(-Math.Pow((hy - .35) / .42, 2)); var day = Mix(new(1, .62, .25), new(.25, .75, .8), Ease(.5 - hy * .6)) * .75; var night = Mix(new(.2, .02, .4), new(1, .25, .15), line) * (.22 + .78 * line); return Mix(day, night, dark); }
                    var star = Math.Pow(.5 + .5 * Math.Sin(v * 1.1 + Dice(f, i, 7) * 40), 6); return Mix(Mix(new(.2, .72, .85), new(.95, .75, .45), Ease(.5 + hy * .6)) * .75, new Ink(.16, .02, .36) * .6 + white * (star * .75), dark);
                };
            }
            case Radar:
                return (f, i, _, x, y) =>
                {
                    var run = v * 1.6 - Math.Atan2(y - my, x - mx); var d = Mod(run, Turn); var turn = (int)Math.Floor(run / Turn); var found = Dice(f * 64 + i, turn, 31) > .84; var k = Math.Pow(Clamp(1 - d / 3), 1.8);
                    return Tone(.15 + .75 * k) * (.12 + .88 * k) + (found ? (own ? new Ink(1, .5, .02) : across) * (1.2 * Math.Exp(-d * .75)) : default);
                };
            case Lava:
                // Lâmpada de lava: bolhas quentes sobem da ventoinha de baixo para a de cima, se juntam e se separam
                return (f, _, _, x, y) =>
                {
                    var heat = 0.0; for (var j = 0; j < 5; j++) { var way = v * (.34 + .11 * j) + Dice(j, f > 1 ? 3 : 1, 51) * Turn; double by = (top + low) / 2 - (low - top) * .56 * Math.Cos(way), bx = fans[f].X + .5 * Math.Sin(v * (.5 + .13 * j) + j * 2.2), q = (x - bx) * (x - bx) + (y - by) * (y - by); heat += (fans.Count == 1 ? .42 : .85) * Math.Exp(-q / (.42 + .1 * (j % 3))); }
                    return Tone(heat * .95) * (.3 + .7 * Ease(heat * 1.3));
                };
            case Fireflies:
            {
                // Cada luz pisca no seu tempo, e aos poucos todas entram no mesmo ritmo
                var together = Ease(.5 - .62 * Math.Cos(Turn * v / 20));
                return (f, i, _, x, y) =>
                {
                    var k = Math.Pow(.5 + .5 * Math.Cos(Turn * (v * .33 + Dice(f, i, 61) * (1 - together) + x * .02)), 5); return Tone(.08 + .1 * Cloud(x, y, v * .3)) * (.3 + .4 * Cloud(x * .8, y * .8 + v * .2, 3)) + Tone(.5 + .3 * Dice(f, i, 62) + .15 * k) * k;
                };
            }
            case LedBoard.Temperature:
            {
                // Um termômetro: de 30 °C, embaixo, a 90 °C, em cima
                var c = level ?? 62.5 - 22.5 * Math.Cos(t * .8); if (double.IsNaN(c)) return (_, _, _, _, _) => white * .04;
                var fill = Math.Clamp((c - 30) / 60, .06, 1); Ink heat = LedBoard.Heat(c); return (_, _, _, _, y) => { var edge = fill - Up(y); return Mix(heat, white, Clamp(1 - Math.Abs(edge) / .08) * .35) * (.05 + .95 * Ease(edge / .16 + .5)); };
            }
            case LedBoard.Music:
            {
                var fill = Clamp(double.IsNaN(level ?? 0) ? 0 : level ?? Math.Pow(Math.Abs(Math.Sin(t * 5) * .6 + Math.Sin(t * 8.3) * .4), .8));
                return (_, _, _, _, y) => { var up = Up(y); return (own ? Mix(new(.1, 1, .45), Mix(new(1, .7, .05), new(1, .05, .5), Clamp(up * 2 - 1)), Clamp(up * 2)) : Tone(.33 + .5 * up)) * (.03 + .97 * Ease((fill * 1.12 - up) / .14 + .5) * Clamp(fill * 6)); };
            }
            default: // Coração
            {
                // A batida nasce na ventoinha de cima, corre viva para baixo e chega atrás já escura, como sangue que volta
                var x = v * .95;
                return (_, _, _, px, py) =>
                {
                    var far = Math.Sqrt((px - fans[0].X) * (px - fans[0].X) + (py - fans[0].Y) * (py - fans[0].Y)); var y = Mod(x - far * .085, 1.3);
                    static double Beat(double z) => z < 0 ? 0 : z < .12 ? Ease(z / .12) : Math.Exp(-(z - .12) * 5.5);
                    var k = Math.Max(Beat(y), .75 * Beat(y - .34)); var spent = Clamp((far - .7) / 3.6); return Tone((.25 + .8 * k) * (1 - .55 * spent)) * (.1 + .9 * k);
                };
            }
        }
    }

    /// <summary>Em que pontos do caminho está uma luz. Pode ser mais de um: o caminho passa duas vezes por algumas ventoinhas.</summary>
    private static IEnumerable<double> Along(List<Leg> legs, int fan, double a)
    {
        foreach (var l in legs) if (l.Fan == fan) for (var q = Mod((a - l.In) * l.Way, Turn); q <= l.Sweep; q += Turn) yield return l.From + q;
    }
    private readonly record struct Leg(int Fan, double In, double Sweep, int Way, double From);
    /// <summary>O caminho do cometa: dá a volta em cada ventoinha, sai do lado da próxima e inverte o giro, como quem desenha um oito.</summary>
    private static (List<Leg> Legs, double All) Route(IReadOnlyList<FanSpot> fans)
    {
        var walk = Enumerable.Range(0, fans.Count).Concat(Enumerable.Range(1, Math.Max(0, fans.Count - 2)).Reverse()).ToArray(); var legs = new List<Leg>(); double from = 0;
        if (walk.Length == 1) return ([new(0, 0, Turn - 1e-9, 1, 0)], Turn);
        double To(int a, int b) => Math.Atan2(fans[b].X - fans[a].X, -(fans[b].Y - fans[a].Y));
        for (var k = 0; k < walk.Length; k++)
        {
            int me = walk[k], was = walk[(k + walk.Length - 1) % walk.Length], next = walk[(k + 1) % walk.Length], way = me % 2 == 0 ? 1 : -1;
            var sweep = Mod((To(me, next) - To(me, was)) * way, Turn); if (sweep < 2) sweep += Turn; legs.Add(new(me, To(me, was), sweep - 1e-9, way, from)); from += sweep;
        }
        return (legs, from);
    }
}
