using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Lastro.Contracts;

/// <summary>
/// O idioma da tela. Por dentro tudo é português: o que é gravado, comparado e escolhido. A tradução acontece só na saída, em <see cref="Show"/>.
/// en.tsv tem uma linha por texto: português, tabulação, inglês. Pedaço variável é {0}, {1}. {0|dia|dias} escolhe pelo número, {0!} passa sem traduzir. Inglês vazio: não aparece na tela.
/// </summary>
public static class Lang
{
    public static bool English { get; private set; }
    /// <summary>Números e datas. No inglês, o formato dos Estados Unidos, com o relógio de 24 horas.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("pt-BR");
    /// <summary>Textos que saíram sem tradução. Só para conferir.</summary>
    public static Action<string>? Missed;

    private sealed class Pattern(string english, string[] parts)
    {
        public readonly string English = english;
        public readonly string[] Parts = parts;
        public readonly string Anchor = parts.OrderByDescending(p => p.Length).First();
        public readonly int Weight = parts.Sum(p => p.Count(char.IsLetter));
        /// <summary>Só palavras de ligação em volta: serve para "10 GB de 32 GB", nunca para "SSD de alguma marca".</summary>
        public readonly bool Loose = parts.SelectMany(p => p.Split(' ', ',', '.', ':', '·')).Where(w => w.Any(char.IsLetter)).All(w => Array.IndexOf(Links, w) >= 0);
        private static readonly string[] Links = ["de", "do", "da", "e", "a", "em", "entre", "desde", "fonte", "vídeo", "para", "por", "Por", "só", "Só", "mais", "Mais", "GB", "bits", "ms", "s", "min", "W"];
        public Regex? Rule;
    }
    private static Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private static Pattern[] _patterns = [];
    private static readonly Dictionary<string, string> Done = new(StringComparer.Ordinal);
    private static readonly Regex Hole = new(@"\{(\d+)(?:!|\|([^|}]*)\|([^}]*))?\}", RegexOptions.CultureInvariant);

    private static readonly Regex Percent = new(@"(\d) %", RegexOptions.CultureInvariant);

    /// <param name="choice">"pt", "en" ou "" para seguir o Windows.</param>
    public static bool Wants(string? choice) => choice switch { "en" => true, "pt" => false, _ => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName != "pt" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "pt" };

    /// <returns>Verdadeiro se o idioma mudou.</returns>
    public static bool Follow(string? choice) { var en = choice is not null && Wants(choice); if (en == English) return false; Set(en); return true; }

    public static void Set(bool english)
    {
        lock (Done)
        {
            if (english && _exact.Count == 0) Load();
            Done.Clear();
            English = english;
            Culture = CultureInfo.GetCultureInfo(english ? "en-US" : "pt-BR");
        }
    }

    private static void Load()
    {
        using var s = typeof(Lang).Assembly.GetManifestResourceStream("en.tsv")!;
        using var r = new StreamReader(s, Encoding.UTF8);
        var exact = new Dictionary<string, string>(StringComparer.Ordinal); var patterns = new List<Pattern>();
        while (r.ReadLine() is { } line)
        {
            var at = line.IndexOf('\t');
            if (at < 1 || at == line.Length - 1) continue;
            string pt = Open(line.Substring(0, at)).Trim(), en = Open(line.Substring(at + 1)).Trim();
            if (Hole.IsMatch(pt)) patterns.Add(new(en, Hole.Split(pt).Where((_, i) => i % 2 == 0).ToArray())); else exact[pt] = en;
        }
        _patterns = [.. patterns.OrderByDescending(p => p.Weight).ThenByDescending(p => p.Anchor.Length)];
        _exact = exact;
    }
    private static string Open(string s) => s.Replace("\\n", "\n").Replace("\\t", "\t");

    /// <summary>O texto no idioma escolhido. Nome de programa, de peça e o que a pessoa escreveu passam como estão.</summary>
    public static string Show(string? text)
    {
        if (!English || text is null || text.Length < 2) return text ?? "";
        lock (Done)
        {
            if (Done.TryGetValue(text, out var ready)) return ready;
            var all = Percent.Replace(Find(text, 0) ?? text, "$1%");
            if (Done.Count > 4000) Done.Clear();
            return Done[text] = all;
        }
    }

    private static string Turn(string s) => (char.IsUpper(s[0]) ? char.ToLowerInvariant(s[0]) : char.ToUpperInvariant(s[0])) + s.Substring(1);
    /// <summary>Começa como um número, com sinal ou não.</summary>
    private static bool Counts(string s) => s.TrimStart(' ', '<', '−', '-', '+', '≈').FirstOrDefault() is >= '0' and <= '9';
    private static string? Find(string text, int depth)
    {
        if (_exact.TryGetValue(text, out var e)) return e;
        if (!text.Any(char.IsLetter)) return text;
        // A mesma palavra no meio e no começo da frase
        if (char.IsLetter(text[0]) && _exact.TryGetValue(Turn(text), out var other)) return Turn(other);
        var core = text.Trim();
        if (core.Length != text.Length) return core.Length == 0 ? text : Find(core, depth) is { } c ? text.Replace(core, c) : null;
        // "Ver tudo  →" e "Hoje." são a mesma frase com um sinal no fim
        if (text.EndsWith("→", StringComparison.Ordinal)) return Find(text.TrimEnd('→', ' '), depth) is { } link ? link + "  →" : null;
        if (text.EndsWith(".", StringComparison.Ordinal) && _exact.TryGetValue(text.TrimEnd('.'), out var bare)) return bare + ".";
        if (depth > 5) return null;
        foreach (var p in _patterns)
        {
            if (p.Anchor.Length > text.Length || text.IndexOf(p.Anchor, StringComparison.Ordinal) < 0) continue;
            p.Rule ??= new("^" + string.Join("(.*?)", p.Parts.Select(Regex.Escape)) + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
            var m = p.Rule.Match(text);
            if (!m.Success) continue;
            var got = m.Groups.Cast<Group>().Skip(1).Select(g => g.Value).ToArray();
            if (p.Loose ? !got.All(g => g.Trim() is { Length: 0 } || Counts(g) || Find(g, depth + 1) is not null) : p.Weight < 6 && !got.Any(g => g.Any(char.IsDigit))) continue;
            return Hole.Replace(p.English, h =>
            {
                var v = got[int.Parse(h.Groups[1].Value, CultureInfo.InvariantCulture)];
                if (h.Value.EndsWith("!}", StringComparison.Ordinal)) return v;
                return h.Groups[2].Success ? v is "1" or "um" or "uma" ? h.Groups[2].Value : h.Groups[3].Value : v.Length < 2 ? v : Find(v, depth + 1) ?? v;
            });
        }
        // Frases e listas montadas em pedaços: cada pedaço por si
        foreach (var cut in new[] { "\n", ". ", " · ", ": ", ", ", " e " })
        {
            if (text.IndexOf(cut, StringComparison.Ordinal) < 0) continue;
            var parts = text.Split([cut], StringSplitOptions.None); var any = false;
            for (var i = 0; i < parts.Length; i++)
            {
                var got = Find(parts[i], depth + 1) ?? (cut == ". " ? Find(parts[i] + ".", depth + 1)?.TrimEnd('.') : null);
                if (got is not null && got != parts[i]) { parts[i] = got; any = true; }
            }
            if (any || cut == " e " && parts.All(Counts)) return string.Join(cut == " e " ? " and " : cut, parts);
        }
        if (depth == 0) Missed?.Invoke(text);
        return null;
    }
}
