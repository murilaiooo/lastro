using System.Buffers.Binary;
using System.Text;

namespace Lastro.Core.Machine;

public sealed record MemoryStick(string Slot, int SizeMb, string Kind, string Maker, string Part, int? RatedMts, int? RunningMts, double? Volts);
/// <param name="L1Kb">Soma de todos os núcleos, como o próprio PC informa.</param>
public sealed record Board(string? Maker, string? Model, string? BiosMaker, string? BiosVersion, string? BiosDate, string? Socket, int? Cores, int? Threads, int? L1Kb, int? L2Kb, int? L3Kb, int Slots, long? MaxMemoryMb, IReadOnlyList<MemoryStick> Memory);

/// <summary>
/// Ficha que a BIOS entrega ao Windows (tabela SMBIOS, DSP0134). Só interpreta bytes.
/// Números de série existem na tabela e ficam de fora de propósito.
/// </summary>
public static class Smbios
{
    /// <param name="raw">Como o Windows devolve: 8 bytes de cabeçalho e depois as estruturas.</param>
    public static Board? Read(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 12) return null;
        var size = BinaryPrimitives.ReadInt32LittleEndian(raw[4..]);
        if (size <= 0 || size > raw.Length - 8) return null;
        var t = raw.Slice(8, size);
        string? maker = null, model = null, bm = null, bv = null, bd = null, socket = null; int? cores = null, threads = null; long? max = null; var slots = 0;
        var cache = new int?[4]; var sticks = new List<MemoryStick>();
        while (t.Length >= 4)
        {
            int type = t[0], len = t[1];
            if (len < 4 || len > t.Length) break;
            var s = t[..len]; var end = len;
            while (end + 1 < t.Length && (t[end] != 0 || t[end + 1] != 0)) end++;
            var texts = Texts(t[len..Math.Min(t.Length, end + 1)]);
            string? S(ReadOnlySpan<byte> b, int at) => at < b.Length && b[at] is > 0 and var i && i <= texts.Count ? Clean(texts[i - 1]) : null;
            static int W(ReadOnlySpan<byte> b, int at) => at + 2 <= b.Length ? BinaryPrimitives.ReadUInt16LittleEndian(b[at..]) : 0;
            static uint D(ReadOnlySpan<byte> b, int at) => at + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[at..]) : 0;
            switch (type)
            {
                case 0: (bm, bv, bd) = (S(s, 4), S(s, 5), S(s, 8)); break;
                case 2 when model is null: (maker, model) = (S(s, 4), S(s, 5)); break;
                case 4 when cores is null:
                    socket = S(s, 4);
                    int c = len > 0x23 ? s[0x23] : 0, h = len > 0x25 ? s[0x25] : 0;
                    if (c == 255) c = W(s, 0x2A); if (h == 255) h = W(s, 0x2E);
                    (cores, threads) = (c > 0 ? c : null, h > 0 ? h : null); break;
                case 7:
                    var level = (W(s, 5) & 7) + 1; var inst = W(s, 9);
                    long kb = inst == 0xFFFF && len >= 0x1B ? Kb(D(s, 0x17), 31) : Kb((uint)inst, 15);
                    if (level is >= 1 and <= 3 && kb is > 0 and < int.MaxValue) cache[level] = (cache[level] ?? 0) + (int)kb;
                    break;
                case 16 when len >= 0xF && s[5] == 3:
                    slots += W(s, 0xD);
                    var m = D(s, 7); max = m == 0x80000000 && len >= 0x17 ? (long)(BinaryPrimitives.ReadUInt64LittleEndian(s[0xF..]) >> 20) : m >> 10; break;
                case 17:
                    var w = W(s, 0xC);
                    if (w is 0 or 0xFFFF) break; // vazio ou desconhecido
                    var mb = w == 0x7FFF ? (int)(D(s, 0x1C) & 0x7FFFFFFF) : (w & 0x8000) != 0 ? (w & 0x7FFF) / 1024 : w;
                    int rated = W(s, 0x15), run = W(s, 0x20), mv = W(s, 0x26);
                    sticks.Add(new(S(s, 0x10) ?? "Encaixe", mb, len > 0x12 ? s[0x12] switch { 0x18 => "DDR3", 0x1A => "DDR4", 0x22 => "DDR5", 0x1E => "LPDDR4", 0x23 => "LPDDR5", _ => "" } : "", S(s, 0x17) ?? "", S(s, 0x1A) ?? "",
                        rated is > 0 and < 0xFFFF ? rated : null, run is > 0 and < 0xFFFF ? run : null, mv > 0 ? mv / 1000.0 : null)); break;
                case 127: t = default; continue;
            }
            if (end + 2 >= t.Length) break;
            t = t[(end + 2)..];
        }
        return new(maker, model, bm, bv, bd, socket, cores, threads, cache[1], cache[2], cache[3], slots, max, sticks);
    }
    private static long Kb(uint v, int bit) => (v >> bit & 1) != 0 ? (v & ((1u << bit) - 1)) * 64L : v;
    private static List<string> Texts(ReadOnlySpan<byte> b)
    {
        var l = new List<string>();
        while (b.Length > 0 && b[0] != 0) { var n = b.IndexOf((byte)0); if (n < 0) n = b.Length; l.Add(Encoding.Latin1.GetString(b[..n])); b = n < b.Length ? b[(n + 1)..] : default; }
        return l;
    }
    /// <summary>Fabricante de placa deixa texto de fábrica no lugar do que não preencheu.</summary>
    private static string? Clean(string s) => s.Trim() is { Length: > 0 } x && !x.Contains("O.E.M", StringComparison.OrdinalIgnoreCase) && !x.Equals("Default string", StringComparison.OrdinalIgnoreCase) && !x.Equals("Unknown", StringComparison.OrdinalIgnoreCase) && !x.Equals("Not Specified", StringComparison.OrdinalIgnoreCase) ? x : null;
}
