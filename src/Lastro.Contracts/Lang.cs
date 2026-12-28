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
        public readonly bool Dotted = parts.Any(p => p.IndexOf('·') >= 0);
        public Regex? Rule;
    }
    private static Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private static Pattern[] _patterns = [];
    /// <summary>Palavras que já têm modelo próprio com o número: "partida {0}", "Mais {0}".</summary>
    private static HashSet<string> _led = [];
    private static readonly Dictionary<string, string> Done = new(StringComparer.Ordinal);
    private static readonly Regex Hole = new(@"\{(\d+)(?:!|\|([^|}]*)\|([^}]*))?\}", RegexOptions.CultureInvariant);

    /// <summary>De uma hora ou data a outra: "Dec 24, 19:25 a 22:18".</summary>
    private static readonly Regex Range = new(@"(\d\d:\d\d(?::\d\d)?|\p{Lu}[a-z]{2} \d{1,2}(?:, \d{4})?) a (?=\p{Lu}[a-z]{2},? |\d\d:\d\d)", RegexOptions.CultureInvariant);
    private static readonly Regex Percent = new(@"(\d) %", RegexOptions.CultureInvariant);

    /// <param name="choice">"pt" ou "en" para fixar. Vazio ou nulo segue o Windows.</param>
    public static bool Wants(string? choice) => Wants(choice, Shown);
    public static bool Wants(string? choice, string windows) => choice switch { "en" => true, "pt" => false, _ => windows != "pt" };
    /// <summary>O idioma em que o Windows aparece para esta pessoa agora. Só há português e inglês: qualquer outro vira inglês.</summary>
    private static string Shown { get { try { return CultureInfo.GetCultureInfo(GetUserDefaultUILanguage()).TwoLetterISOLanguageName; } catch (Exception e) when (e is CultureNotFoundException or EntryPointNotFoundException or DllNotFoundException) { return CultureInfo.InstalledUICulture.TwoLetterISOLanguageName; } } }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();

    /// <returns>Verdadeiro se o idioma mudou.</returns>
    public static bool Follow(string? choice) { var en = Wants(choice); if (en == English) return false; Set(en); return true; }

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
        _led = [.. patterns.Where(p => p.Parts.Length == 2 && p.Parts[1].Length == 0 && p.Parts[0].EndsWith(" ", StringComparison.Ordinal)).Select(p => p.Parts[0].TrimEnd())];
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
            var all = Range.Replace(Percent.Replace(Find(text, 0) ?? text, "$1%"), "$1 to ");
            if (Done.Count > 4000) Done.Clear();
            return Done[text] = all;
        }
    }

    private static string Turn(string s) => (char.IsUpper(s[0]) ? char.ToLowerInvariant(s[0]) : char.ToUpperInvariant(s[0])) + s.Substring(1);
    /// <summary>Começa como um número, com sinal ou não.</summary>
    private static bool Counts(string s) => s.TrimStart(' ', '<', '−', '-', '+', '≈').FirstOrDefault() is >= '0' and <= '9';
    private static readonly Regex Named = new(@"^(\p{L}[\p{L}\d .-]*?)( +[−-]?\d[\d.,]*(?: ?(?:%|°C|°F|[A-Za-z]{1,4}(?:/s)?))?)$", RegexOptions.CultureInvariant);
    private static string? Label(string text) => Named.Match(text) is { Success: true } n && (n.Groups[1].Length > 3 || char.IsUpper(text[0])) && !_led.Contains(n.Groups[1].Value) && Known(n.Groups[1].Value) is { } label ? label + n.Groups[2].Value : null;
    private static string? Known(string word) => _exact.TryGetValue(word, out var e) ? e : _exact.TryGetValue(Turn(word), out var o) ? Turn(o) : null;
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
        // "placa de vídeo: 2 de 2 com leitura": o nome sai inteiro antes de o resto procurar o seu modelo
        if (text.IndexOf(": ", StringComparison.Ordinal) is > 0 and var colon && text.IndexOf(": ", colon + 2, StringComparison.Ordinal) < 0 && Known(text.Substring(0, colon)) is { } head && Find(text.Substring(colon + 2), depth + 1) is { } tail) return head + ": " + tail;
        // "Direto, sem o compositor (Hardware: Independent Flip)"
        if (text.EndsWith(")", StringComparison.Ordinal) && text.IndexOf(" (", StringComparison.Ordinal) is > 0 and var open && Known(text.Substring(0, open)) is { } before) return before + " (" + (Find(text.Substring(open + 2, text.Length - open - 3), depth + 1) ?? text.Substring(open + 2, text.Length - open - 3)) + ")";
        // A legenda do ponto: "Núcleo  40 °C  máx. 43"
        if (text.IndexOf("  ", StringComparison.Ordinal) > 0 && text.Split(["  "], StringSplitOptions.None).Select(x => (Was: x, Is: Label(x) ?? Known(x))).ToArray() is { Length: > 2 } three && text.IndexOf('·') < 0 && three.Any(x => x.Is is not null)) return string.Join("  ", three.Select(x => x.Is ?? x.Was));
        // "Placa de vídeo 47 °C", "Baixando 73 Mbps": um nome conhecido e o número dele
        if (Label(text) is { } one) return one;
        // A dica do gráfico com duas linhas: "Processador 42 °C, placa de vídeo 47 °C · há 2 min"
        var dot = text.IndexOf(" · ", StringComparison.Ordinal); var pair = (dot < 0 ? text : text.Substring(0, dot)).Split([", "], StringSplitOptions.None).Select(Label).ToArray();
        if (pair.Length > 1 && pair.All(x => x is not null)) return string.Join(", ", pair) + (dot < 0 ? "" : " · " + (Find(text.Substring(dot + 3), depth + 1) ?? text.Substring(dot + 3)));
        foreach (var p in _patterns)
        {
            if (p.Anchor.Length > text.Length || text.IndexOf(p.Anchor, StringComparison.Ordinal) < 0) continue;
            p.Rule ??= new("^" + string.Join("(.*?)", p.Parts.Select(Regex.Escape)) + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
            var m = p.Rule.Match(text);
            if (!m.Success) continue;
            var got = m.Groups.Cast<Group>().Skip(1).Select(g => g.Value).ToArray();
            if (!p.Dotted && got.Any(g => g.IndexOf(" · ", StringComparison.Ordinal) >= 0)) continue; // cada lado do ponto é um texto
            if (p.Loose ? got.Any(g => g.IndexOf(". ", StringComparison.Ordinal) >= 0) || !got.All(g => g.Trim() is { Length: 0 } || Counts(g) || Find(g, depth + 1) is not null) : p.Weight < 6 && !got.Any(g => g.Any(char.IsDigit))) continue;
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
