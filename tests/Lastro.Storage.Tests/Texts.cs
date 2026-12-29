using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lastro.Storage.Tests;

/// <summary>Lê o código e tira dele cada texto que pode chegar à tela, com {0} no lugar do que varia.</summary>
internal static class Texts
{
    // Linha de comando, resposta para outros programas e gravação das telas ficam em português
    private static readonly string[] Skip = ["TweakBench.cs", "Breaker.cs", "Command.cs", "Consulta.cs", "Mcp.cs", "Film.cs", "TaskbarRehearsal.cs", "Broker.cs", "PlanRules.cs", "Lang.cs"];
    public static string Root { get; } = Up(Environment.GetEnvironmentVariable("LASTRO_RAIZ") ?? AppContext.BaseDirectory);
    private static string Up(string at) => File.Exists(Path.Combine(at, "Lastro.sln")) ? at : Up(Path.GetDirectoryName(at)!);

    public static SortedDictionary<string, string> All()
    {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var parts = f.Split('\\'); if (parts.Contains("obj") || parts.Contains("bin") || Skip.Contains(parts[^1])) continue;
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(f), new CSharpParseOptions(LanguageVersion.Preview));
            void Add(string s, SyntaxNode n) { if (Visible(s) && !found.ContainsKey(s)) found[s] = $"{parts[^2].Replace("Lastro.", "")}/{parts[^1]}:{n.GetLocation().GetLineSpan().StartLinePosition.Line + 1}"; }
            foreach (var n in tree.GetRoot().DescendantNodes(x => x is not AttributeListSyntax))
            {
                if (n is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression) && !(n.Parent is BinaryExpressionSyntax up && up.IsKind(SyntaxKind.AddExpression)))
                {
                    var leaves = new List<ExpressionSyntax>(); Flat(b, leaves);
                    if (leaves.Any(IsText)) { var i = 0; Add(string.Concat(leaves.Select(l => Template(l, ref i))), n); }
                }
                else if (n is InterpolatedStringExpressionSyntax t && !InSum(n)) { var i = 0; Add(Template(t, ref i), n); }
                else if (n is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression) && !InSum(n)) Add(l.Token.ValueText, n);
                // Palavra solta dentro de uma frase: "Perfil 1: vazio"
                if (n is LiteralExpressionSyntax w && w.IsKind(SyntaxKind.StringLiteralExpression) && InSentence(w) && Regex.IsMatch(w.Token.ValueText.Trim(), @"^\p{Ll}{3,}( \p{Ll}+)*$") && !found.ContainsKey(w.Token.ValueText.Trim())) found[w.Token.ValueText.Trim()] = $"{parts[^1]}:{n.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
            }
        }
        return found;
    }
    private static bool InSentence(SyntaxNode n)
    {
        for (var p = n.Parent; p is ConditionalExpressionSyntax or ParenthesizedExpressionSyntax or SwitchExpressionSyntax or SwitchExpressionArmSyntax || p.IsKind(SyntaxKind.CoalesceExpression) || p.IsKind(SyntaxKind.AddExpression) || p is InterpolationSyntax; p = p.Parent) if (p is InterpolationSyntax || p.IsKind(SyntaxKind.AddExpression)) return true;
        return false;
    }
    private static bool IsText(ExpressionSyntax e) => e is InterpolatedStringExpressionSyntax || e.IsKind(SyntaxKind.StringLiteralExpression);
    private static bool InSum(SyntaxNode n) => n.Parent is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression);
    private static void Flat(ExpressionSyntax e, List<ExpressionSyntax> into)
    {
        if (e is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression)) { Flat(b.Left, into); Flat(b.Right, into); } else into.Add(e);
    }
    private static string Template(ExpressionSyntax e, ref int i)
    {
        if (e.IsKind(SyntaxKind.StringLiteralExpression)) return ((LiteralExpressionSyntax)e).Token.ValueText;
        if (e is not InterpolatedStringExpressionSyntax t) return $"{{{i++}}}";
        var s = new StringBuilder();
        foreach (var c in t.Contents) if (c is InterpolatedStringTextSyntax x) s.Append(x.TextToken.ValueText.Replace("{{", "{").Replace("}}", "}")); else s.Append('{').Append(i++).Append('}');
        return s.ToString();
    }
    private static bool Visible(string s)
    {
        var t = Regex.Replace(s, @"\{\d+\}", "");
        return Regex.IsMatch(t, @"\p{L}{2,}") && (Regex.IsMatch(t, @"[À-ú]|^\p{Lu}\p{Ll}+|\p{L}[.,:]? +\p{L}") || Regex.IsMatch(s, @"\{\d+\} \p{Ll}{1,}|\p{Ll}{2,} \{\d+\}|^\d[\d.,]*(?: %)? \p{Ll}{3,}"))
            && !Regex.IsMatch(t, @"^\$ErrorAction|^Say '|^Lastro\.drivers|\b(SELECT|INSERT|UPDATE|DELETE|CREATE|PRAGMA|WHERE|FROM|ORDER BY|JOIN|COALESCE)\b|\\\\|://|^[A-Z]:\\|SYSTEM\\|Global\\|SOFTWARE\\|^--|=""|<\w+>");
    }
}
