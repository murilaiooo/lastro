using System.Text.RegularExpressions;
using Lastro.Contracts;

// O idioma é um só para o processo: um teste em inglês não pode correr ao lado de outro em português
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Lastro.Storage.Tests;

/// <summary>Toda linha de en.tsv, com números no lugar do que varia, sai como está escrita ali: nenhuma regra geral passa na frente do modelo certo.</summary>
public class LangTableTests
{
    [Fact] public void Cada_linha_da_tabela_sai_como_escrita()
    {
        static string Fill(string s) => Regex.Replace(s, @"\{(\d+)(?:!|\|[^}]*)?\}", m => (7 + int.Parse(m.Groups[1].Value)).ToString()).Replace("\\n", "\n").Replace("\\t", "\t").Trim();
        var wrong = new List<string>();
        Lang.Set(true);
        try
        {
            foreach (var l in File.ReadAllLines(Path.Combine(Texts.Root, "src", "Lastro.Contracts", "en.tsv")).Select(x => x.Split('\t')).Where(x => x[1].Length > 0))
            {
                var want = Regex.Replace(Fill(Regex.Replace(l[1], @"\{\d+\|[^|}]*\|([^}]*)\}", "$1")), @"(\d) %", "$1%"); var got = Lang.Show(Fill(l[0]));
                if (got != want) wrong.Add($"{l[0]}\n  quer {want}\n  sai  {got}");
            }
        }
        finally { Lang.Set(false); }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(20)));
    }
}
