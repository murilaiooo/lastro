using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lastro.ChartProbe;

/// <summary>
/// P6. Dez quedas inventadas: cinco na régua e cinco em lista, em ordem sorteada, com o mesmo tipo de dado nos dois lados.
/// A pessoa diz o que mudou antes da queda. Mede tempo e acerto.
/// </summary>
internal sealed class CrashTest : Window
{
    private static readonly string[] Answers = ["Potência da GPU", "Potência da CPU", "Temperatura da GPU", "Memória", "Disco (porta reiniciada)", "Nada mudou"];
    private static readonly DateTime Origin = new(2026, 11, 14, 16, 55, 0);
    private const int Crash = 1080, Len = 1440; // segundos. A queda fica aos 18 min

    private sealed record Case(int Cause, bool Ruler, int Seed);
    private readonly string _csv;
    private readonly List<Case> _cases;
    private int _n = -1;
    private readonly Stopwatch _sw = new();
    private readonly DockPanel _root = new() { Background = Brushes.WhiteSmoke };

    public CrashTest(string csv)
    {
        _csv = csv;
        var r = new Random();
        // Cinco causas, cada uma uma vez por formato. "Nada mudou" entra nos dois lados.
        var causes = new[] { 0, 1, 2, 3, 4, 5 }.OrderBy(_ => r.Next()).ToList();
        causes.RemoveAt(causes.FindIndex(c => c != 5));
        _cases = [.. causes.SelectMany(c => new[] { new Case(c, true, r.Next()), new Case(c, false, r.Next()) }).OrderBy(_ => r.Next())];
        Title = "Lastro, teste da régua contra a lista. Dados inventados";
        Width = 1616; Height = 880; UseLayoutRounding = true; Content = _root; FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Intro();
    }

    /// <summary>Confere as telas sem gravar resposta: uma régua e uma lista da mesma causa.</summary>
    public void Capture(string dir)
    {
        ShowActivated = false;
        ContentRendered += async (_, _) =>
        {
            for (var cause = 0; cause < Answers.Length; cause++)
            {
                var d = new CaseData(cause, 7 + cause);
                foreach (var (n, e) in new (string, FrameworkElement)[] { ("regua", Ruler(d)), ("lista", List(d)) })
                {
                    _root.Children.Clear(); _root.Children.Add(e);
                    await Task.Delay(400);
                    Program.Save(_root, Path.Combine(dir, $"p6-{cause}-{n}.png"));
                }
            }
            Close();
        };
    }

    private void Intro()
    {
        var b = new Button { Content = "Começar", Padding = new(24, 8, 24, 8), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 16, 0, 0), IsDefault = true };
        b.Click += (_, _) => Next();
        var p = new StackPanel { Margin = new(48), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        p.Children.Add(new TextBlock { Text = "O que mudou antes do desligamento?", FontSize = 22, FontWeight = FontWeights.SemiBold });
        p.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 0),
            Text = "São 10 quedas inventadas. Metade aparece em gráfico, metade em lista. Em cada uma, escolha o que saiu do normal nos minutos antes da queda. Às vezes nada mudou.\n\nO tempo conta a partir da hora em que cada caso aparece. Leva cerca de 5 minutos. Responda no seu ritmo normal.",
        });
        p.Children.Add(b);
        _root.Children.Add(p);
    }

    private void Next()
    {
        _root.Children.Clear();
        if (++_n == _cases.Count) { Finish(); return; }
        var c = _cases[_n];
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(16, 12, 16, 12) };
        bar.Children.Add(new TextBlock { Text = $"{_n + 1} de {_cases.Count}. O que mudou antes da queda?", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 0), FontWeight = FontWeights.SemiBold });
        for (var i = 0; i < Answers.Length; i++)
        {
            var k = i;
            var b = new Button { Content = Answers[i], Padding = new(12, 6, 12, 6), Margin = new(0, 0, 8, 0) };
            b.Click += (_, _) =>
            {
                File.AppendAllText(_csv, string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:s},{_n + 1},{(c.Ruler ? "régua" : "lista")},{Answers[c.Cause]},{Answers[k]},{(k == c.Cause ? 1 : 0)},{_sw.Elapsed.TotalSeconds:F1}\n"));
                Next();
            };
            bar.Children.Add(b);
        }
        DockPanel.SetDock(bar, Dock.Top);
        _root.Children.Add(bar);
        var d = new CaseData(c.Cause, c.Seed);
        _root.Children.Add(c.Ruler ? Ruler(d) : List(d));
        _sw.Restart();
    }

    private void Finish()
    {
        var rows = File.ReadAllLines(_csv).Skip(1).TakeLast(_cases.Count).Select(l => l.Split(',')).ToArray();
        string Line(string f) { var x = rows.Where(r => r[2] == f).ToArray(); return $"{f}: {x.Count(r => r[5] == "1")} de {x.Length} certas, mediana {x.Select(r => double.Parse(r[6], CultureInfo.InvariantCulture)).Order().ElementAt(x.Length / 2):F0} s"; }
        _root.Children.Add(new TextBlock { Margin = new(48), FontSize = 18, Text = $"Pronto, obrigado.\n\n{Line("régua")}\n{Line("lista")}\n\nPode fechar a janela." });
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        if (!File.Exists(_csv)) File.WriteAllText(_csv, "quando,caso,formato,causa,resposta,certo,segundos\n");
    }

    private static RulerChart Ruler(CaseData d)
    {
        Func<long, float> F(float[] a) => u => u >= 0 && u < Crash ? a[u / 2] : float.NaN;
        var chart = new RulerChart(Origin);
        var s = new Step(1, "1 px = 1 s",
        [
            new("Eventos", LaneKind.Events, 28, "", 0, 1, [], []),
            new("CPU", LaneKind.Line, 140, "W", 0, 220, [100, 200], [new(F(d.Cpu), null, null, p => p.En)]),
            new("GPU", LaneKind.Line, 140, "W", 0, 180, [80, 160], [new(F(d.Gpu), null, null, p => p.En)]),
            new("Temperatura", LaneKind.Line, 130, "°C", 20, 95, [40, 70], [new(F(d.Temp), null, null, p => p.Maq)]) { Note = "GPU" },
            new("Memória", LaneKind.Line, 110, "GB", 0, 32, [15, 30], [new(F(d.Mem), null, null, p => p.Maq)]),
            new("Rede", LaneKind.Line, 100, "Mbit/s", 0, 30, [10, 20], [new(F(d.Net), null, null, p => p.Net)]),
        ],
        u => u < 0 ? Ground.Future : u < Crash ? Ground.On : u < Crash + 300 ? Ground.Lost : Ground.Future, _ => 0,
        [.. d.Events.Select(e => new Mark(e.Second, e.Kind, e.Text))], Len);
        chart.Loaded += (_, _) => chart.Show(s, 0, false);
        return chart;
    }

    /// <summary>O mesmo conteúdo como uma lista comum: médias por minuto e os eventos na hora deles.</summary>
    private static DataGrid List(CaseData d)
    {
        var rows = new List<object>();
        static string N(float v, string f = "N0") => v.ToString(f, CultureInfo.GetCultureInfo("pt-BR"));
        for (var m = Crash / 60 - 1; m >= 0; m--)
        {
            foreach (var e in d.Events.Where(e => (e.Kind == 'x' ? Crash - 1 : e.Second) / 60 == m).OrderByDescending(e => e.Second))
                rows.Add(new { Hora = Origin.AddSeconds(e.Second).ToString("HH:mm:ss"), CPU_W = "", GPU_W = "", GPU_C = "", Memória_GB = "", Rede_Mbit = "", Evento = e.Text == "" ? "Porta SATA 0 reiniciada" : e.Text });
            float A(float[] a) => a.AsSpan(m * 30, 30).ToArray().Average();
            rows.Add(new { Hora = Origin.AddMinutes(m).ToString("HH:mm:ss"), CPU_W = N(A(d.Cpu)), GPU_W = N(A(d.Gpu)), GPU_C = N(A(d.Temp)), Memória_GB = N(A(d.Mem), "N1"), Rede_Mbit = N(A(d.Net), "N1"), Evento = "" });
        }
        var grid = new DataGrid { ItemsSource = rows, AutoGenerateColumns = false, IsReadOnly = true, Margin = new(16), HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 28, HorizontalGridLinesBrush = Brushes.LightGray };
        foreach (var (header, path, wide) in new[] { ("Hora", "Hora", 1), ("CPU, W", "CPU_W", 1), ("GPU, W", "GPU_W", 1), ("GPU, °C", "GPU_C", 1), ("Memória, GB", "Memória_GB", 1), ("Rede, Mbit/s", "Rede_Mbit", 1), ("Evento", "Evento", 2) })
            grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new System.Windows.Data.Binding(path), Width = new(wide, DataGridLengthUnitType.Star) });
        return grid;
    }

    private sealed class CaseData
    {
        public readonly float[] Cpu = new float[Len / 2], Gpu = new float[Len / 2], Temp = new float[Len / 2], Mem = new float[Len / 2], Net = new float[Len / 2];
        public readonly List<(int Second, char Kind, string Text)> Events = [];

        public CaseData(int cause, int seed)
        {
            var r = new Random(seed);
            int from = Crash - 120 - r.Next(240); // a mudança começa de 2 a 6 min antes
            double c = 118, g = 139, t = 65, m = 22.5, net = 2;
            double cm = 110 + r.Next(16), gm = 132 + r.Next(14), mm = 20 + r.NextDouble() * 4;
            for (var i = 0; i < Len / 2; i++)
            {
                var on = i * 2 >= from;
                var ramp = on ? Math.Min(1, (i * 2 - from) / 90.0) : 0;
                c += ((cause == 1 ? cm + 55 * ramp : cm) - c) * .12 + (r.NextDouble() - .5) * 14;
                g += ((cause == 0 ? gm - 62 * ramp : gm) - g) * .12 + (r.NextDouble() - .5) * 7;
                t += ((cause == 2 ? 65 + 19 * ramp : cause == 0 ? 65 - 12 * ramp : 65) - t) * .05 + (r.NextDouble() - .5) * .5;
                m += ((cause == 3 ? mm + (30.3 - mm) * ramp : mm) - m) * .06 + (r.NextDouble() - .5) * .1;
                net = Math.Max(0, net + (2.5 - net) * .1 + (r.NextDouble() - .5) * 2.5);
                (Cpu[i], Gpu[i], Temp[i], Mem[i], Net[i]) = ((float)c, (float)g, (float)t, (float)m, (float)net);
            }
            // Ruído comum aos dois formatos: um evento sem relação, cedo
            Events.Add((100 + r.Next(400), 'i', "Driver de áudio carregado"));
            if (cause == 4) { Events.Add((from, 'w', "Porta SATA 0 reiniciada")); Events.Add((from + 45, 'w', "")); Events.Add((from + 80, 'w', "")); }
            Events.Add((Crash, 'x', "Desligamento inesperado"));
        }
    }
}
