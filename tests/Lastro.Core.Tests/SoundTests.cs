using Lastro.Core.Machine;

namespace Lastro.Core.Tests;

/// <summary>Música feita por conta, com a batida em hora conhecida, para conferir ritmo, atraso, volume e silêncio.</summary>
public class SoundTests
{
    private const int Rate = 48000;
    /// <summary>Bumbo a cada passo, com chimbal no contratempo e um acorde por baixo.</summary>
    private static float[] Song(double seconds, double step, double gain, bool drums = true)
    {
        var o = new float[(int)(seconds * Rate) * 2]; var dice = new Random(7);
        for (var i = 0; i < o.Length / 2; i++)
        {
            double t = i / (double)Rate, k = t % step, h = (t + step / 2) % step; var x = .08 * (Math.Sin(2 * Math.PI * 330 * t) + Math.Sin(2 * Math.PI * 440 * t) + Math.Sin(2 * Math.PI * 660 * t));
            if (drums) x += .7 * Math.Exp(-k * 14) * Math.Sin(2 * Math.PI * (52 * k + 4 * (1 - Math.Exp(-k * 30)))) + .12 * Math.Exp(-h * 60) * (dice.NextDouble() * 2 - 1);
            o[2 * i] = o[2 * i + 1] = (float)(x * gain);
        }
        return o;
    }
    private static (List<double> Beats, List<SoundFrame> Frames) Play(SoundSense s, float[] song)
    {
        var beats = new List<double>(); var all = new List<SoundFrame>(); var last = -1; const int Piece = 480 * 2;
        for (var i = 0; i + Piece <= song.Length; i += Piece) { s.Feed(song.AsSpan(i, Piece), 2, Rate); var f = s.Now(); all.Add(f); if (f.Beats.Length > 0 && f.Beats[0].No != last) { last = f.Beats[0].No; beats.Add((i + Piece) / 2.0 / Rate); } }
        return (beats, all);
    }
    [Theory, InlineData(.5, 1), InlineData(.5, .01), InlineData(.42, .1), InlineData(.7, 1)]
    public void Acha_cada_batida_na_hora_em_volume_alto_e_baixo(double step, double gain)
    {
        var (beats, _) = Play(new(), Song(12, step, gain)); var late = beats.Where(b => b > 2).Select(b => b % step).ToArray();
        Assert.InRange(late.Length, (int)(10 / step) - 1, (int)(10 / step) + 1); Assert.All(late, d => Assert.True(d < .045, $"{d * 1000:0} ms depois da batida"));
    }
    [Fact]
    public void Volume_alto_e_baixo_acendem_igual()
    {
        var (a, b) = (Play(new(), Song(10, .5, 1)).Frames, Play(new(), Song(10, .5, .01)).Frames);
        foreach (var (x, y) in a.Zip(b).Skip(300)) { Assert.True(Math.Abs(x.Bass - y.Bass) < .05); Assert.True(Math.Abs(x.Mid - y.Mid) < .05); Assert.True(Math.Abs(x.Drive - y.Drive) < .05); }
    }
    [Fact]
    public void Grave_medio_e_agudo_ficam_separados()
    {
        static SoundFrame Top(double hz) { var s = new SoundSense(); SoundFrame best = s.Now(); for (var i = 0; i < 400; i++) { var p = new float[960]; for (var k = 0; k < 480; k++) { var t = (i * 480 + k) / (double)Rate; p[2 * k] = p[2 * k + 1] = (float)(.5 * Math.Sin(2 * Math.PI * hz * t) * Math.Pow(Math.Sin(2 * Math.PI * t), 2)); } s.Feed(p, 2, Rate); var f = s.Now(); if (i > 200) best = best with { Bass = Math.Max(best.Bass, f.Bass), Mid = Math.Max(best.Mid, f.Mid), High = Math.Max(best.High, f.High) }; } return best; }
        var (low, mid, high) = (Top(60), Top(1000), Top(8000)); Assert.True(low.Bass > .6 && low.High < .3, $"{low}"); Assert.True(mid.Mid > .4 && mid.Bass < .4, $"{mid}"); Assert.True(high.High > .6 && high.Bass < .3, $"{high}");
    }
    [Fact]
    public void Silencio_e_nota_parada_nao_inventam_batida()
    {
        var s = new SoundSense(); s.Feed(new float[Rate * 2 * 3], 2, Rate); Assert.Empty(s.Now().Beats); Assert.Equal(0, s.Now().Here, 2);
        var (beats, _) = Play(new(), Song(12, .5, 1, false)); Assert.True(beats.Count(b => b > 1) == 0, string.Join(" ", beats));
        s = new(); Play(s, Song(5, .5, 1)); var n = s.Now().Beats[0].No; for (var i = 0; i < 60; i++) s.Idle(.1); Assert.Equal(n, s.Now().Beats[0].No); Assert.True(s.Now().Here < .02); // a pausa apaga devagar e não conta batida
        s.Feed([float.NaN, float.PositiveInfinity, 1e30f, -1e30f], 2, Rate); s.Feed(Song(1, .5, 1), 2, Rate); Assert.True(double.IsFinite(s.Now().Bass) && double.IsFinite(s.Now().Turn));
    }
    [Fact]
    public void Batidas_coladas_nao_viram_pisca_pisca()
    {
        var (beats, _) = Play(new(), Song(10, .12, 1)); Assert.All(beats.Zip(beats.Skip(1)), p => Assert.True(p.Second - p.First >= SoundSense.Rest - .011));
    }
    [Fact]
    public void Balada_passa_por_todos_troca_na_batida_e_nao_repete()
    {
        var s = new SoundSense(new Random(3)); var song = Song(150, .5, .3); var seen = new List<int>(); var last = 0;
        for (var i = 0; i + 960 <= song.Length; i += 960)
        {
            s.Feed(song.AsSpan(i, 960), 2, Rate); var f = s.Now(); if (f.Party.To.Effect == last) continue;
            if (last != 0) { Assert.Equal(last, f.Party.From.Effect); Assert.True(f.Beats[0].Age < .03, $"trocou {f.Beats[0].Age:0.00} s depois da batida"); }
            seen.Add(last = f.Party.To.Effect);
        }
        Assert.True(seen.Count is >= 12 and <= 30, $"{seen.Count} trocas"); Assert.Equal(PartyScene.All.Order(), seen.Take(5).Order()); Assert.Equal(PartyScene.All.Order(), seen.Skip(5).Take(5).Order());
    }
    public static TheoryData<int> Efeitos => [.. LedBoard.Effects.Where(e => LightArt.Sings(e.Id)).Select(e => e.Id)];
    [Theory, MemberData(nameof(Efeitos))]
    public void Efeito_bate_com_forca_escurece_entre_batidas_e_nao_da_tranco(int effect)
    {
        var s = new SoundSense(new Random(1)); var song = Song(14, .5, .3); var set = new LightSetup(effect, Rainbow: true); (byte R, byte G, byte B)[][]? was = null; int up = 0, down = 0; var mean = new List<double>();
        for (var i = 0; i + 1440 <= song.Length; i += 1440) // 15 ms, como nas luzes
        {
            s.Feed(song.AsSpan(i, 1440), 2, Rate); var f = LightArt.Frame(set, 0, LightArt.Home, 8, null, s.Now()); if (i < Rate * 2 * 4) { was = f; continue; }
            mean.Add(f.Average(x => x.Average(c => Math.Max(c.R, Math.Max(c.G, c.B))))); for (var k = 0; k < 3; k++) for (var j = 0; j < 8; j++) { var (a, b) = (was![k][j], f[k][j]); var d = Math.Max(b.R, Math.Max(b.G, b.B)) - Math.Max(a.R, Math.Max(a.G, a.B)); up = Math.Max(up, d); down = Math.Max(down, -d); } was = f;
        }
        var o = mean.Order().ToArray(); double low = o[o.Length / 10], high = o[o.Length * 95 / 100]; Console.WriteLine($"MEDIDA {effect}: {low:0} a {high:0}, sobe {up}, desce {down}"); Assert.True(high > 2 * low, $"contraste {low:0} a {high:0}"); Assert.True(high > 80, $"fraco: {high:0}"); Assert.True(up < 160, $"estalo de {up}"); Assert.True(down < 60, $"apaga de uma vez: {down}"); // sobe depressa, que é a batida, e desce macio
        // No suave, nenhuma luz clareia de repente
        var easy = new SoundSense(); was = null; var jump = 0; for (var i = 0; i + 1440 <= song.Length; i += 1440) { easy.Feed(song.AsSpan(i, 1440), 2, Rate); var f = LightArt.Frame(set with { Speed = 0 }, 0, LightArt.Home, 8, null, easy.Now()); if (was is not null && i > Rate * 2 * 4) for (var k = 0; k < 3; k++) jump = Math.Max(jump, (int)Math.Abs(f[k].Average(c => Math.Max(c.R, Math.Max(c.G, c.B))) - was[k].Average(c => Math.Max(c.R, Math.Max(c.G, c.B))))); was = f; }
        Console.WriteLine($"SUAVE {effect}: {jump}"); Assert.True(jump < 45, $"suave pisca: {jump}");
        var rest = new SoundSense(); for (var i = 0; i < 50; i++) rest.Idle(.1); var calm = LightArt.Frame(set, 0, LightArt.Home, 8, null, rest.Now()).SelectMany(x => x).Max(c => Math.Max(c.R, Math.Max(c.G, c.B))); Assert.InRange(calm, 5, 60);
    }
}
