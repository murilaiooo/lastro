using System.IO.Compression;
using System.Numerics;

namespace Lastro.Core.Thermal;

/// <summary>Várias leituras de vários sensores no mesmo eixo de tempo. Imutável depois de gravado.</summary>
/// <param name="Cols">Uma coluna por sensor. Nas camadas de resumo, uma por sensor e campo (<see cref="Roll.Fields"/>).</param>
/// <param name="Why">Motivo de cada ausência. Nulo nas camadas de resumo.</param>
public sealed record Block(int Tier, int Revision, long[] T, long?[][] Cols, byte[][]? Why);

/// <summary>
/// Formato: "LT" versão modo | camada revisão n colunas | tempo | colunas | CRC32C. O modo diz se o miolo passou por Brotli.
/// Cada coluna escolhe sozinha o menor de quatro jeitos. Todos são exatos: o que sai é o que entrou.
/// </summary>
public static class BlockCodec
{
    public const byte Version = 1;
    public const int MaxRows = 20_000, MaxCols = 8192;

    public static byte[] Encode(Block b, bool brotli = true)
    {
        if (b.T.Length is 0 or > MaxRows || b.Cols.Length > MaxCols) throw new ArgumentException("Bloco fora do limite.");
        var p = new Packer();
        p.U((ulong)b.Tier).U((ulong)b.Revision).U((ulong)b.T.Length).U((ulong)b.Cols.Length).Byte((byte)(b.Why is null ? 0 : 1));
        Ints(p, b.T);
        for (var c = 0; c < b.Cols.Length; c++) Column(p, b.Cols[c], b.Why?[c]);
        var body = p.Span; byte mode = 0;
        if (brotli && body.Length > 256)
        {
            var small = new byte[BrotliEncoder.GetMaxCompressedLength(body.Length)];
            // Qualidade 5 e janela pequena: 1 ms por hora de dados. Só fica se valer 5 %
            if (BrotliEncoder.TryCompress(body, small, out var n, 5, 18) && n < body.Length * 95 / 100) { var q = new Packer().U((ulong)body.Length).Bytes(small.AsSpan(0, n)); body = q.ToArray(); mode = 1; }
        }
        var o = new Packer().Byte((byte)'L').Byte((byte)'T').Byte(Version).Byte(mode).Bytes(body);
        var crc = Crc(o.Span);
        Span<byte> tail = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(tail, crc);
        return o.Bytes(tail).ToArray();
    }

    public static uint Crc(ReadOnlySpan<byte> d)
    {
        var c = uint.MaxValue;
        while (d.Length >= 8) { c = BitOperations.Crc32C(c, System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(d)); d = d[8..]; }
        foreach (var x in d) c = BitOperations.Crc32C(c, x);
        return ~c;
    }

    /// <param name="want">Colunas que interessam. As outras voltam nulas e não são abertas.</param>
    public static Block Decode(ReadOnlySpan<byte> d, Func<int, bool>? want = null)
    {
        if (d.Length < 9 || d[0] != 'L' || d[1] != 'T') throw new InvalidDataException("Não é um bloco térmico.");
        if (d[2] != Version) throw new InvalidDataException($"Bloco da versão {d[2]}. Atualize o Lastro."); // nunca é apagado por isso
        if (Crc(d[..^4]) != System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(d[^4..])) throw new InvalidDataException("Bloco danificado.");
        var body = d[4..^4];
        if (d[3] == 1)
        {
            var h = new Unpacker(body);
            var len = h.Count(64 << 20);
            var big = new byte[len];
            if (!BrotliDecoder.TryDecompress(body[h.At..], big, out var n) || n != len) throw new InvalidDataException("Bloco danificado.");
            body = big;
        }
        else if (d[3] != 0) throw new InvalidDataException("Compactação desconhecida.");
        var u = new Unpacker(body);
        var (tier, rev, rows, cols, reasons) = (u.Count(9), u.Count(int.MaxValue), u.Count(MaxRows), u.Count(MaxCols), u.Byte() == 1);
        var t = new long[rows];
        Ints(ref u, t);
        var values = new long?[cols][]; var why = reasons ? new byte[cols][] : null;
        for (var c = 0; c < cols; c++)
        {
            var part = u.Block();
            if (want is not null && !want(c)) { values[c] = []; if (why is not null) why[c] = []; continue; }
            (values[c], var w) = Column(part, rows, reasons);
            if (why is not null) why[c] = w!;
        }
        if (!u.End) throw new InvalidDataException("Sobra no bloco.");
        return new(tier, rev, t, values, why);
    }

    // Uma coluna: quem existe, por que falta, e os valores que existem
    private static void Column(Packer into, long?[] v, byte[]? why)
    {
        var p = new Packer();
        int present = 0;
        foreach (var value in v) if (value.HasValue) present++;
        p.Byte((byte)(present == v.Length ? 0 : present == 0 ? 2 : 1));
        if (present > 0 && present < v.Length) Runs(p, v.Length, i => (byte)(v[i] is null ? 1 : 0));
        if (present < v.Length && why is not null)
        {
            var miss = new byte[v.Length - present];
            for (int i = 0, j = 0; i < v.Length; i++) if (!v[i].HasValue) miss[j++] = why[i];
            Runs(p, miss.Length, i => miss[i]);
        }
        if (present > 0)
        {
            Span<long> values = present <= 512 ? stackalloc long[present] : new long[present];
            int index = 0;
            foreach (var value in v) if (value is long x) values[index++] = x;
            Ints(p, values);
        }
        into.Block(p.Span);
    }

    private static (long?[], byte[]?) Column(ReadOnlySpan<byte> d, int rows, bool reasons)
    {
        var u = new Unpacker(d);
        var kind = u.Byte();
        if (kind > 2) throw new InvalidDataException("Coluna desconhecida.");
        var gone = new byte[rows];
        if (kind == 2) Array.Fill(gone, (byte)1); else if (kind == 1) Runs(ref u, gone);
        var missing = gone.Count(x => x != 0);
        byte[]? why = null;
        if (reasons) { why = new byte[rows]; if (missing > 0) { var m = new byte[missing]; Runs(ref u, m); for (int i = 0, k = 0; i < rows; i++) if (gone[i] != 0) why[i] = m[k++]; } }
        var v = new long?[rows];
        if (rows > missing) { var x = new long[rows - missing]; Ints(ref u, x); for (int i = 0, k = 0; i < rows; i++) if (gone[i] == 0) v[i] = x[k++]; }
        return (v, why);
    }

    private static void Runs(Packer p, int n, Func<int, byte> at)
    {
        for (int i = 0, j; i < n; i = j) { j = i + 1; while (j < n && at(j) == at(i)) j++; p.Byte(at(i)).U((ulong)(j - i)); }
    }
    private static void Runs(ref Unpacker u, byte[] into)
    {
        for (var i = 0; i < into.Length;) { var b = u.Byte(); var n = u.Count(into.Length - i); if (n == 0) throw new InvalidDataException("Repetição vazia."); into.AsSpan(i, n).Fill(b); i += n; }
    }

    // Inteiros: primeiro valor, divisor comum, e o resto no jeito que der menos bytes.
    // O divisor desfaz a escala: um sensor que anda de 0,125 em 0,125 °C vira passos de 1.
    public static void Ints(Packer p, ReadOnlySpan<long> v)
    {
        var n = v.Length;
        p.S(v[0]);
        if (n == 1) return;
        ulong g = 0; var min = v[0];
        var huge = false;
        for (var i = 1; i < n; i++) { var d = Math.Abs((decimal)v[i] - v[i - 1]); huge |= d > long.MaxValue; g = Gcd(g, (ulong)d); min = Math.Min(min, v[i]); }
        if (huge) g = 1; // a diferença dá a volta no inteiro: sem divisor, a conta fecha na volta
        p.U(g);
        if (g == 0) return; // constante
        Span<ulong> step = n <= 512 ? stackalloc ulong[n - 1] : new ulong[n - 1];
        Span<ulong> flat = n <= 512 ? stackalloc ulong[n] : new ulong[n];
        ulong maxStep = 0, maxFlat = 0;
        for (var i = 0; i < n; i++)
        {
            flat[i] = (ulong)(v[i] - min) / g; maxFlat = Math.Max(maxFlat, flat[i]);
            if (i == 0) continue;
            var s = unchecked(v[i] - v[i - 1]) / (long)g; step[i - 1] = (ulong)(s << 1 ^ s >> 63); maxStep = Math.Max(maxStep, step[i - 1]);
        }
        int wStep = Bits(maxStep), wFlat = Bits(maxFlat);
        long aVar = 0, aRun = 0;
        for (int i = 0, j; i < step.Length; i = j) { j = i + 1; while (j < step.Length && step[j] == step[i]) j++; aRun += Size(step[i]) + Size((ulong)(j - i)); aVar += (long)Size(step[i]) * (j - i); }
        long aStep = 1 + ((long)wStep * step.Length + 7) / 8, aFlat = 1 + Size((ulong)(v[0] - min) / g) + ((long)wFlat * n + 7) / 8;
        var best = Math.Min(Math.Min(aVar, aRun), Math.Min(aStep, aFlat));
        if (best == aRun) { p.Byte(1); for (int i = 0, j; i < step.Length; i = j) { j = i + 1; while (j < step.Length && step[j] == step[i]) j++; p.U(step[i]).U((ulong)(j - i)); } }
        else if (best == aVar) { p.Byte(0); foreach (var x in step) p.U(x); }
        else if (best == aStep) { p.Byte(2).Byte((byte)wStep); Pack(p, step, wStep); }
        else { p.Byte(3).U((ulong)(v[0] - min) / g).Byte((byte)wFlat); Pack(p, flat, wFlat); }
    }

    public static void Ints(ref Unpacker u, long[] v)
    {
        v[0] = u.S();
        if (v.Length == 1) return;
        var g = (long)u.U();
        if (g == 0) { Array.Fill(v, v[0]); return; }
        static long Zag(ulong x) => (long)(x >> 1) ^ -(long)(x & 1);
        unchecked
        {
            switch (u.Byte())
            {
                case 0: for (var i = 1; i < v.Length; i++) v[i] = v[i - 1] + Zag(u.U()) * g; break;
                case 1:
                    for (var i = 1; i < v.Length;)
                    {
                        var s = Zag(u.U()) * g; var n = u.Count(v.Length - i);
                        if (n == 0) throw new InvalidDataException("Repetição vazia.");
                        for (; n > 0; n--, i++) v[i] = v[i - 1] + s;
                    }
                    break;
                case 2: { var w = Width(u.Byte()); var r = new Bitter(u.Take((int)(((long)w * (v.Length - 1) + 7) / 8))); for (var i = 1; i < v.Length; i++) v[i] = v[i - 1] + Zag(r.Next(w)) * g; break; }
                case 3: { var min = v[0] - (long)u.U() * g; var w = Width(u.Byte()); var r = new Bitter(u.Take((int)(((long)w * v.Length + 7) / 8))); for (var i = 0; i < v.Length; i++) v[i] = min + (long)r.Next(w) * g; break; }
                default: throw new InvalidDataException("Codificação desconhecida.");
            }
        }
    }
    private static int Width(byte w) => w <= 64 ? w : throw new InvalidDataException("Largura inválida.");
    private static int Bits(ulong v) => 64 - BitOperations.LeadingZeroCount(v);
    private static int Size(ulong v) => Math.Max(1, (Bits(v) + 6) / 7);
    private static ulong Gcd(ulong a, ulong b) { while (b != 0) (a, b) = (b, a % b); return a; }

    private static void Pack(Packer p, ReadOnlySpan<ulong> v, int w)
    {
        UInt128 acc = 0; var n = 0;
        foreach (var x in v) { acc |= (UInt128)x << n; n += w; while (n >= 8) { p.Byte((byte)acc); acc >>= 8; n -= 8; } }
        if (n > 0) p.Byte((byte)acc);
    }
    private ref struct Bitter(ReadOnlySpan<byte> d)
    {
        private readonly ReadOnlySpan<byte> _d = d; private UInt128 _acc; private int _n, _at;
        public ulong Next(int w) { while (_n < w) { _acc |= (UInt128)_d[_at++] << _n; _n += 8; } var v = (ulong)(_acc & ((UInt128.One << w) - 1)); _acc >>= w; _n -= w; return v; }
    }
}

/// <summary>Resumo de um sensor num trecho: minuto, hora ou dia.</summary>
/// <param name="Mean">Média pesada pelo tempo coberto, arredondada à escala do sensor (0,001 °C).</param>
/// <param name="CovMs">Tempo com leitura válida. Cobertura menor que o trecho quer dizer lacuna.</param>
/// <param name="MinAt">Segundos desde o começo do trecho.</param>
public readonly record struct Roll(long Min, long Max, long Mean, long First, long Last, long CovMs, long Count, long Missing, long MinAt, long MaxAt)
{
    public const int Fields = 10;
    /// <summary>Campos perto do mínimo viram números pequenos.</summary>
    public long?[] Pack() => [Min, Max - Min, Mean - Min, First - Min, Last - Min, CovMs, Count, Missing, MinAt, MaxAt];
    public static Roll? Unpack(Func<int, long?> f) => f(0) is not { } m ? null : new(m, m + f(1)!.Value, m + f(2)!.Value, m + f(3)!.Value, m + f(4)!.Value, f(5)!.Value, f(6)!.Value, f(7)!.Value, f(8)!.Value, f(9)!.Value);

    public static Roll Join(Roll a, Roll b, long shiftS)
    {
        var cov = a.CovMs + b.CovMs;
        var mean = cov > 0 ? (long)Math.Round(((decimal)a.Mean * a.CovMs + (decimal)b.Mean * b.CovMs) / cov) : (a.Mean + b.Mean) / 2;
        return new(Math.Min(a.Min, b.Min), Math.Max(a.Max, b.Max), mean, a.First, b.Last, cov, a.Count + b.Count, a.Missing + b.Missing, b.Min < a.Min ? b.MinAt + shiftS : a.MinAt, b.Max > a.Max ? b.MaxAt + shiftS : a.MaxAt);
    }
}

/// <summary>Soma leituras de um trecho. Cada leitura vale pelo tempo desde a anterior; lacuna não ganha valor.</summary>
public sealed class RollSum
{
    private long _min, _max, _first, _last, _cov, _n, _miss, _minAt, _maxAt; private decimal _sum;
    public void Add(long atMs, long? v, long coversMs)
    {
        if (v is not { } x) { _miss++; return; }
        if (_n == 0) (_min, _max, _first, _minAt, _maxAt) = (x, x, x, atMs, atMs);
        if (x < _min) (_min, _minAt) = (x, atMs);
        if (x > _max) (_max, _maxAt) = (x, atMs);
        _last = x; _n++; _cov += coversMs; _sum += (decimal)x * coversMs;
    }
    public Roll? Close(long startMs) => _n == 0 ? null
        : new(_min, _max, _cov > 0 ? (long)Math.Round(_sum / _cov) : (_min + _max) / 2, _first, _last, _cov, _n, _miss, Math.Max(0, _minAt - startMs) / 1000, Math.Max(0, _maxAt - startMs) / 1000);
}

/// <summary>
/// Quadro térmico dentro da linha bruta: só a diferença para o quadro anterior, com as repetições juntas. Um quadro inteiro por minuto e depois de cada falha.
/// É o que deixa o bloco de uma hora esperar na memória sem arriscar nada.
/// </summary>
public sealed class FrameDelta
{
    private long[] _last = []; private int _since = -1;
    public void Reset() => _since = -1;

    public byte[] Encode(long?[] v, byte[] why)
    {
        var key = _since is < 0 or >= 11 || _last.Length != v.Length;
        if (key) { _last = new long[v.Length]; _since = 0; } else _since++;
        var p = new Packer().Byte((byte)(key ? 1 : 0));
        // Código: 0 = n iguais seguidos, 1 = ausente + motivo, resto = diferença + 1
        for (var i = 0; i < v.Length;)
        {
            if (v[i] is not { } x) { p.U(1).Byte(why[i]); i++; continue; }
            var d = x - _last[i]; _last[i] = x;
            if (d != 0) { p.U(((ulong)(d << 1 ^ d >> 63)) + 1); i++; continue; } // |d| ≥ 1 dá código ≥ 2
            var n = 1;
            while (i + n < v.Length && v[i + n] == _last[i + n]) n++;
            p.U(0).U((ulong)n); i += n;
        }
        return p.ToArray();
    }

    /// <returns>Falso quando falta o quadro inteiro de partida: o trecho fica ausente, não é adivinhado.</returns>
    public bool Decode(ReadOnlySpan<byte> d, int n, out long?[] v, out byte[] why)
    {
        v = new long?[n]; why = new byte[n];
        var u = new Unpacker(d);
        var key = u.Byte() == 1;
        if (key) { _last = new long[n]; _since = 0; } else if (_since < 0 || _last.Length != n) return false;
        for (var i = 0; i < n;)
        {
            var c = u.U();
            if (c == 0) { var k = u.Count(n - i); if (k == 0) throw new InvalidDataException("Repetição vazia."); for (; k > 0; k--, i++) v[i] = _last[i]; }
            else if (c == 1) { why[i] = u.Byte(); i++; }
            else { c--; v[i] = _last[i] += (long)(c >> 1) ^ -(long)(c & 1); i++; }
        }
        return true;
    }
}
