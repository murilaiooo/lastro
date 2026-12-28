using System.Globalization;

namespace Lastro.Core.Machine;

/// <param name="Icon">Onde o Windows guarda o desenho do programa: um arquivo, ou o endereço de um aplicativo da Microsoft Store.</param>
/// <param name="Size">Em bytes. Nulo quando o Windows não informa.</param>
/// <param name="Folder">Onde ele está, para medir quando o Windows não informa o tamanho.</param>
/// <param name="Uninstall">O comando que o próprio programa deixou no Windows para sair.</param>
/// <param name="Key">O lugar dele na lista do Windows, ou o nome completo do pacote da Microsoft Store.</param>
public sealed record InstalledProgram(string Name, string Publisher, string? Version, DateOnly? Date, bool Store, string? Icon, long? Size = null, string? Folder = null, string? Uninstall = null, string? Key = null);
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
                : c?.Available is not null ? new(p, Fresh.Unsure, null, Winget.Refused(c.Id, c.Name) ?? "Existe versão nova, mas não para este PC")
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

    /// <summary>Separa o arquivo do resto. O pacote do Windows Installer vira um pedido de desinstalar, mesmo quando o programa anotou o de alterar.</summary>
    /// <returns>Nulo quando não dá para saber com segurança o que abrir.</returns>
    public static (string File, string Args, bool Msi)? Remover(string? command)
    {
        var s = Environment.ExpandEnvironmentVariables(command?.Trim() ?? ""); if (s.Length == 0) return null;
        if (System.Text.RegularExpressions.Regex.Match(s, @"^""?([a-z]:\\windows\\(system32|syswow64)\\)?msiexec(\.exe)?""?\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Success)
            return System.Text.RegularExpressions.Regex.Match(s, @"\{[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } g ? ("msiexec.exe", $"/x {g.Value} /qb /norestart", true) : null;
        string file, args;
        if (s[0] == '"') { var end = s.IndexOf('"', 1); if (end < 0) return null; (file, args) = (s[1..end], s[(end + 1)..].Trim()); }
        else
        {
            // Sem aspas e com espaço no caminho: o arquivo acaba no primeiro .exe seguido de espaço
            var m = System.Text.RegularExpressions.Regex.Match(s, @"^(.+?\.(exe|cmd|bat))(\s+(.*))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (!m.Success) return null;
            (file, args) = (m.Groups[1].Value, m.Groups[4].Value.Trim());
        }
        if (file.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase)) return (Path.Combine(Environment.SystemDirectory, file), args, false);
        // Só arquivo deste PC, com o caminho inteiro
        return file.Length > 3 && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] == '\\' && !file.Contains("..") ? (file, args, false) : null;
    }
    /// <summary>Se o texto tem o formato exato de um nome completo de pacote.</summary>
    public static bool Package(string full) => System.Text.RegularExpressions.Regex.IsMatch(full, @"^[A-Za-z0-9.\-]{3,50}_\d{1,5}(\.\d{1,5}){3}_[a-z0-9]{3,7}_[A-Za-z0-9.\-~]{0,30}_[a-z0-9]{13}$");
    private static readonly string[] Keep = ["Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.WindowsAppRuntime", "Microsoft.VCLibs", "Microsoft.NET.", "Microsoft.UI.Xaml", "MicrosoftWindows."];
    /// <summary>Partes de que o Windows e os outros aplicativos precisam: a loja, a segurança e os componentes.</summary>
    public static bool Needed(string package) => Keep.Any(k => package.StartsWith(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>A pasta só é medida quando é mesmo de um programa só: nunca a raiz de um disco, uma pasta do sistema, ou uma que outro programa também usa.</summary>
    public static string? Measurable(InstalledProgram p, IEnumerable<InstalledProgram> all, IEnumerable<string> system)
    {
        static string Flat(string s) => s.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
        if (p.Folder is null || Flat(p.Folder) is not { Length: > 3 } f || !char.IsAsciiLetter(f[0]) || f[1] != ':' || f[2] != '\\' || f.Contains("..")) return null;
        bool Inside(string x, string of) => x.Equals(of, StringComparison.OrdinalIgnoreCase) || x.StartsWith(of + '\\', StringComparison.OrdinalIgnoreCase);
        if (system.Any(s => s.Length > 0 && Inside(Flat(s), f))) return null;
        return all.Any(o => !ReferenceEquals(o, p) && o.Folder is { } y && Flat(y).Length > 3 && Inside(Flat(y), f) && !o.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) ? null : f;
    }

    /// <summary>"Nome_1.2.3.0_x64__fabricante" tem a versão no meio.</summary>
    public static string? PackageVersion(string? full) => full?.Split('_') is { Length: >= 3 } p && Version.TryParse(p[1], out _) ? p[1] : null;
}
