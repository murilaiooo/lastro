using Lastro.Core;

namespace Lastro.Storage.Tests;

public sealed class RescueTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lastro-defeito-").FullName;
    private string Db => Path.Combine(_dir, "lastro.db"); private string Copies => Path.Combine(_dir, "backup");
    private readonly List<string> _log = [];
    public void Dispose() => Directory.Delete(_dir, true);
    private Store Open(out string? note) => Store.Open(Db, Copies, new(2026, 12, 28, 10, 0, 0), _log.Add, out note);
    private long Make(bool copy)
    {
        using var s = new Store(Db); long id = 0; s.Transaction(() => { id = s.AppId("jogo:x", "x.exe", "Jogo X", "game"); s.EnsureBoot(10, new(0, 0, 1_700_000_000_000)); });
        if (copy) s.Backup(Copies, new(2026, 12, 20, 9, 0, 0)); return id;
    }
    private void Spoil(string how, string? file = null)
    {
        file ??= Db; File.Delete(Db + "-wal"); File.Delete(Db + "-shm"); var b = File.ReadAllBytes(file);
        if (how == "lixo") { var r = new Random(7); for (var i = 0; i < b.Length; i += 97) b[i] = (byte)r.Next(256); } else if (how == "cortado") b = b[..(b.Length / 3)]; else b = [];
        File.WriteAllBytes(file, b);
    }

    [Theory, InlineData("lixo"), InlineData("cortado"), InlineData("vazio")]
    public void Defeito_volta_da_copia_e_guarda_o_arquivo_ruim(string how)
    {
        Directory.CreateDirectory(Copies); Make(false); File.Copy(Db, Path.Combine(Copies, "lastro-2026-12-20-090000.db")); Spoil(how);
        if (how == "cortado") Store.Suspect(Db); // cortado pode abrir e só falhar em uso
        using var s = Open(out var note);
        Assert.Contains("Voltei a cópia", note); Assert.True(s.AppId("jogo:x", "x.exe", "Jogo X", "game") > 0);
        Assert.True(File.Exists(Path.Combine(Assert.Single(Directory.GetDirectories(_dir, "historico-com-defeito-*")), "lastro.db")));
    }

    [Fact]
    public void Sem_copia_boa_comeca_outro()
    {
        Directory.CreateDirectory(Copies); Make(false); var copy = Path.Combine(Copies, "lastro-2026-12-20-090000.db"); File.Copy(Db, copy); Spoil("lixo", copy); Spoil("lixo");
        using var s = Open(out var note); Assert.Contains("Comecei outro", note); s.Transaction(() => Assert.Equal(1, s.EnsureBoot(1, new(0, 0, 1_700_000_000_000))));
    }

    [Fact]
    public void Suspeita_sem_defeito_nao_mexe_em_nada()
    {
        Make(false); Store.Suspect(Db); using var s = Open(out var note); Assert.Null(note); Assert.Empty(Directory.GetDirectories(_dir, "historico-*")); Assert.False(File.Exists(Db + ".defeito"));
    }

    [Fact]
    public void Primeira_vez_nao_e_defeito() { using var s = Open(out var note); Assert.Null(note); Assert.Empty(_log); }
}
