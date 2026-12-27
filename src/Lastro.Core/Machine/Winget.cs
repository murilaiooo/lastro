using System.Text.RegularExpressions;

namespace Lastro.Core.Machine;

/// <param name="Installed">Nulo quando o winget não reconhece a versão instalada.</param>
public sealed record ProgramUpdate(string Name, string Id, string? Installed, string Available);
/// <param name="Unread">Linhas que não deu para entender com segurança. Não somem: viram uma frase na tela.</param>
public sealed record UpdateList(IReadOnlyList<ProgramUpdate> Items, int Unread);

/// <summary>Lê a tabela do winget, o instalador de programas do Windows. O cabeçalho muda de idioma, então vale a posição das colunas.</summary>
public static partial class Winget
{
    /// <returns>Nulo quando a saída não tem o formato esperado. Lista vazia só com a tabela ou o código certos.</returns>
    public static UpdateList? Read(string text)
    {
        var items = new List<ProgramUpdate>(); var unread = 0;
        // Com uma fonte só, o winget tira a última coluna
        if (!Table(text, 4, 5, c =>
        {
            if (c is null || !Id().IsMatch(c[1]) || c[3].Length == 0 || c[3].Contains('…') || c.Length == 5 && c[4] != "winget") unread++;
            else items.Add(new(c[0].TrimEnd('…'), c[1], Known(c[2]), c[3]));
        })) return null;
        return new([.. items.DistinctBy(x => x.Id)], unread);
    }

    /// <summary>Lê "winget list" de uma fonte só: o que está instalado e o catálogo conhece. A coluna da versão nova só existe quando há alguma.</summary>
    public static IReadOnlyList<CatalogProgram>? ReadCatalog(string text)
    {
        var items = new List<CatalogProgram>();
        return Table(text, 3, 4, c => { if (c is not null && c[1].Length > 0 && !c[1].Contains('…')) items.Add(new(c[0].TrimEnd('…'), c[1], Known(c[2]), c.Length > 3 && c[3].Length > 0 ? c[3] : null)); }) ? items : null;
    }
    private static string? Known(string v) => v.Any(char.IsAsciiDigit) ? v : null;

    /// <summary>Entrega cada linha em colunas. Nulo é a linha que não respeita as colunas do cabeçalho.</summary>
    private static bool Table(string text, int least, int most, Action<string[]?> row)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r') is var x && x.LastIndexOf('\r') is >= 0 and var i ? x[(i + 1)..] : x).ToArray(); var found = false;
        for (var i = 1; i < lines.Length; i++)
        {
            if (!Dashes().IsMatch(lines[i].Trim())) continue;
            var at = Word().Matches(lines[i - 1]).Select(m => m.Index).ToArray(); if (at.Length < least || at.Length > most) continue;
            // Na lista de atualizações, linha curta é a frase do fim. Na de instalados, a última coluna pode estar vazia
            var (last, need) = (at.Length - 1, least == 3 ? at[2] : at[^1]); found = true;
            for (i++; i < lines.Length && lines[i].Length > need; i++)
            {
                var l = lines[i];
                row(Enumerable.Range(1, last).Any(k => l.Length > at[k] && l[at[k] - 1] != ' ') ? null : [.. Enumerable.Range(0, last + 1).Select(k => l.Length <= at[k] ? "" : l[at[k]..(k < last ? Math.Min(at[k + 1], l.Length) : l.Length)].Trim())]);
            }
        }
        return found;
    }

    /// <summary>Quanto já baixou, de 0 a 100, numa linha como "███▒ 12.5 MB / 80.0 MB". Nulo quando a linha não diz isso.</summary>
    public static int? Downloaded(string line)
    {
        if (Bytes().Match(line) is not { Success: true } m) return null;
        static double N(string v, string u) => double.Parse(v.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) * (u switch { "KB" => 1024, "MB" => 1 << 20, "GB" => 1 << 30, _ => 1 });
        var (have, all) = (N(m.Groups[1].Value, m.Groups[2].Value), N(m.Groups[3].Value, m.Groups[4].Value));
        return all > 0 && have <= all ? (int)(have * 100 / all) : null;
    }

    public static bool ValidId(string id) => Id().IsMatch(id);

    /// <summary>O que o Lastro nunca instala, e o motivo. Firmware errado inutiliza a peça e não tem volta.</summary>
    public static string? Refused(string id, string name)
    {
        var s = id + " " + name;
        if (Firmware().IsMatch(s)) return "O Lastro não instala BIOS nem firmware. Use a página do fabricante";
        if (Miracle().IsMatch(s)) return "Programas que prometem atualizar todos os drivers ficam de fora";
        return null;
    }
    /// <summary>Atualizações que mexem no próprio Lastro ou nas ventoinhas. Ficam fora de "Atualizar todos".</summary>
    public static string? Care(string id) =>
        id.Equals("namazso.PawnIO", StringComparison.OrdinalIgnoreCase) ? "O controle das ventoinhas usa este programa. Antes, volte as ventoinhas ao automático"
        : id.StartsWith("Microsoft.DotNet.", StringComparison.OrdinalIgnoreCase) ? "O Lastro usa este componente. Pode ser preciso reiniciar o PC" : null;

    public const int SourceTerms = unchecked((int)0x8A150046), PackageTerms = unchecked((int)0x8A150041);
    /// <summary>O fim da instalação em palavras. Os códigos são do winget e do instalador do Windows.</summary>
    public static (bool Ok, string Text) Outcome(int code) => unchecked((uint)code) switch
    {
        0 => (true, "Atualizado"),
        0x8A150109 or 0x8A15010B or 3010 or 1641 => (true, "Atualizado. Reinicie o PC para terminar"),
        0x8A15010A => (false, "Reinicie o PC e tente de novo"),
        0x8A15010E => (false, "A versão instalada já é mais nova"),
        0x8A150068 => (false, "Alguém prendeu este programa nesta versão, pelo winget"),
        0x8A15006D => (false, "Um serviço do Windows está ocupado. Tente mais tarde"),
        0x8A15002B => (false, "O winget não encontrou uma atualização que sirva neste PC"),
        0x8A150011 => (false, "O arquivo baixado não confere com o catálogo. Nada foi instalado"),
        0x8A150101 or 0x8A150102 or 0x8A150103 => (false, "O programa está aberto, ou outra instalação está em andamento. Feche e tente de novo"),
        0x8A150006 => (false, "O instalador do programa parou no meio. Pode ser que ele esteja aberto: feche e tente de novo"),
        0x8A150105 => (false, "Falta espaço no disco"),
        0x8A150107 => (false, "Sem internet"),
        0x8A15010C or 1602 or 1223 or 0x800704C7 => (false, "Cancelado. Nada foi instalado"),
        0x8A15010D => (false, "Já existe outra versão instalada"),
        0x8A15010F => (false, "Uma regra deste PC impede a instalação"),
        _ => (false, $"Não atualizou. Código {unchecked((uint)code):X}"),
    };

    [GeneratedRegex(@"^-{20,}$")] private static partial Regex Dashes();
    [GeneratedRegex(@"(\d+(?:[.,]\d+)?) (B|KB|MB|GB) / +(\d+(?:[.,]\d+)?) (B|KB|MB|GB)")] private static partial Regex Bytes();
    [GeneratedRegex(@"\S+")] private static partial Regex Word();
    [GeneratedRegex(@"^[A-Za-z0-9][\w+\-]*(\.[\w+\-]+)+$")] private static partial Regex Id();
    [GeneratedRegex(@"firmware|uefi|\bbios\b", RegexOptions.IgnoreCase)] private static partial Regex Firmware();
    [GeneratedRegex(@"driver ?booster|driver ?easy|driver ?updater|snappy ?driver|driverpack", RegexOptions.IgnoreCase)] private static partial Regex Miracle();
}
