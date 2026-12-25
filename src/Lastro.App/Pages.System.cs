using System.IO;
using System.Windows;
using System.Windows.Controls;
using Lastro.Contracts;

namespace Lastro.App;

internal sealed class HardwarePage : Page
{
    private static readonly string[] Views = ["Geral", "Processador", "Placa de vídeo", "Memória", "Discos", "Este PC"];
    internal static double Ram => Machine.Sample ? Machine.Laptop ? 16 : 32 : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0;
    private readonly ContentControl _top = new() { Focusable = false }, _low = new() { Focusable = false };
    private readonly Dictionary<string, ChartBlock> _charts = [];
    private readonly StackPanel _side = new(), _tabs;
    private readonly Cores _cores = new();
    private readonly Dictionary<string, TextBlock> _now = [];
    private readonly Grid _body;
    private readonly StackPanel _pc = new() { Margin = new(0, 4, 0, 12) };
    private Fact[]? _facts;
    private string _what = Views[0];
    private View? _v;
    public override double Least => 656;
    public override Need Needs => Need.None;
    public override bool WantsCores => true;

    public HardwarePage(MainWindow w) : base(w)
    {
        _tabs = Pad(Ui.Tabs("Componente", Views, _what, t => { _what = t; if (_v is { } v) Show(v); }), 0, 4, 0, 12);
        _side.Children.Add(Ui.Head("Agora"));
        _side.Children.Add(Pad(Ui.Text("Uso de cada processador lógico", 12.5, ink: "Ink2"), 0, 2, 0, 12));
        _side.Children.Add(_cores);
        _side.Children.Add(Pad(Ui.Rule(), 0, 12, 0, 0));
        foreach (var n in new[] { "Clock da CPU", "Clock da GPU", "Ventoinha da GPU", "Memória em uso", "Memória de vídeo", "Memória reservada", "Disco, leitura", "Disco, gravação", "Conexão de rede" })
        {
            var d = new DockPanel { Height = Ui.FactHeight - 1 };
            var t = _now[n] = Ui.Text("–", ink: "Ink2"); t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Right);
            var k = Ui.Text(n); k.VerticalAlignment = VerticalAlignment.Center;
            d.Children.Add(t); d.Children.Add(k);
            _side.Children.Add(d); _side.Children.Add(Ui.Rule());
        }
        var charts = Ui.Rows((1, Pad(_top, 0, 0, 0, 12)), (0, Ui.Rule()), (1, Pad(_low, 0, 14, 0, 0)));
        _body = Ui.Columns((2.2, charts), (0, Ui.VRule()), (1, _side)); _body.ColumnDefinitions[2].MinWidth = 236; _body.Margin = new(0, 0, 0, 12);
        var pc = new Grid { Children = { _pc } }; pc.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MaxWidth = 760 });
        var body = new Grid(); body.Children.Add(_body); body.Children.Add(pc);
        Fill(Ui.Rows((0, _tabs), (1, body)));
    }
    public override void Tab(string t) => Ui.Pick(_tabs, t);

    public override void Live(LiveReply? l)
    {
        static string G(double? mib) => mib is { } m ? Time.N(m / 1024, 1) + " GB" : "–";
        _now["Memória em uso"].Text = $"{G(l?.RamMib)} de {Time.N(Ram)} GB";
        _cores.Show(l?.Cores);
        _now["Clock da CPU"].Text = l?.CpuGhz is { } ghz ? Time.N(ghz, 2) + " GHz" : "–";
        _now["Clock da GPU"].Text = l?.GpuMhz is { } mhz ? Time.N(mhz) + " MHz" : "–";
        _now["Ventoinha da GPU"].Text = l?.GpuFan is { } f ? f == 0 ? "Parada" : $"{f} %" : "–";
        _now["Memória de vídeo"].Text = G(l?.VramMib);
        _now["Memória reservada"].Text = G(l?.CommitMib);
        _now["Disco, leitura"].Text = l?.DiskReadMb is { } r ? View.Speed(r) + " MB/s" : "–";
        _now["Disco, gravação"].Text = l?.DiskWriteMb is { } wr ? View.Speed(wr) + " MB/s" : "–";
        _now["Conexão de rede"].Text = l?.LinkMbps is { } lk ? lk >= 1000 ? Time.N(lk / 1000.0, 1) + " Gbit/s" : $"{lk} Mbit/s" : "–";
    }

    private ChartBlock Chart(string title, string sub, string unit, double? max = null)
    {
        if (_charts.TryGetValue(title, out var b)) return b;
        var c = new TimeChart { Unit = unit, FixedMax = max };
        c.Selected += W.Select;
        return _charts[title] = new(title, sub, c);
    }

    public override async void Show(View v)
    {
        _v = v;
        var s = v.Sum;
        (_body.Visibility, _pc.Visibility) = _what == "Este PC" ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
        // O gráfico de uso da CPU serve a duas abas: sai de um lugar antes de entrar no outro
        (_top.Content, _low.Content) = (null, null);
        void Put(ContentControl at, ChartBlock b, string caption, params Line[] l) { at.Content = b; b.Show(v, l); b.Caption.Text = caption; }
        var gaps = v.Gaps();
        string Top(double? x, string unit, string rest) => x is { } t ? $"Máximo {Time.N(t, unit == "GB" ? 1 : 0)} {unit} · {rest}" : gaps;
        var use = Chart("Uso do processador", "Por cento de todos os núcleos", "%", 100);
        Line cpu = new("Processador", "ACpu", v.S.CpuPct);
        switch (_what)
        {
            case "Processador":
                Put(_top, use, Top(s.CpuPctMax, "%", $"média {Time.N(s.CpuPct)} %"), cpu);
                Put(_low, Chart("Potência do processador", "Watts, pelo contador do próprio processador", "W"), Top(s.CpuWMax, "W", "a temperatura fica em Temperaturas"), new Line("Processador", "ACpu", v.S.CpuW));
                break;
            case "Placa de vídeo":
                Put(_top, Chart("Uso da placa de vídeo", "Por cento", "%", 100), Limits(s, gaps), new("Uso", "AGpu", v.S.GpuPct), new("Ventoinha", "AFan", v.S.FanPct, true));
                Put(_low, Chart("Memória de vídeo", "GB em uso na placa", "GB"), Top(s.VramMaxMib / 1024, "GB", gaps), new Line("Memória de vídeo", "AGpu", v.S.VramGb));
                break;
            case "Memória":
                Put(_top, Chart("Memória em uso", "GB de memória física", "GB", Math.Ceiling(Ram / 8) * 8), Top(s.RamMaxMib / 1024, "GB", $"média {Time.N(s.RamMib / 1024, 1)} GB"), new Line("Memória", "AMem", v.S.RamGb));
                Put(_low, use, s.CommitMaxMib is { } cm ? $"A memória reservada chegou a {Time.N(cm / 1024, 1)} GB. Ela inclui o que os programas pediram e ainda não usaram." : gaps, cpu);
                break;
            case "Discos":
                Put(_top, Chart("Leitura e gravação", "MB por segundo, todos os discos somados", "MB/s"), gaps, new("Leitura", "ADisk", v.S.DiskReadMb), new(Lang.English ? "Writing" : "Gravação", "ADisk2", v.S.DiskWriteMb));
                Put(_low, Chart("Temperatura do SSD", Say.Degrees, Say.CUnit), s.NvmeCMax is { } mx ? $"Máximo {Say.C(mx)} entre os SSDs" : gaps, new Line("SSD", "ADisk", Say.DegreesOf(v.S.NvmeC)));
                break;
            default:
                Put(_top, Chart("Temperatura", Say.Degrees, Say.CUnit), s.GpuCMax is { } g ? $"Placa de vídeo chegou a {Say.C(g)}. A do processador e as de cada peça ficam em Temperaturas." : gaps, new("Placa de vídeo", "AGpu", Say.DegreesOf(v.S.GpuC)), new("SSD", "ADisk", Say.DegreesOf(v.S.NvmeC)));
                Put(_low, Chart("Uso", "Por cento da capacidade", "%", 100), gaps, new("Placa de vídeo", "AGpu", v.S.GpuPct), cpu);
                break;
        }
        if (_what != "Este PC" || _facts is not null || !await W.Ask(async p => _facts = await p.AskAsync<Fact[]>(Op.Inventory))) return;
        _pc.Children.Clear();
        _pc.Children.Add(Pad(Ui.Head("Este PC"), 0, 0, 0, 6));
        foreach (var (name, value) in Pc(_facts!)) _pc.Children.Add(Ui.Fact(name, value));
        _pc.Children.Add(Pad(Ui.Link("Ver o que mudou", () => W.Go("Saúde do sistema", "Mudanças no sistema")), -7, 8, 0, 0));
    }

    private static string Limits(SummaryReply s, string gaps)
    {
        if (s.GpuPct is null) return gaps;
        var l = new List<string>();
        if (s.ThermalLimitMs >= 1000) l.Add("limitada pela temperatura por " + Time.Ms(s.ThermalLimitMs));
        if (s.PowerLimitMs is null && l.Count == 0) return $"Uso médio {Time.N(s.GpuPct)} % · não foi limitada por temperatura. O limite de potência não foi medido em parte do período";
        if (s.PowerLimitMs >= 1000) l.Add("no limite de potência por " + Time.Ms(s.PowerLimitMs));
        return $"Uso médio {Time.N(s.GpuPct)} % · " + (l.Count > 0 ? string.Join(" · ", l) : "não foi limitada por temperatura nem por potência");
    }

    private static IEnumerable<(string, string)> Pc(Fact[] f)
    {
        string? V(string k) => f.FirstOrDefault(x => x.Key == k)?.Value.Trim();
        string? With(string k, params (string Key, string Text)[] more) => V(k) is { } a ? a + string.Concat(more.Where(m => V(m.Key) is not null).Select(m => ", " + m.Text.Replace("#", V(m.Key)))) : null;
        (string, string?)[] l =
        [
            ("Processador", With("cpu/nome", ("cpu/nucleos", "# processadores lógicos"))), ("Placa de vídeo", With("gpu/nome", ("gpu/vram", "#"), ("gpu/limite", "limite de #"))), ("Driver de vídeo", V("gpu/driver")),
            ("Memória", With("ram/gb")?.ToString() + " GB"), ("Discos", V("disco/lista")), ("Placa-mãe", With("placa/nome", ("placa/bios", "BIOS #"))), ("Windows", With("windows/versao", ("windows/build", "compilação #")) ?? V("windows/build")),
        ];
        return l.Where(x => !string.IsNullOrWhiteSpace(x.Item2)).Select(x => (x.Item1, x.Item2!));
    }
}

internal sealed class StoragePage : Page
{
    private static readonly Col[] Cols = [new("Quando", false, 130), new("Evento", false), new("Detalhe", false)];
    private static readonly Col[] DiskCols = [new("Disco", false), new("Agora", true, 70), new("Máxima", true, 76), new("Lido", true, 82), new("Gravado", true, 82), new("Ocupado", true, 78), new("Vida usada", true, 88), new("Horas ligado", true, 100), new("Gravado na vida", true, 122)];
    private readonly StackPanel _volumes = new();
    private readonly Ranking _apps;
    private readonly Table _events = new(), _disks = new();
    private readonly TextBlock _none = Ui.Text("", ink: "Ink2"), _note = Ui.Text("", 12, ink: "Ink2", margin: new(0, 6, 0, 14), wrap: true);
    private static int Drives => DriveInfo.GetDrives().Count(d => d is { DriveType: DriveType.Fixed, IsReady: true });
    public override double Least => 520 + 46 * Drives;
    public override Need Needs => Need.Apps | Need.Events;

    public StoragePage(MainWindow w) : base(w)
    {
        _apps = new("Quem mais leu e gravou", [Rankings[4], Rankings[3]], Ui.Link("Ver aplicativos", () => w.Go("Aplicativos")));
        _disks.Height = 120;
        var top = Ui.Columns((1.5, Ui.Stack(Pad(Ui.Head("Espaço"), 0, 4, 0, 12), _volumes)), (0, Ui.VRule()), (1, _apps)); top.Margin = new(0, 16, 0, 16);
        Fill(Ui.Rows((0, top), (0, Ui.Rule()), (0, Pad(Ui.Head("Discos"), 0, 14, 0, 4)), (0, _disks), (0, _note), (0, Ui.Rule()), (0, Pad(Ui.Head("Avisos de disco no período"), 0, 14, 0, 4)), (0, _none), (1, _events)));
        Volumes([]);
    }

    public override async void Show(View v)
    {
        _apps.Show(v.Apps);
        var ev = v.Events.Where(e => e.Kind is "sata_reset" or "disk_error" or "nvme_error").ToArray();
        _none.Text = ev.Length == 0 ? $"Nenhum aviso. Período: {v.Name}." : "";
        _none.Visibility = ev.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _events.Visibility = ev.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        _events.Show(Cols, ev.Select(e => new Row(e.Id, new(Day(e.UtcMs), e.UtcMs), new(e.Title, e.Title, "Ink"), new(e.Detail, e.Detail))), 0);
        DisksReply? r = null;
        if (!await W.Ask(async p => r = await p.AskAsync<DisksReply>(Op.Disks, new RangeRequest(v.Sel?.From ?? v.From, v.Sel?.To ?? v.To))) || r is null) return;
        Volumes(r.Volumes);
        // Os discos SATA só respondem ao componente de sensores: a temperatura deles vem do histórico térmico
        Dictionary<string, (double? Now, double? Max)> heat = [];
        if (r.Disks.Any(d => d.TempC is null))
            await W.Ask(async p =>
            {
                var s = (await p.AskAsync<ThermalLive>(Op.ThermalLive)).Sensors.Where(x => x is { Kind: Lastro.Core.Thermal.SensorKind.Temperature, Present: true } && r.Disks.Any(d => d.TempC is null && d.Name == x.Hardware)).DistinctBy(x => x.Hardware).ToArray();
                if (s.Length == 0) return;
                var st = await p.AskAsync<SensorStat[]>(Op.ThermalStats, new ThermalStatsRequest([.. s.Select(x => x.Id)], v.Sel?.From ?? v.From, v.Sel?.To ?? v.To));
                foreach (var x in s) heat[x.Hardware] = (x.Value, st.FirstOrDefault(y => y.Id == x.Id)?.Max);
            });
        var disks = r.Disks.Select(d => d.TempC is null && heat.TryGetValue(d.Name, out var c) ? d with { TempC = c.Now, TempMaxC = d.TempMaxC ?? c.Max } : d).ToArray();
        static Cell N(double? x, string unit, int digits = 0, string ink = "Ink2") => new(x is { } y ? Time.N(y, digits) + unit : "–", x, ink);
        static Cell B(double? x) => new(x is { } y ? Time.Bytes(y) : "–", x);
        _disks.Height = 34 + 28 * Math.Max(1, r.Disks.Length);
        _disks.Show(DiskCols, disks.Select(d => new Row(d.Id, new(d.Name, d.Name, "Ink"), new(Say.C(d.TempC), d.TempC), new(Say.C(d.TempMaxC), d.TempMaxC), B(d.ReadKib * 1024.0), B(d.WriteKib * 1024.0), N(d.BusyPct, " %", 1), N(d.WearPct, " %", 0, d.WearPct >= 80 ? "Warn" : "Ink2"), N(d.PowerHours, " h"), B(d.WrittenB))));
        var bad = r.Disks.Where(d => d.MediaErrors > 0).Select(d => $"{d.Name}: {d.MediaErrors} erros de mídia").ToArray();
        _note.SetResourceReference(TextBlock.ForegroundProperty, bad.Length > 0 ? "Warn" : "Ink2");
        _note.Text = bad.Length > 0 ? string.Join(" · ", bad) : "Lido, gravado e ocupado são do período. Vida usada, horas e gravado na vida são o que o próprio SSD informa. Nos discos SATA o Lastro lê só a temperatura.";
    }

    private void Volumes(VolumeRow[] past)
    {
        _volumes.Children.Clear();
        var list = Machine.Sample ? Samples.Volumes : [.. DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).Select(d => (d.Name[..2], d.VolumeLabel, d.TotalFreeSpace, d.TotalSize))];
        foreach (var (letter, label, left, size) in list)
        {
            var used = 1 - (double)left / size;
            // Compara com a amostra mais antiga dos últimos 31 dias
            var old = past.FirstOrDefault(p => p.Name == letter);
            var diff = old is { BeforeFreeB: { } b } ? b - left : 0;
            var trend = old?.BeforeDate is { } date && Math.Abs(diff) >= 1_000_000_000 ? $" · {(diff > 0 ? "+" : "−")}{Time.Bytes(Math.Abs(diff))} em uso desde {date % 100:00}/{date / 100 % 100:00}" : "";
            var row = new DockPanel { Margin = new(0, 0, 0, 7) };
            var free = Ui.Text($"{Time.Bytes(left)} livres de {Time.Bytes(size)}{trend}", ink: "Ink2"); DockPanel.SetDock(free, Dock.Right);
            row.Children.Add(free); row.Children.Add(Ui.Text($"{(label.Length > 0 ? label : "Disco")} ({letter})"));
            var fill = new Border { CornerRadius = new(3) }; fill.SetResourceReference(Border.BackgroundProperty, used > .9 ? "Warn" : "ADisk");
            var bar = Ui.Columns((Math.Max(.001, used), fill), (Math.Max(.001, 1 - used), new Border()));
            var track = new Border { Height = 8, CornerRadius = new(3), Child = bar, Margin = new(0, 0, 0, 14) }; track.SetResourceReference(Border.BackgroundProperty, "Back");
            _volumes.Children.Add(row); _volumes.Children.Add(track);
        }
    }
}
