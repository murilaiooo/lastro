using Microsoft.Data.Sqlite;

namespace Lastro.Storage;

/// <summary>
/// Histórico que não abre mais: disco com defeito, energia que caiu no meio, arquivo cortado. O arquivo ruim nunca é apagado: vai para uma pasta ao lado,
/// e o Lastro volta da cópia de segurança mais nova que passar na verificação. Sem cópia, começa vazio. O gravador parado seria pior: sem ele não há temperatura nem ventoinha comandada.
/// </summary>
public sealed partial class Store
{
    /// <summary>Anotação de que o defeito apareceu com o banco em uso. Ele pode abrir bem e só falhar mais adiante.</summary>
    private static string Mark(string path) => path + ".defeito";
    public static bool Broken(Exception e) => e is SqliteException { SqliteErrorCode: 11 or 26 };
    public static void Suspect(string path) { try { File.WriteAllText(Mark(path), ""); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// <param name="note">O que aconteceu, para a pessoa. Nulo quando abriu normalmente.</param>
    public static Store Open(string path, string backups, DateTime now, Action<string> log, out string? note)
    {
        note = null; var suspect = File.Exists(Mark(path)); var emptied = new FileInfo(path) is { Exists: true, Length: 0 } && Copies(backups).Any();
        if (!emptied && (!suspect || Whole(path)))
        {
            try { var s = new Store(path); if (suspect) File.Delete(Mark(path)); return s; }
            catch (SqliteException e) when (Broken(e)) { log("O histórico não abre: " + e.Message); }
        }
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!; var aside = System.IO.Path.Combine(folder, $"historico-com-defeito-{now:yyyy-MM-dd-HHmmss}");
        System.IO.Directory.CreateDirectory(aside);
        foreach (var end in new[] { "", "-wal", "-shm" }) if (File.Exists(path + end)) File.Move(path + end, System.IO.Path.Combine(aside, System.IO.Path.GetFileName(path) + end), true);
        File.Delete(Mark(path));
        foreach (var copy in Copies(backups))
        {
            if (!Whole(copy)) { log("Cópia que também não passou na verificação: " + System.IO.Path.GetFileName(copy)); continue; }
            try
            {
                File.Copy(copy, path + ".volta", true); File.Move(path + ".volta", path, true);
                var key = System.IO.Path.Combine(folder, "chave.bin"); var kept = System.IO.Path.Combine(backups, "chave.bin");
                if (new FileInfo(key) is not { Exists: true, Length: 32 } && File.Exists(kept)) File.Copy(kept, key, true);
                var s = new Store(path); note = $"O histórico estava com defeito. Voltei a cópia de {File.GetLastWriteTime(copy):dd/MM/yyyy}, e o arquivo com defeito ficou guardado";
                log($"{note} em {aside}"); return s;
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException) { log("A cópia não serviu: " + e.Message); foreach (var end in new[] { "", "-wal", "-shm", ".volta" }) File.Delete(path + end); }
        }
        note = "O histórico estava com defeito e não havia cópia boa. Comecei outro, e o arquivo com defeito ficou guardado"; log($"{note} em {aside}");
        return new Store(path);
    }

    private static IEnumerable<string> Copies(string backups)
    {
        try { return System.IO.Directory.Exists(backups) ? System.IO.Directory.GetFiles(backups, "lastro-????-??-??-??????.db").OrderDescending(StringComparer.Ordinal) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
    private static bool Whole(string file)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); c.Open();
            using var q = c.CreateCommand(); q.CommandTimeout = 0; q.CommandText = "PRAGMA quick_check"; return q.ExecuteScalar() is "ok";
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { return false; }
    }
}
