namespace Lastro.Core.Machine;

/// <param name="Speed">0 devagar, 1 média, 2 rápida.</param>
/// <param name="Bright">De 0 a 10.</param>
/// <param name="Rainbow">Cores do arco-íris no lugar da cor escolhida.</param>
/// <param name="Zone">0 tudo, 1 e 2 os conectores de ventoinhas e fitas com cor por luz (JRAINBOW).</param>
/// <param name="Lights">Quantas luzes a placa acha que há em cada conector. 0 deixa como está.</param>
public sealed record LightSetup(int Effect = 1, byte R = 255, byte G = 0, byte B = 0, int Speed = 1, int Bright = 10, bool Rainbow = false, int Zone = 0, int Lights = 0);

/// <param name="Color">Aceita a cor escolhida.</param>
/// <param name="Rainbow">Aceita as cores do arco-íris.</param>
/// <param name="Live">Quem faz é o ícone do Lastro, e não a placa: para quando ele fecha.</param>
public sealed record LightEffect(int Id, string Name, string Look, bool Color, bool Rainbow, bool Speed = true, bool Basic = false, bool Live = false);

/// <summary>
/// O controlador de luz da MSI MAG B650 TOMAHAWK WIFI, ligado por USB dentro da placa. Só o formato do registro: quem conversa é outro.
/// O formato foi conferido com o estado que esta placa devolve. Tudo que o Lastro não conhece volta igual ao que foi lido.
/// </summary>
public static class LedBoard
{
    public const int Vendor = 0x1462, Product = 0x7D75, Size = 185, Temperature = -1, Music = -2, Mix = -3;
    public const byte Report = 0x52;
    private const int Jrgb1 = 1, Rainbow1 = 31, Rainbow2 = 42, Sync = 74, Jrgb2 = 134, SaveAt = 184, Direct = 0x25, Last = 39, Count = 10;
    /// <summary>O valor de fábrica, e o maior que o Lastro escreve.</summary>
    public const int MostLights = 100;

    public static readonly LightEffect[] Effects =
    [
        // Desenhos do Lastro, com todas as ventoinhas juntas
        new(LightArt.Neon, "Pôr do sol neon", "O sol desce no céu, o mar reflete e a cidade acende", false, false, true, true, true),
        new(LightArt.Eight, "Cometa em oito", "A cabeça queima branca, a cauda esfria e ele salta de uma ventoinha para a outra", true, true, true, true, true),
        new(LightArt.Planets, "Eclipse", "A lua cobre o sol em cima, e atrás o céu escurece e mostra as estrelas", false, false, true, true, true),
        new(LightArt.Lava, "Lâmpada de lava", "Bolhas quentes sobem de uma ventoinha para a outra", true, true, true, true, true),
        new(LightArt.Fire, "Fogueira", "As chamas sobem na frente e o clarão treme atrás", true, true, true, true, true),
        new(Temperature, "Temperatura do processador", "Um termômetro que sobe de baixo para cima", false, false, false, true, true),
        new(1, "Cor fixa", "Uma cor só, parada", true, false, false, true), new(0, "Apagadas", "Todas as luzes desligadas", false, false, false, true),
        new(LightArt.Show, "Espetáculo", "Todos os desenhos, um se dissolvendo no outro", false, false, true, false, true),
        new(LightArt.Galaxy, "Buraco negro", "Um disco de fogo gira na frente e puxa as estrelas de trás", true, true, true, false, true),
        new(LightArt.Bow, "Prisma", "A luz branca vem de trás e se abre em cores na frente", true, true, true, false, true),
        new(LightArt.Aurora, "Aurora", "Cortinas de luz se dobram entre as estrelas", true, true, true, false, true),
        new(LightArt.Duel, "Duelo", "Fogo e gelo aceleram, batem, e um dos dois vence", false, false, true, false, true),
        new(LightArt.Pair, "Dança de dois", "Duas luzes passeiam separadas e dançam quando se encontram", true, true, true, false, true),
        new(LightArt.Breath, "Maré", "A água sobe com espuma e desce deixando a areia molhada", true, true, true, false, true),
        new(LightArt.Fireflies, "Vaga-lumes", "Cada luz pisca no seu tempo, até todas entrarem no mesmo ritmo", true, true, true, false, true),
        new(LightArt.Wave, "Seda", "Dobras de cor deslizam como tecido ao vento", true, true, true, false, true),
        new(LightArt.Rain, "Chuva neon", "Gotas coloridas caem e se misturam no chão molhado", true, true, true, false, true),
        new(LightArt.Storm, "Tempestade", "Nuvens roxas, raios que descem e o brilho que sobra", true, true, true, false, true),
        new(LightArt.Meteor, "Meteoro", "Vem de trás, cai na frente e deixa a brasa acesa", true, true, true, false, true),
        new(LightArt.Heart, "Coração", "A batida sai viva da frente e chega escura atrás", true, true, true, false, true),
        new(LightArt.Radar, "Radar", "Um feixe varre o gabinete e acende o que encontra", true, true, true, false, true),
        // Seguem o som do PC
        new(LightArt.Party, "Balada", "Sorteia os efeitos de música e as cores, e troca na batida", false, false, false, false, true),
        new(Music, "Batida", "Cada batida nasce embaixo e corre pelas ventoinhas", true, true, false, false, true),
        new(LightArt.Bars, "Equalizador", "Grave, voz e agudo, cada um em uma ventoinha", true, true, false, false, true),
        new(LightArt.Chase, "Cometa no ritmo", "Dois cometas dão um salto a cada batida", true, true, false, false, true),
        new(LightArt.Fireworks, "Fogos", "Cada batida estoura em uma ventoinha diferente", true, true, false, false, true),
        new(LightArt.Bonfire, "Fogo dançante", "O fogo cresce com o grave e solta fagulhas nos agudos", true, true, false, false, true),
        // Originais da placa: repetem em cada fio, mas funcionam sem o Lastro e podem ficar gravados
        new(7, "Meteoro da placa", "Um risco de luz que gira", true, true), new(17, "Meteoro duplo", "Dois riscos seguidos, um logo atrás do outro", false, true), new(26, "Arco-íris da placa", "As cores passam girando", false, true),
        new(2, "Respiração da placa", "Acende e apaga devagar", true, false), new(15, "Anel de cores", "Uma faixa com todas as cores passa pelas ventoinhas", false, true), new(23, "Onda de cor", "A luz anda como uma onda", true, true),
        new(21, "Pulso de cor", "Pulsa, trocando de cor", true, true), new(22, "Troca de cor", "Passa de uma cor para outra", false, true), new(16, "Planetas da placa", "Três luzes, cada uma na sua velocidade", false, true),
        new(18, "Energia", "Respira na sua cor, com faíscas coloridas", true, false), new(20, "Relógio", "Cada cor cobre a anterior, luz por luz", false, true), new(27, "Vaivém", "A luz vai e volta", true, true), new(36, "Pilha", "As luzes se empilham", true, true),
        new(5, "Relâmpago", "Sua cor acesa, com clarões brancos", true, false), new(3, "Piscar", "Acende e apaga de uma vez", true, true), new(4, "Piscar duplo", "Duas piscadas e uma pausa", true, false), new(35, "Arco-íris piscando", "O anel de cores em piscadas duplas", false, true),
        new(Mix, "Mistura", "Troca entre os originais a cada 30 segundos", true, true, true, false, true),
    ];
    /// <summary>Efeito feito pela própria placa, igual em cada fio.</summary>
    public static bool Native(int id) => id is > 1 or Mix;
    public static readonly int[] Mixed = [26, 7, 23, 15, 17, 16];
    public static LightEffect? Effect(int id) => id == LightArt.Locate ? Finder : Array.Find(Effects, e => e.Id == id);
    private static readonly LightEffect Finder = Effects[0] with { Id = LightArt.Locate, Name = "Localizar", Look = "Cada ventoinha de uma cor", Color = false, Speed = false, Rainbow = false, Live = true, Basic = true };

    /// <summary>O registro tem a cara do que esta placa devolve? Na dúvida, nada é escrito.</summary>
    public static bool Known(ReadOnlySpan<byte> r)
    {
        if (r.Length < Size || r[0] != Report || r[Size..].ContainsAnyExcept((byte)0) || r[SaveAt] > 1) return false;
        foreach (var z in (ReadOnlySpan<int>)[Jrgb1, Rainbow1, Rainbow2, Sync, Jrgb2]) if (r[z] > Last || (r[z + 4] >> 2 & 0x1F) > 10 || (r[z + 4] & 3) > 2) return false;
        return true;
    }

    /// <summary>O registro novo, a partir do que a placa tem agora. Só mexe nos conectores escolhidos.</summary>
    /// <param name="save">Verdadeiro grava na memória da placa. Falso vale até o PC desligar.</param>
    public static byte[] Apply(ReadOnlySpan<byte> now, LightSetup s, bool save = false)
    {
        if (!Known(now)) throw new InvalidDataException("O controlador de luz respondeu de um jeito desconhecido");
        if (Effect(s.Effect) is not { Live: false } e) throw new ArgumentOutOfRangeException(nameof(s));
        var r = now[..Size].ToArray(); var custom = e.Color && !(s.Rainbow && e.Rainbow);
        var power = (byte)(Math.Clamp(s.Speed, 0, 2) | Math.Clamp(s.Bright, 0, 10) << 2); var flags = (byte)(e.Id != 18 && (custom || e.Id is 0) ? 0x80 : 0); // a Energia usa a cor escolhida mesmo sem o aviso, e foi filmada assim
        void Zone(int z, byte effect, byte p, byte f) { r[z] = effect; r[z + 1] = r[z + 5] = s.R; r[z + 2] = r[z + 6] = s.G; r[z + 3] = r[z + 7] = s.B; r[z + 4] = p; r[z + 8] = f; }
        if (s.Zone is 0 or 1) Zone(Rainbow1, (byte)e.Id, power, flags);
        if (s.Zone is 0 or 2) Zone(Rainbow2, (byte)e.Id, power, flags);
        if (s.Lights > 0) foreach (var (z, at) in new[] { (1, Rainbow1), (2, Rainbow2) }) if (s.Zone == 0 || s.Zone == z) r[at + Count] = (byte)Math.Clamp(s.Lights, 1, MostLights);
        if (s.Zone == 0 || r[Sync] == Direct)
        {
            // Os efeitos de fita não existem nos conectores de uma cor só: eles acompanham o registro geral
            Zone(Sync, (byte)e.Id, (byte)(power | (e.Id > 5 ? 0x80 : 0)), (byte)(flags | 1));
            if (s.Zone == 0 && e.Id <= 5) { Zone(Jrgb1, (byte)e.Id, power, flags); Zone(Jrgb2, (byte)e.Id, power, flags); }
        }
        r[SaveAt] = (byte)(save ? 1 : 0); return r;
    }

    /// <summary>Quantas luzes de cada conector cabem no pedido luz por luz, e o tamanho dele.</summary>
    public const int Row = 40, FrameSize = 725;

    /// <summary>
    /// O registro que entrega as luzes ao programa, uma por uma. Nunca é gravado na memória da placa: ao desligar o PC, volta o que ela tinha.
    /// Formato conferido em tabelas públicas da comunidade e na própria placa.
    /// </summary>
    public static byte[] Open(ReadOnlySpan<byte> now)
    {
        if (!Known(now)) throw new InvalidDataException("O controlador de luz respondeu de um jeito desconhecido");
        var r = now[..Size].ToArray();
        foreach (var z in (ReadOnlySpan<int>)[Rainbow1, Rainbow2]) { r[z] = 1; r[z + 4] = 0x29; r[z + 8] = 0x80; r[z + Count] = Row; }
        r[Sync] = Direct; r[Sync + 4] = 0xA9; r[Sync + 8] = 0xBF; r[SaveAt] = 0; return r;
    }
    public static bool Opened(ReadOnlySpan<byte> r) => r.Length >= Size && r[Sync] == Direct && r[Rainbow1 + Count] == Row && r[Rainbow2 + Count] == Row;

    /// <summary>Um quadro: a cor de cada luz dos dois conectores, na ordem em que estão ligadas.</summary>
    public static byte[] Picture(ReadOnlySpan<(byte R, byte G, byte B)> one, ReadOnlySpan<(byte R, byte G, byte B)> two)
    {
        if (one.Length > Row || two.Length > Row) throw new ArgumentOutOfRangeException(nameof(one));
        var b = new byte[FrameSize]; (b[0], b[1], b[2]) = (0x53, 0x25, 0x06); const int Start = 5 + 2 * 3; // as duas primeiras são os conectores de uma cor só
        void Put(int at, ReadOnlySpan<(byte R, byte G, byte B)> l) { for (var i = 0; i < l.Length; i++) (b[at + 3 * i], b[at + 3 * i + 1], b[at + 3 * i + 2]) = l[i]; }
        Put(Start, one); Put(Start + 3 * Row, two); return b;
    }

    /// <summary>O que está aceso agora, para a tela abrir mostrando a verdade.</summary>
    /// <summary>Quantas luzes a placa acha que há em cada conector. Com mais do que existe, o risco de luz passa um tempo onde não há nada.</summary>
    public static int Lights(ReadOnlySpan<byte> r, int zone = 1) => r[(zone == 2 ? Rainbow2 : Rainbow1) + Count];
    public static LightSetup? Read(ReadOnlySpan<byte> r)
    {
        if (!Known(r)) return null;
        var z = Rainbow1; var e = Effect(r[z]);
        return e is null ? null : new(e.Id, r[z + 1], r[z + 2], r[z + 3], r[z + 4] & 3, r[z + 4] >> 2 & 0x1F, (r[z + 8] & 0x80) == 0 && e.Rainbow, Same(r) ? 0 : 1);
        static bool Same(ReadOnlySpan<byte> r) => r.Slice(Rainbow1, 9).SequenceEqual(r.Slice(Rainbow2, 9));
    }
    /// <summary>Compara sem o byte de gravar, que a placa pode devolver de outro jeito.</summary>
    public static bool Same(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => a.Length >= SaveAt && b.Length >= SaveAt && a[..SaveAt].SequenceEqual(b[..SaveAt]);

    /// <summary>Azul até 40 °C, verde a 55, amarelo a 70 e vermelho a partir de 85.</summary>
    public static (byte R, byte G, byte B) Heat(double c) => LightPreview.Hue((1 - Math.Clamp((c - 40) / 45, 0, 1)) * 2 / 3);
}

/// <summary>
/// Desenho de cada efeito nas ventoinhas, com os tempos lidos em vídeo desta placa com ventoinhas de 8 luzes. A luz anda pela fila inteira que a placa
/// acha que existe, e só depois recomeça. Não deu para ler no vídeo e são aproximados: o Piscar duplo, a pausa do Anel de cores, e a velocidade média
/// e rápida do que não é Meteoro nem Arco-íris.
/// </summary>
public static class LightPreview
{
    /// <summary>As sete cores que a placa usa, em ordem, quando troca de cor sozinha.</summary>
    internal static readonly (byte R, byte G, byte B)[] Seven = [(255, 0, 0), (255, 70, 0), (255, 200, 0), (0, 255, 0), (0, 0, 255), (75, 0, 255), (165, 0, 255)];
    public static (byte R, byte G, byte B) Hue(double h)
    {
        h = (h - Math.Floor(h)) * 6; var x = (byte)Math.Round(255 * (1 - Math.Abs(h % 2 - 1)));
        return (int)h switch { 0 => (255, x, 0), 1 => (x, 255, 0), 2 => (0, 255, x), 3 => (0, x, 255), 4 => (x, 0, 255), _ => (255, 0, x) };
    }

    /// <param name="t">Segundos desde o começo do efeito.</param>
    /// <param name="fan">Posição da ventoinha na fila do conector, a partir de 0.</param>
    /// <param name="strand">Tamanho da fila, em ventoinhas, que a placa percorre.</param>
    /// <param name="level">Temperatura em °C, para o efeito que a segue. Nulo mostra um passeio de 40 a 85.</param>
    public static (byte R, byte G, byte B)[] Frame(LightSetup s, double t, int n, double? level = null, int fan = 0, double strand = 1)
    {
        var o = new (byte, byte, byte)[n];
        if (s.Effect == LedBoard.Mix) { var i = (int)(t / 8); return Frame(s with { Effect = LedBoard.Mixed[i % LedBoard.Mixed.Length] }, t % 8 + i % 5 * .001, n, null, fan, strand); } // no desenho a troca é mais rápida
        if (LightArt.Is(s.Effect)) return LightArt.Frame(s, t, [new("", 0, 0)], n, level)[0];
        if (LedBoard.Effect(s.Effect) is not { } e || s.Effect == 0) return o;
        const double Led = .0707; // segundos por luz do Meteoro, no devagar
        strand = Math.Max(strand, fan + 1); var v = t * (e.Speed ? s.Speed switch { 0 => 1, 2 => 2.35, _ => 1.41 } : 1); var auto = e.Rainbow && (s.Rainbow || !e.Color); (byte R, byte G, byte B) mine = (s.R, s.G, s.B);
        (byte R, byte G, byte B) Pick(double k) => auto ? Seven[(int)(((long)k % 7 + 7) % 7)] : mine;
        static double Tail(double d, double len) => d >= 0 && d < len ? Math.Pow(1 - d / len, 1.3) : 0;
        static double Hump(double d, double up, double down) => d < 0 ? 0 : d < up ? d / up : Math.Max(0, 1 - (d - up) / down);
        static double Breath(double x) { x %= 3.35; return x < 2.75 ? Math.Min(1, 1.3 * Math.Sin(Math.PI * x / 2.75)) : 0; }
        // O mais forte entre a passada de agora e a anterior, que ainda pode estar apagando no fim da fila
        (double A, long K) Pass(double period, Func<double, double> at) { var k = (long)Math.Floor(v / period); double now = at(v - k * period), old = k > 0 ? at(v - (k - 1) * period) : 0; return old > now ? (old, k - 1) : (now, k); }
        for (var i = 0; i < n; i++)
        {
            var p = (double)i / n; var g = fan + p; double a = 1; var c = Pick(0);
            switch (s.Effect)
            {
                case 2: a = Breath(v); break;
                case 3: { var x = v + .1; a = x >= 1.6 && x % 1.6 < .2 ? 1 : 0; c = Pick(x / 1.6 - 1); break; } // começa apagado
                case 4: a = (v + .3) % 1.6 is < .2 or (> .35 and < .55) ? 1 : 0; break;
                case 5: if ((v + .1) % .575 < .08) c = (255, 255, 255); break;
                case 7: { var (q, k) = Pass((strand * 8 + 2) * Led, x => Tail(x - g * 8 * Led, .45)); (a, c) = (q, Pick(k)); break; }
                case 17: { var (q, k) = Pass((strand * 8 + 8) * Led, x => Math.Max(Hump(x - g * 8 * Led, .25, .75), .85 * Hump(x - .55 - g * .66, .25, .75))); (a, c) = (q, Pick(k)); break; }
                case 15: case 35:
                {
                    double d = 0; var (q, _) = Pass(strand * .45 + 3.5, x => { var z = x - .3 - g * .45; var y = z is > 0 and < 2.7 ? Math.Min(1, Math.Min(z / .12, (2.7 - z) / .4)) : 0; if (y > 0) d = z; return y; });
                    a = q; c = Hue(d / 2.7 * .78); if (s.Effect == 35 && v % 1.57 is > 1 and < 1.2 or > 1.4) a = 0; break;
                }
                case 26: c = Hue(t / (s.Speed switch { 0 => 6, 2 => 2.35, _ => 3.35 }) - g * .235); break;
                case 16:
                {
                    double Dot(double pace, double tail) => Pass(strand * pace + .14, x => Tail(x - g * pace, tail)).A;
                    c = ((byte)(255 * Dot(.57, .4)), (byte)(255 * Dot(1, .7)), (byte)(255 * Dot(1.4, 1.1))); break;
                }
                case 18:
                {
                    a = 1; var b = v < .25 ? 0 : Breath(v - .25); var (q, k) = Pass((strand * 8 + 2) * .0304, x => Tail(x - g * .243, .1)); var z = Seven[(int)(k % 7)];
                    c = ((byte)(z.R * q + mine.R * b * (1 - q)), (byte)(z.G * q + mine.G * b * (1 - q)), (byte)(z.B * q + mine.B * b * (1 - q))); break;
                }
                case 20: { var k = Math.Floor((v - .2 - g) / strand); a = k < 0 ? 0 : 1; c = Pick(Math.Max(0, k)); break; }
                case 21: { var x = v % 4.85; a = x < .3 ? x / .3 : x < 1.6 ? 1 : x < 3.2 ? (3.2 - x) / 1.6 : 0; c = Pick(v / 4.85); break; }
                case 22: { double x = v % 4, k = v / 4; var w = Math.Max(0, x - 3); var (f, z) = (Pick(k), Pick(k + 1)); c = ((byte)(f.R + (z.R - f.R) * w), (byte)(f.G + (z.G - f.G) * w), (byte)(f.B + (z.B - f.B) * w)); break; }
                case 23: { var (q, k) = Pass(strand * 1.65 + 1.2, x => x - g * 1.65 is > 0 and < 1.2 and var d ? Math.Sin(Math.PI * d / 1.2) : 0); (a, c) = (q, Pick(k)); break; }
                case 27: { var leg = strand * .53 + .2; var k = (long)(v / leg); var d = v - k * leg - (k % 2 == 0 ? g : strand - g) * .53; (a, c) = (Tail(d, .4), Pick(k)); break; }
                case 36:
                {
                    // Cada luz corre até o fim e fica; a seguinte tem um passo a menos para andar
                    var all = (int)Math.Round(strand * 8); var x = v / .075 % (all * (all + 1) / 2.0); var done = 0; while (done < all && x >= all - done) x -= all - done++;
                    var at = g * 8; a = at >= all - done ? 1 : Tail(x - at, 4); c = Pick(v / .075 / (all * (all + 1) / 2.0)); break;
                }
            }
            a = Math.Clamp(a, 0, 1) * Math.Clamp(s.Bright, 0, 10) / 10.0; o[i] = ((byte)(c.R * a), (byte)(c.G * a), (byte)(c.B * a));
        }
        return o;
    }
}
