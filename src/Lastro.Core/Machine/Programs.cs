using System.Globalization;

namespace Lastro.Core.Machine;

/// <param name="Icon">Onde o Windows guarda o desenho do programa: um arquivo, ou o endereço de um aplicativo da Microsoft Store.</param>
public sealed record InstalledProgram(string Name, string Publisher, string? Version, DateOnly? Date, bool Store, string? Icon);
/// <param name="Available">Versão mais nova que a lista do winget mostra. Nulo quando ele não mostra nenhuma.</param>
public sealed record CatalogProgram(string Name, string Id, string? Installed, string? Available);
public enum Fresh { Unasked, New, Current, Store, Outside, Unsure, Ignored, Self }
/// <param name="Update">O que o winget sabe instalar. Nulo quando não há o que fazer por aqui.</param>
public sealed record ProgramRow(InstalledProgram Program, Fresh State, ProgramUpdate? Update, string? Why = null);

/// <summary>Junta a lista do Windows com o que o winget respondeu. "Em dia" só quando o winget conhece o programa e não tem nada mais novo.</summary>
public static class Programs
{
    /// <param name="catalog">Nulo quando ainda não se procurou, ou quando a resposta não deu para ler.</param>
    public static IReadOnlyList<ProgramRow> Merge(IEnumerable<InstalledProgram> installed, IReadOnlyList<ProgramUpdate>? updates, IReadOnlyList<CatalogProgram>? catalog, IReadOnlyCollection<string> ignored, bool asked)
    {
        var rows = new List<ProgramRow>(); var left = (updates ?? []).ToList(); var known = (catalog ?? []).ToList();
        // O Windows guarda o mesmo programa em mais de um lugar
        var all = installed.Where(p => p.Name.Trim().Length > 0).DistinctBy(p => (p.Name.Trim().ToUpperInvariant(), p.Version)).ToList();
        // Quem bate também na versão escolhe primeiro, para dois programas de mesmo nome não trocarem de lugar
        var ups = new Dictionary<InstalledProgram, ProgramUpdate>(ReferenceEqualityComparer.Instance); var cats = new Dictionary<InstalledProgram, CatalogProgram>(ReferenceEqualityComparer.Instance);
        foreach (var exact in new[] { true, false })
            foreach (var p in all)
            {
                bool Same(string name, string? version) => p.Name.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) && (!exact || version == p.Version);
                if (!ups.ContainsKey(p) && left.FindIndex(u => Same(u.Name, u.Installed)) is >= 0 and var i) { ups[p] = left[i]; left.RemoveAt(i); }
                if (!cats.ContainsKey(p) && known.FindIndex(c => Same(c.Name, c.Installed)) is >= 0 and var k) { cats[p] = known[k]; known.RemoveAt(k); }
            }
        foreach (var p in all)
        {
            var c = cats.GetValueOrDefault(p);
            rows.Add(p.Name.Equals("Lastro", StringComparison.OrdinalIgnoreCase) ? new(p, Fresh.Self, null)
                : ups.TryGetValue(p, out var u) ? new(p, ignored.Contains(u.Id) ? Fresh.Ignored : Fresh.New, u)
                : !asked ? new(p, Fresh.Unasked, null)
                : c?.Available is not null ? new(p, Fresh.Unsure, null, Winget.Refused(c.Id, c.Name) ?? "O winget vê uma versão nova, mas não oferece para este PC")
                : c is not null ? new(p, Fresh.Current, null)
                : p.Store ? new(p, Fresh.Store, null)
                : catalog is null ? new(p, Fresh.Unsure, null)
                : new(p, Fresh.Outside, null));
        }
        // O que o winget achou e a lista do Windows não mostra continua aparecendo
        foreach (var u in left) rows.Add(new(new(u.Name, "", u.Installed, null, false, null), ignored.Contains(u.Id) ? Fresh.Ignored : Fresh.New, u));
        return rows;
    }

    private static readonly string[] Parts = ["Microsoft Visual C++", "Microsoft .NET", "Microsoft ASP.NET", "Microsoft Windows Desktop Runtime", "Microsoft Edge WebView2", "Windows SDK", "Vulkan Run Time", "Microsoft Update Health", "Windows Software Development Kit"];
    /// <summary>Componentes que outros programas instalam. Ninguém abre, então ficam recolhidos quando não pedem nada.</summary>
    public static bool Component(string name) => Parts.Any(x => name.StartsWith(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>A data do registro vem como 20261227. Alguns instaladores escrevem do jeito deles: aí não há data.</summary>
    public static DateOnly? Day(string? s, DateOnly today) => DateOnly.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year > 1995 && d <= today ? d : null;

    /// <summary>O registro guarda "arquivo,número" e às vezes aspas. Caminho de rede fica de fora: abrir a tela não pode sair do PC.</summary>
    public static string? IconFile(string? s)
    {
        s = s?.Trim() ?? ""; if (s.LastIndexOf(',') is > 2 and var i && int.TryParse(s[(i + 1)..], out _)) s = s[..i];
        s = Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));
        return s.Length > 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] == '\\' ? s : null;
    }

    /// <summary>"Nome_1.2.3.0_x64__fabricante" tem a versão no meio.</summary>
    public static string? PackageVersion(string? full) => full?.Split('_') is { Length: >= 3 } p && Version.TryParse(p[1], out _) ? p[1] : null;
}
