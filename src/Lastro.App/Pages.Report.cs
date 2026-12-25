using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Lastro.Contracts;

namespace Lastro.App;

internal sealed class ReportPage : Page
{
    private static readonly Col[] DayCols = [new("Dia", false, 112), new("Ligado"), new("Em uso"), new("Sem ninguém"), new("Jogos"), new("Energia"), new("Custo"), new("Download"), new("Upload"), new("GPU, máxima")];
    private static readonly Col[] SlimCols = [.. DayCols.Where((_, i) => i is not (3 or 8))];
    private readonly StackPanel _left = new(), _right = new(), _tabs;
    private readonly TextBlock _done = Ui.Text("", ink: "Ink2", margin: new(0, 0, 14, 0)), _total = Ui.Text("", ink: "Ink2", margin: new(0, 10, 0, 12));
    private readonly Table _table = new();
    private readonly Grid _summary, _daily;
    private bool _narrow;
    private DayRow[] _days = [];
    private string _what = "Resumo";
    private View? _v;
    private int _seq;
    private List<(string Name, string Text)> _heat = [];
    private string _heatHead = "";
    public override double Least => 640;
    public override Need Needs => Need.Apps | Need.Events | Need.Changes;

    public ReportPage(MainWindow w) : base(w)
    {
        _tabs = Ui.Tabs("Relatório", ["Resumo", "Dia a dia"], _what, Switch);
        _done.VerticalAlignment = VerticalAlignment.Center;
        var act = Ui.Across(_done, Ui.Button("Salvar em CSV", Save), Pad(Ui.Button("Copiar resumo", Copy), 8, 0, 0, 0)); DockPanel.SetDock(act, Dock.Right);
        var bar = new DockPanel { LastChildFill = false, Margin = new(0, 16, 0, 16) };
        bar.Children.Add(act); bar.Children.Add(_tabs);
        _summary = Pad(Ui.Columns((1, _left), (0, Ui.VRule()), (1, _right)), 0, 16, 0, 12);
        _table.Opened += r => { if (r.Tag is int d) { W.Set(Period.Days(Date(d), Date(d))); W.Go("Visão geral"); } };
        _table.SizeChanged += (_, e) => { if (e.NewSize.Width < 900 != _narrow) { _narrow = !_narrow; Dispatcher.BeginInvoke(Draw); } };
        _daily = Ui.Rows((1, _table), (0, _total));
        _daily.Visibility = Visibility.Collapsed;
        var body = new Grid(); body.Children.Add(_summary); body.Children.Add(_daily);
        Fill(Ui.Rows((0, bar), (0, Ui.Rule()), (1, body)));
    }
    private static DateTime Date(int d) => new(d / 10000, d / 100 % 100, d % 100);
    public override void Tab(string t) => Ui.Pick(_tabs, t);

    private void Switch(string what)
    {
        _what = what;
        (_summary.Visibility, _daily.Visibility) = what == "Resumo" ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        _done.Text = "";
        if (_v is { } v) Show(v);
    }

    private static List<(string Name, string Value)> Facts(View v)
    {
        var s = v.Sum;
        List<(string, string)> l =
        [
            ("Período", v.Name + (v.Sel is { } x ? $", {v.Clock(x.From)} a {v.Clock(x.To)}" : "")), ("Ligado", Time.Ms(s.OnMs)), ("Com alguém usando", Time.Ms(s.InputMs + s.PresentMs)), ("Sem ninguém", Time.Ms(s.AwayMs)), ("Jogos na frente", Time.Ms(s.GameMs)),
            ("Energia medida, CPU + GPU", Time.Kwh(v.Kwh)), ("Custo estimado", View.Cost(v.Kwh)), ("Potência média", Time.N(s.AvgW) + " W"), ("Download", Time.Bytes(s.RxB)), ("Upload", Time.Bytes(s.TxB)),
            ("CPU, média e máxima", $"{Time.N(s.CpuPct)} % e {Time.N(s.CpuPctMax)} %"), ("Memória, média e máxima", $"{Time.N(s.RamMib / 1024, 1)} GB e {Time.N(s.RamMaxMib / 1024, 1)} GB"),
            ("Placa de vídeo, máxima", Say.C(s.GpuCMax)), ("SSD, máxima", Say.C(s.NvmeCMax)), ("Avisos e incidentes", v.Events.Count(e => e.Severity >= 1).ToString()), ("Cobertura", Time.N(s.Coverage * 100, 1) + " %"),
        ];
        if (v.WholePc is { } pc) l.Insert(7, ("PC inteiro, estimado", $"{Time.Kwh(pc)} · {View.Cost(pc)}"));
        return l;
    }

    public override async void Show(View v)
    {
        _v = v;
        if (_what == "Dia a dia")
        {
            var seq = ++_seq;
            DayRow[] d = [];
            if (!await W.Ask(async p => d = await p.AskAsync<DayRow[]>(Op.Days, new RangeRequest(v.From, v.To))) || seq != _seq) return;
            _days = d;
            Draw();
            _total.Text = d.Length == 0 ? "Nenhum dia gravado neste período." : d.Length == 1 ? "1 dia gravado. Escolha um período maior para comparar dias." : $"Média de {d.Length} dias: {Time.Ms((long)d.Average(x => x.UseMs))} em uso, {Time.Kwh(d.Average(x => x.CpuKwh + x.GpuKwh))} e {Time.Bytes(d.Average(x => (double)x.RxB + x.TxB))} por dia. Duplo clique ou Enter abre o dia.";
            return;
        }
        var now = ++_seq; _heat = [];
        _left.Children.Clear(); _right.Children.Clear();
        _left.Children.Add(Pad(Ui.Head("Resumo"), 0, 0, 0, 8));
        if (v.Empty) _left.Children.Add(Ui.Text("O Lastro não tem medidas deste período.", ink: "Ink2"));
        else foreach (var (n, t) in Facts(v)) _left.Children.Add(Ui.Fact(n, t));
        _right.Children.Add(Pad(Ui.Head("Aplicativos mais usados"), 0, 0, 0, 8));
        foreach (var a in v.Apps.Where(a => a.FgMs > 0).OrderByDescending(a => a.FgMs).Take(6)) _right.Children.Add(Ui.Fact(a.Name, Time.Ms(a.FgMs)));
        if (!v.Apps.Any(a => a.FgMs > 0)) _right.Children.Add(Ui.Text("Nenhum em primeiro plano neste período", ink: "Ink2"));
        _right.Children.Add(Pad(Ui.Head("Mudanças no sistema"), 0, 24, 0, 8));
        var changes = Changes(v.Changes);
        foreach (var c in changes.Take(6)) _right.Children.Add(Ui.Fact(c.Text, Day(c.C.UtcHi)));
        if (v.Changes.Length == 0) _right.Children.Add(Ui.Text("Nenhuma neste período", ink: "Ink2"));
        if (changes.Length > 6) _right.Children.Add(Pad(Ui.Link($"Ver as {changes.Length} mudanças", () => W.Go("Saúde do sistema", "Mudanças no sistema")), -7, 8, 0, 0));
        if (await Say.Heat(W, v.Sel?.From ?? v.From, v.Sel?.To ?? v.To) is not { Facts.Count: > 0 } h || now != _seq) return;
        (_heat, _heatHead) = (h.Facts, h.Simulated ? "Temperaturas, máxima e média (simuladas)" : "Temperaturas, máxima e média");
        _right.Children.Insert(0, Pad(Ui.Head(_heatHead), 0, 0, 0, 8)); var at = 1;
        foreach (var (n, t) in _heat) _right.Children.Insert(at++, Ui.Fact(n, t));
        _right.Children.Insert(at, new FrameworkElement { Height = 24 });
    }

    private void Draw()
    {
        static Cell T(long ms) => new(ms < 1000 ? "–" : Time.Ms(ms), ms);
        // Na janela estreita saem ausência e upload. O CSV leva tudo
        _table.Show(_narrow ? SlimCols : DayCols, _days.Select(x =>
        {
            var k = x.CpuKwh + x.GpuKwh;
            Cell[] c = [new(x.Today ? "Hoje" : Date(x.Date).ToString(Time.F("ddd, d MMM"), Time.Pt), x.Date, "Ink"), T(x.OnMs), T(x.UseMs), T(x.AwayMs), T(x.GameMs), new(Time.Kwh(k), k), new(View.Cost(k), k), new(Time.Bytes(x.RxB), x.RxB), new(Time.Bytes(x.TxB), x.TxB), new(Say.C(x.GpuCMax), x.GpuCMax)];
            return new Row(x.Date, _narrow ? [.. c.Where((_, i) => i is not (3 or 8))] : c);
        }), 0);
    }

    private void Copy()
    {
        if (_v is not { } v) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine, Facts(v).Select(f => $"{Lang.Show(f.Name)}: {Lang.Show(f.Value)}").Concat(_heat.Count == 0 ? [] : [Lang.Show(_heatHead), .. _heat.Select(f => $"{Lang.Show(f.Name)}: {Lang.Show(f.Text)}")]))); _done.Text = "Resumo copiado"; }
        catch (System.Runtime.InteropServices.ExternalException) { _done.Text = "A área de transferência está ocupada. Tente de novo"; }
    }

    private void Save()
    {
        if (_v is not { } v) return;
        var daily = _what == "Dia a dia";
        var d = new Microsoft.Win32.SaveFileDialog { FileName = $"lastro-{(daily ? "dias-" : "")}{Time.Local(v.From):yyyy-MM-dd}.csv", Filter = "CSV|*.csv" };
        if (d.ShowDialog(W) != true) return;
        var b = new StringBuilder();
        static string F(double? x) => x is { } y && !double.IsNaN(y) ? y.ToString("0.###", Time.Pt) : "";
        if (daily)
        {
            b.Append("dia;ligado_h;em_uso_h;sem_ninguem_h;jogos_h;cpu_kwh;gpu_kwh;custo;download_gb;upload_gb;gpu_c_max\r\n");
            foreach (var x in _days) b.Append(Date(x.Date).ToString("yyyy-MM-dd")).Append(';').AppendJoin(';', new double?[] { x.OnMs / 3.6e6, x.UseMs / 3.6e6, x.AwayMs / 3.6e6, x.GameMs / 3.6e6, x.CpuKwh, x.GpuKwh, (x.CpuKwh + x.GpuKwh) * UserPrefs.Now.Tariff, x.RxB / 1e9, x.TxB / 1e9, x.GpuCMax }.Select(F)).Append("\r\n");
        }
        else
        {
            b.Append("hora;cpu_gpu_w;cpu_w;gpu_w;download_mbps;upload_mbps;gpu_c;ssd_c;cpu_pct;gpu_pct;memoria_gb;memoria_video_gb;ventoinha_pct;disco_leitura_mbs;disco_gravacao_mbs\r\n");
            var s = v.S;
            for (var i = 0; i < s.N; i++)
                b.Append(Time.Local(v.From + (long)i * s.StepS * 1000).ToString("yyyy-MM-dd HH:mm:ss")).Append(';').AppendJoin(';', new[] { s.SumW, s.CpuW, s.GpuW, s.Rx, s.Tx, s.GpuC, s.NvmeC, s.CpuPct, s.GpuPct, s.RamGb, s.VramGb, s.FanPct, s.DiskReadMb, s.DiskWriteMb }.Select(c => F(c[i]))).Append("\r\n");
        }
        try { File.WriteAllText(d.FileName, b.ToString(), new UTF8Encoding(true)); _done.Text = "Salvo em " + Path.GetFileName(d.FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _done.Text = "Não deu para salvar: " + e.Message; }
    }
}
