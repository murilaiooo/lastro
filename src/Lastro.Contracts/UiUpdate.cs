using System.Security.Cryptography;
using System.Text;

namespace Lastro.Contracts;

/// <summary>
/// Atualização só das telas, numa pasta da própria pessoa. A janela roda com a conta normal, então trocar os arquivos dela não dá permissão nova a ninguém
/// e dispensa o administrador. Gravador e componente de sensores ficam de fora: eles continuam em Arquivos de Programas, e só o instalador os troca.
/// </summary>
public static class UiUpdate
{
    public const string List = "TELAS.sha256", Trying = "tentando", Exe = "Lastro.exe";
    public static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lastro", "telas");

    /// <summary>A versão mais nova que serve: da mesma família da instalada (2.1.x com 2.1.x), inteira, e que não falhou ao abrir antes.</summary>
    public static string? Pick(string home, Version installed)
    {
        try
        {
            if (!Directory.Exists(home)) return null;
            return Directory.GetDirectories(home).Select(d => (Folder: d, V: Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
                .Where(x => x.V is { } v && v.Major == installed.Major && v.Minor == installed.Minor && v.Build > installed.Build)
                .OrderByDescending(x => x.V).Select(x => x.Folder).FirstOrDefault(d => !File.Exists(Path.Combine(d, Trying)) && Whole(d));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Todos os arquivos da lista, com o conteúdo da lista, e nenhum programa a mais. Pega cópia pela metade e arquivo estragado; não é assinatura.</summary>
    public static bool Whole(string folder)
    {
        try
        {
            var list = Path.Combine(folder, List);
            if (!File.Exists(list)) return false;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(list))
            {
                if (line.Length == 0) continue;
                if (line.Length < 67 || line[64..66] != "  ") return false;
                var name = line[66..];
                if (name.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(name)) return false;
                using var f = File.OpenRead(Path.Combine(folder, name));
                if (!Convert.ToHexString(SHA256.HashData(f)).Equals(line[..64], StringComparison.OrdinalIgnoreCase)) return false;
                known.Add(name.Replace('/', '\\'));
            }
            return known.Contains(Exe) && Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('/', '\\'))
                .All(f => known.Contains(f) || f is List or Trying);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Begin(string folder) { try { File.WriteAllText(Path.Combine(folder, Trying), "", Encoding.ASCII); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    /// <summary>A janela abriu e ficou de pé. Sem isto, a próxima abertura volta para a versão instalada.</summary>
    public static void Worked(string folder) { try { File.Delete(Path.Combine(folder, Trying)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
