using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Medições de benchmark: a lista, o detalhe e a comparação de duas.</summary>
internal sealed partial class SessionsPage
{
    private static readonly Col[] BenchCols = [new("Jogo", false), new("Quando", false, 130), new("Duração", true, 80), new("FPS médio", true, 84), new("1 % baixo", true, 84), new("0,1 % baixo", true, 92), new("Engasgos", true, 84)];
    private BenchRow[] _benches = [];
    private long? _against;

    private async Task ShowBenches(View v, int turn)
    {
        BenchRow[] b = [];
        if (!await W.Ask(async p => b = await p.AskAsync<BenchRow[]>(Op.Benches, new RangeRequest(v.From, v.To))) || turn != _load) return;
        _benches = b;
        var key = OverlayPrefs.BenchHotkey;
        var len = UserPrefs.Now.OverlayNow.BenchSeconds is > 0 and var sec ? $"mede {sec} s" : "começa e para";
        _note.Text = b.Length == 0 ? $"Nenhuma medição neste período. Com o jogo aberto, {key} {len}" : $"{b.Length} {(b.Length == 1 ? "medição" : "medições")} · {key} {len} com o jogo aberto";
        static string F(double? x) => x is { } v ? $"{v:0}" : "–";
        _table.Show(_table.ActualWidth is > 0 and < 600 ? BenchCols[..5] : BenchCols, b.Select(x => new Row(x.Id,
            new(x.Note is { } n ? $"{x.Name} · {n}" : x.Name, x.Name, "Ink"), new(Day(x.FromUtcMs), x.FromUtcMs), new(Time.Ms((long)x.Frames.DurationMs), x.Frames.DurationMs),
            new(F(x.Frames.AvgFps), x.Frames.AvgFps), new(F(x.Frames.Low1Fps), x.Frames.Low1Fps), new(F(x.Frames.Low01Fps), x.Frames.Low01Fps), new(x.Frames.Stutters.ToString(Time.Pt), x.Frames.Stutters))), 1);
        Side();
    }

    /// <summary>Para a captura de conferência: compara a escolhida com a medição seguinte da lista.</summary>
    internal void CompareWithNext() { if (_table.SelectedItem is Row { Tag: long id }) { _against = _benches.FirstOrDefault(b => b.Id != id)?.Id; Side(); } }

    private void BenchSide(int seq, object? tag)
    {
        _side.Children.Clear();
        if (_benches.FirstOrDefault(b => tag is long id && b.Id == id) is not { } b)
        {
            _side.Children.Add(Ui.Head("Medições"));
            _side.Children.Add(Ui.Text($"Uma medição grava cada quadro de um trecho do jogo, para comparar antes e depois de mudar driver, configuração ou peça.", ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
            _side.Children.Add(Ui.Text($"Com o jogo aberto, aperte {OverlayPrefs.BenchHotkey}. O tempo aparece na tela do jogo. A duração fica em Configurações, Números no jogo.", ink: "Ink2", margin: new(0, 8, 0, 0), wrap: true));
            return;
        }
        var other = _benches.FirstOrDefault(x => x.Id == _against && x.Id != b.Id);
        _side.Children.Add(Ui.Head(b.Name));
        _side.Children.Add(Ui.Text(Time.Local(b.FromUtcMs).ToString(Time.F("ddd, d MMM, HH:mm:ss"), Time.Pt) + $" · {Time.Ms((long)b.Frames.DurationMs)}", 12.5, ink: "Ink2", margin: new(0, 2, 0, 12)));
        _side.Children.Add(Ui.Rule());
        string D(double? a, double? z, string unit = "", bool lowerBetter = false)
        {
            if (a is not { } x) return "–";
            var s = $"{x:0}{unit}";
            if (other is null || z is not { } y || y == 0) return s;
            var pct = (x - y) / y * 100;
            return Math.Abs(pct) < 0.5 ? s + " · igual" : s + $" · {(pct > 0 ? "+" : "−")}{Math.Abs(pct):0} %";
        }
        string Ink(double? a, double? z, bool lowerBetter = false) => other is null || a is not { } x || z is not { } y || y == 0 || Math.Abs((x - y) / y) < 0.02 ? "Ink2" : (x > y) != lowerBetter ? "Acc" : "Warn";
        var o = other?.Frames;
        Add("FPS médio", D(b.Frames.AvgFps, o?.AvgFps), Ink(b.Frames.AvgFps, o?.AvgFps));
        Add("1 % baixo", D(b.Frames.Low1Fps, o?.Low1Fps), Ink(b.Frames.Low1Fps, o?.Low1Fps));
        Add("0,1 % baixo", D(b.Frames.Low01Fps, o?.Low01Fps), Ink(b.Frames.Low01Fps, o?.Low01Fps));
        Add("Tempo de quadro, mediana", b.Frames.FrameMsP50 is { } m ? $"{m:0.0} ms" : "–");
        Add("Engasgos", b.Frames.Stutters.ToString(Time.Pt) + (other is null ? "" : $" · antes {other.Frames.Stutters}"), Ink(b.Frames.Stutters, other?.Frames.Stutters, lowerBetter: true));
        Add("CPU + GPU", D(b.AvgW, other?.AvgW, " W"), Ink(b.AvgW, other?.AvgW, lowerBetter: true));
        Add("GPU, máxima", Say.C(b.GpuCMax));
        Add("Uso da GPU, média", b.GpuPct is { } gp ? $"{gp:0} %" : "–");
        Add("Uso da CPU, média", b.CpuPct is { } cp ? $"{cp:0} %" : "–");
        if (PresentMode(b.Frames.PresentMode) is { } pm) Add("Apresentação", pm);

        // Comparação: as medições do mesmo jogo primeiro
        var others = _benches.Where(x => x.Id != b.Id).OrderBy(x => x.AppId != b.AppId).ThenByDescending(x => x.FromUtcMs).Take(30).ToArray();
        if (others.Length > 0)
        {
            string Label(BenchRow x) => $"{(x.AppId == b.AppId ? "" : x.Name + ", ")}{Time.Local(x.FromUtcMs).ToString(Time.F("dd/MM HH:mm"), Time.Pt)}{(x.Note is { } n ? " · " + n : "")}";
            var names = others.Select(Label).Prepend("Nenhuma").ToArray();
            _side.Children.Add(Ui.Text("Comparar com", 13, true, margin: new(0, 18, 0, 6)));
            _side.Children.Add(Ui.Picker("Comparar com", names, () => other is null ? "Nenhuma" : Label(other), pick =>
            {
                _against = others.FirstOrDefault(x => Label(x) == pick)?.Id;
                Side();
            }));
        }
        _side.Children.Add(Ui.Text(other is null ? "Tempo de quadro, picos" : "Tempo de quadro, picos: esta e a outra", 13, true, margin: new(0, 18, 0, 6)));
        _side.Children.Add(Timeline(b.Timeline, other?.Timeline));

        var note = new TextBox { Text = b.Note ?? "", MaxLength = 200, Margin = new(0, 6, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(note, "Anotação da medição");
        _side.Children.Add(Ui.Text("Anotação", 13, true, margin: new(0, 18, 0, 0)));
        _side.Children.Add(Ui.Text("Por exemplo: driver novo, DLSS ligado", 12, ink: "Ink2"));
        _side.Children.Add(note);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 8, 0, 0) };
        row.Children.Add(Ui.Button("Salvar anotação", async () => { if (await W.Ask(p => p.AskAsync<bool>(Op.BenchEdit, new BenchEditRequest(b.Id, note.Text)))) W.Load(); }));
        row.Children.Add(Pad(Ui.Button("Apagar", async () =>
        {
            if (MessageBox.Show(W, "Apagar esta medição? Não tem volta.", "Apagar medição", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            if (await W.Ask(p => p.AskAsync<bool>(Op.BenchEdit, new BenchEditRequest(b.Id, null, Delete: true)))) { _table.SelectedItem = null; W.Load(); }
        }, style: "Bare"), 8, 0, 0, 0));
        _side.Children.Add(row);
        _ = seq;
    }

    /// <summary>Picos de tempo de quadro ao longo da medição. A outra, quando há, em cinza por trás.</summary>
    private static FrameworkElement Timeline(float[] a, float[]? b)
    {
        const double W = 300, H = 72;
        var c = new Canvas { Width = W, Height = H, ClipToBounds = true };
        // Escala até o pico 99 das duas, com folga: um engasgo isolado não achata o resto
        var all = a.Concat(b ?? []).Order().ToArray();
        var top = all.Length == 0 ? 1 : Math.Max(1, all[Math.Max(0, (int)(all.Length * 0.99) - 1)] * 1.25);
        Polyline Line(float[] v, string brush, double width)
        {
            var l = new Polyline { StrokeThickness = width, StrokeLineJoin = PenLineJoin.Round };
            l.SetResourceReference(Shape.StrokeProperty, brush);
            for (var j = 0; j < v.Length; j++) l.Points.Add(new(v.Length == 1 ? 0 : j * W / (v.Length - 1), H - Math.Min(H, v[j] / top * H)));
            return l;
        }
        var axis = new System.Windows.Shapes.Line { X1 = 0, X2 = W, Y1 = H - 0.5, Y2 = H - 0.5, StrokeThickness = 1 };
        axis.SetResourceReference(Shape.StrokeProperty, "Ctl");
        c.Children.Add(axis);
        if (b is { Length: > 1 }) c.Children.Add(Line(b, "Ink2", 1));
        if (a.Length > 1) c.Children.Add(Line(a, "Acc", 1.5));
        var label = Ui.Text($"até {top:0} ms", 12, ink: "Ink2");
        Canvas.SetRight(label, 0); c.Children.Add(label);
        return c;
    }
}
