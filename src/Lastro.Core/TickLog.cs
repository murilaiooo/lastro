using System.Buffers;

namespace Lastro.Core;

/// <summary>Escreve inteiros de tamanho variável. Número pequeno ocupa um byte.</summary>
public sealed class Packer
{
    private readonly ArrayBufferWriter<byte> _b = new(512);
    public int Length => _b.WrittenCount;
    public ReadOnlySpan<byte> Span => _b.WrittenSpan;
    public byte[] ToArray() => _b.WrittenSpan.ToArray();
    public void Clear() => _b.ResetWrittenCount();
    public Packer Byte(byte v) { _b.GetSpan(1)[0] = v; _b.Advance(1); return this; }
    public Packer Bytes(ReadOnlySpan<byte> v) { _b.Write(v); return this; }
    public Packer U(ulong v)
    {
        var s = _b.GetSpan(10); var n = 0;
        while (v >= 0x80) { s[n++] = (byte)(v | 0x80); v >>= 7; }
        s[n++] = (byte)v; _b.Advance(n);
        return this;
    }
    public Packer S(long v) => U((ulong)(v << 1 ^ v >> 63));
    /// <summary>Nulo é 0. Os outros andam uma casa.</summary>
    public Packer N(long? v) => v is { } x ? U((ulong)(x << 1 ^ x >> 63) + 1) : U(0);
    public Packer Block(ReadOnlySpan<byte> v) => U((ulong)v.Length).Bytes(v);
}

/// <summary>Lê o que <see cref="Packer"/> escreveu. Dado cortado ou sem sentido lança <see cref="InvalidDataException"/>, nunca lê fora.</summary>
public ref struct Unpacker(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _d = data;
    public int At { get; private set; }
    public readonly bool End => At >= _d.Length;
    public byte Byte() => At < _d.Length ? _d[At++] : throw new InvalidDataException("Bloco cortado.");
    public ulong U()
    {
        ulong v = 0;
        for (var shift = 0; shift < 70; shift += 7)
        {
            var b = Byte();
            if (shift == 63 && b > 1) break;
            v |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return v;
        }
        throw new InvalidDataException("Número longo demais.");
    }
    public long S() { var u = U(); return (long)(u >> 1) ^ -(long)(u & 1); }
    public long? N() { var u = U(); if (u == 0) return null; u--; return (long)(u >> 1) ^ -(long)(u & 1); }
    public int Count(int max) { var n = U(); return n <= (ulong)max ? (int)n : throw new InvalidDataException("Contagem fora do limite."); }
    public ReadOnlySpan<byte> Take(int n)
    {
        if (n < 0 || n > _d.Length - At) throw new InvalidDataException("Bloco cortado.");
        var s = _d.Slice(At, n); At += n;
        return s;
    }
    public ReadOnlySpan<byte> Block() => Take(Count(_d.Length));
}

/// <summary>Detalhe de um instante que viaja na própria linha `raw`. <c>T</c> é a chave do tempo do PC.</summary>
public abstract record Tick(long T);
public sealed record AppUse(long AppId, long CpuMs, long? GpuMs, long ReadKib, long WriteKib);
public sealed record AppTicks(long T, IReadOnlyList<AppUse> Apps) : Tick(T);
public sealed record AppOpen(long AppId, long OpenMs, long RamMib);
public sealed record MemTicks(long T, IReadOnlyList<AppOpen> Apps) : Tick(T);
public sealed record DiskUse(long ComponentId, long ReadB, long WriteB, long Idle100ns, long? C);
public sealed record DiskTicks(long T, IReadOnlyList<DiskUse> Disks) : Tick(T);
public sealed record AppBytes(long AppId, long RxB, long TxB);
/// <param name="V">cov, lost, rx, tx, un_rx, un_tx, vpn_rx, vpn_tx.</param>
public sealed record NetTick(long T, long[] V, IReadOnlyList<AppBytes> Apps) : Tick(T);
public sealed record SelfTick(long T, long CpuUs, long PrivKib, long WrittenKib, long LateMs, long CommitUs) : Tick(T);
/// <summary>Quadro térmico de um grupo de sensores. O corpo é de <see cref="Thermal.FrameDelta"/>.</summary>
public sealed record ThermalTick(long T, int Revision, byte[] Body) : Tick(T);

/// <summary>
/// Formato da coluna `raw.detail`: um byte de versão e registros [tipo][tamanho][corpo]. Tipo desconhecido é pulado, versão desconhecida é recusada.
/// Cinco tabelas de 10 s custavam de 3 a 12 páginas por volta; na mesma linha, o commit grava a página que já ia gravar.
/// </summary>
public static class TickLog
{
    public const byte Version = 1;
    private const int MaxItems = 4096;

    public static byte[] Encode(long rowT, IEnumerable<Tick> ticks)
    {
        var all = new Packer().Byte(Version);
        var p = new Packer();
        foreach (var k in ticks)
        {
            p.Clear();
            p.S(k.T - rowT);
            byte kind;
            switch (k)
            {
                case AppTicks a: kind = 1; p.U((ulong)a.Apps.Count); foreach (var x in a.Apps) p.S(x.AppId).S(x.CpuMs).N(x.GpuMs).S(x.ReadKib).S(x.WriteKib); break;
                case MemTicks m: kind = 2; p.U((ulong)m.Apps.Count); foreach (var x in m.Apps) p.S(x.AppId).S(x.OpenMs).S(x.RamMib); break;
                case DiskTicks d: kind = 3; p.U((ulong)d.Disks.Count); foreach (var x in d.Disks) p.S(x.ComponentId).S(x.ReadB).S(x.WriteB).S(x.Idle100ns).N(x.C); break;
                case NetTick n: kind = 4; for (var i = 0; i < 8; i++) p.S(n.V[i]); p.U((ulong)n.Apps.Count); foreach (var x in n.Apps) p.S(x.AppId).S(x.RxB).S(x.TxB); break;
                case SelfTick s: kind = 5; p.S(s.CpuUs).S(s.PrivKib).S(s.WrittenKib).S(s.LateMs).S(s.CommitUs); break;
                case ThermalTick f: kind = 6; p.U((ulong)f.Revision).Block(f.Body); break;
                default: throw new ArgumentException("Tipo de detalhe desconhecido.");
            }
            all.Byte(kind).Block(p.Span);
        }
        return all.ToArray();
    }

    /// <param name="want">Tipos que interessam. Os outros nem são abertos.</param>
    public static void Decode(long rowT, ReadOnlySpan<byte> data, Action<Tick> each, TickKinds want = TickKinds.All)
    {
        if (data.Length == 0) return;
        var u = new Unpacker(data);
        if (u.Byte() != Version) throw new InvalidDataException("Detalhe de uma versão mais nova.");
        while (!u.End)
        {
            var kind = u.Byte();
            var body = u.Block();
            if (kind is 0 or > 6 || ((int)want & 1 << kind) == 0) continue;
            each(One(rowT, kind, body));
        }
    }

    private static Tick One(long rowT, byte kind, ReadOnlySpan<byte> body)
    {
        var u = new Unpacker(body);
        var t = rowT + u.S();
        switch (kind)
        {
            case 1: { var l = new AppUse[u.Count(MaxItems)]; for (var i = 0; i < l.Length; i++) l[i] = new(u.S(), u.S(), u.N(), u.S(), u.S()); return new AppTicks(t, l); }
            case 2: { var l = new AppOpen[u.Count(MaxItems)]; for (var i = 0; i < l.Length; i++) l[i] = new(u.S(), u.S(), u.S()); return new MemTicks(t, l); }
            case 3: { var l = new DiskUse[u.Count(MaxItems)]; for (var i = 0; i < l.Length; i++) l[i] = new(u.S(), u.S(), u.S(), u.S(), u.N()); return new DiskTicks(t, l); }
            case 4: { var v = new long[8]; for (var i = 0; i < 8; i++) v[i] = u.S(); var l = new AppBytes[u.Count(MaxItems)]; for (var i = 0; i < l.Length; i++) l[i] = new(u.S(), u.S(), u.S()); return new NetTick(t, v, l); }
            case 5: return new SelfTick(t, u.S(), u.S(), u.S(), u.S(), u.S());
            default: return new ThermalTick(t, u.Count(int.MaxValue), u.Block().ToArray());
        }
    }
}

[Flags]
public enum TickKinds { Apps = 1 << 1, Memory = 1 << 2, Disks = 1 << 3, Net = 1 << 4, Self = 1 << 5, Thermal = 1 << 6, All = 0x7E }
