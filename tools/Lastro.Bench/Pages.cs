using System.Buffers.Binary;
using System.Text;

namespace Lastro.Bench;

/// <summary>Conta as páginas que cada commit põe no WAL e diz de que tabela elas são.</summary>
public sealed class WalMeter(string db)
{
    private uint _salt; private long _read; private bool _open;
    public Dictionary<uint, long> Frames { get; } = [];
    public long Total { get; private set; }
    public List<uint> Last { get; } = [];

    /// <returns>Páginas gravadas desde a última leitura.</returns>
    public int Read()
    {
        using var f = new FileStream(db + "-wal", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> h = stackalloc byte[32];
        if (f.Read(h) < 32) return 0;
        var salt = BinaryPrimitives.ReadUInt32BigEndian(h[16..]);
        if (!_open || salt != _salt) (_salt, _read, _open) = (salt, 32, true);
        var n = 0; Last.Clear();
        Span<byte> fh = stackalloc byte[24];
        while (true)
        {
            f.Position = _read;
            if (f.Read(fh) < 24 || BinaryPrimitives.ReadUInt32BigEndian(fh[8..]) != _salt) return n;
            var page = BinaryPrimitives.ReadUInt32BigEndian(fh);
            Frames[page] = Frames.GetValueOrDefault(page) + 1;
            Total++; n++; Last.Add(page);
            _read += 24 + 4096;
        }
    }

    /// <summary>De que tabela é cada página, lendo as árvores do arquivo já consolidado.</summary>
    public static Dictionary<uint, string> Owners(string db)
    {
        var d = File.ReadAllBytes(db);
        var o = new Dictionary<uint, string>();
        ReadOnlySpan<byte> P(uint n) => d.AsSpan((int)((n - 1) * 4096), 4096);
        static ushort U16(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt16BigEndian(s);
        static uint U32(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt32BigEndian(s);
        void Walk(uint n, string name)
        {
            if (n == 0 || n * 4096L > d.Length || !o.TryAdd(n, name)) return;
            var p = P(n); var h = n == 1 ? 100 : 0;
            if (p[h] is not (2 or 5)) return;
            for (var i = 0; i < U16(p[(h + 3)..]); i++) Walk(U32(P(n)[U16(P(n)[(h + 12 + i * 2)..])..]), name);
            Walk(U32(P(n)[(h + 8)..]), name);
        }
        Walk(1, "sqlite_master");
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT name,rootpage FROM sqlite_master WHERE rootpage>0";
        using var r = q.ExecuteReader();
        while (r.Read()) Walk((uint)r.GetInt64(1), r.GetString(0));
        return o;
    }
}
