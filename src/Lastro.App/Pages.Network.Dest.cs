using System.Windows;
using System.Windows.Controls;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Rede, aba Destinos: para quais domínios cada programa falou. Opcional, desligado por padrão, só local.</summary>
internal sealed partial class NetworkPage
{
    private static readonly Col[] DestCols = [new("Domínio", false), new("Aplicativo", false, 200), new("Download", true, 104), new("Upload", true, 104), new("Total", true, 104), new("Como sabemos", false, 150)];
    private static readonly string[] KindName = ["Confirmado", "Provável", "Sem nome"];
    private readonly Button _skip;
    private DestReply? _dest;
    private int _destSeq;

    private async void Dests(View v)
    {
        _hint.Text = "Buscar domínio ou aplicativo";
        if (_dest is null)
        {
            var seq = ++_destSeq;
            var (from, to) = v.Sel is { } sel ? (sel.From, sel.To) : (v.From, v.To);
            DestReply? got = null;
            if (!await W.Ask(async p => got = await p.AskAsync<DestReply>(Op.Destinations, new RangeRequest(from, to))) || seq != _destSeq || _v != v || _part != "Destinos") return;
            _dest = got;
        }
        var d = _dest!;
        (_noteTitle.Text, _note.Text) = !d.On && d.SinceUtcMs is null
            ? ("Histórico de destinos desligado", "Ligado, guarda para quais domínios cada programa falou (exemplo.com.br), com os bytes por hora. Só neste PC. Nunca o endereço, a página, o conteúdo ou senha. Prazo, exclusão por aplicativo e apagar ficam em Configurações, Gravação.")
            : !d.On ? ("Histórico de destinos desligado", "O que já foi gravado continua aqui até o prazo. Nada novo é guardado.")
            : d.Why == "Ligando" ? d.Rows.Length > 0 ? ("", "") : ("Ligando", "Os primeiros aparecem em até um minuto de uso da rede.")
            : d.Why is { } why ? ("Destinos indisponíveis", why + ". O resto da rede continua sendo medido.")
            : d.Rows.Length == 0 ? ("Sem destinos neste intervalo", d.SinceUtcMs is { } since ? $"O histórico começa em {Day(since)}." : "Os primeiros aparecem em até um minuto de uso da rede.")
            : ("", "");
        _strip.Visibility = _noteTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _turnOn.Visibility = d.On ? Visibility.Collapsed : Visibility.Visible;

        var find = _find.Text.Trim();
        var hits = d.Rows.Where(r => r.Domain.Contains(find, StringComparison.OrdinalIgnoreCase) || r.App.Contains(find, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        static Cell B(long b) => new(b == 0 ? "–" : Time.Bytes(b), b);
        // Confirmados primeiro, depois prováveis, depois o que não tem nome: a ordem diz o quanto confiar
        var rows = hits.OrderBy(r => r.Kind).ThenByDescending(r => r.RxB + r.TxB).Take(300).Select(r => new Row((r.AppId, r.Domain, r.Kind),
            new(r.Domain.Length > 0 ? r.Domain : "Sem nome conhecido", r.Domain, r.Domain.Length > 0 ? "Ink" : "Ink2"), new(r.App, r.App), B(r.RxB), B(r.TxB), new(Time.Bytes(r.RxB + r.TxB), r.RxB + r.TxB),
            new(KindName[Math.Clamp(r.Kind, 0, 2)], r.Kind, r.Kind == 0 ? "Ink" : "Ink2"))).ToList();
        _table.Show(DestCols, rows, -1);
        long Sum(int k) => hits.Where(r => r.Kind == k).Sum(r => r.RxB + r.TxB);
        var all = Sum(0) + Sum(1) + Sum(2);
        _foot.Text = find.Length > 0 && hits.Length == 0 ? $"Nada com \"{find}\" neste intervalo."
            : all == 0 ? (d.Skipped.Length > 0 ? $"Fora do histórico: {string.Join(", ", d.Skipped.Select(x => x.Name))}." : "")
            : $"Confirmado: o próprio programa pediu esse nome e recebeu o endereço usado ({Share(Sum(0), all)}). Provável: outro programa pediu, ou o endereço atende mais de um nome ({Share(Sum(1), all)}). Sem nome: nenhum pedido visto, comum com DNS criptografado no navegador ({Share(Sum(2), all)})."
              + (d.Skipped.Length > 0 ? $" Fora do histórico: {string.Join(", ", d.Skipped.Select(x => x.Name))}." : "");
        SkipButton();
    }
    private static string Share(long part, long all) => all == 0 ? "0 %" : Time.N(100.0 * part / all) + " %";

    private void SkipButton()
    {
        var on = _part == "Destinos" && _dest is { On: true } && _table.SelectedItem is Row { Tag: (long, string, int) } r;
        _skip.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) _skip.Content = $"Não registrar {((Row)_table.SelectedItem!).C[1].Text}";
    }

    private async void Skip()
    {
        if (_table.SelectedItem is not Row { Tag: (long id, string, int) } r) return;
        var name = r.C[1].Text;
        if (MessageBox.Show(W, $"{name} deixa de entrar no histórico de destinos, e o que já havia dele é apagado. Volta em Configurações, Gravação.", "Não registrar destinos", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (await W.Ask(p => p.AskAsync<bool>(Op.DestSkip, new DestSkipRequest(id, true)))) { _dest = null; _table.SelectedItem = null; Draw(); }
    }
}
