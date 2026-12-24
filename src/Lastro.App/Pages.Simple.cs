using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.App;

/// <summary>Simples ou completo. Fica num arquivo próprio porque o ícone da bandeja regrava as preferências e perderia um campo que não conhece.</summary>
internal static class Mode
{
    private static readonly string Mark = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "modo-completo");
    public static bool Full { get; private set; } = Environment.GetCommandLineArgs() is var a && (a.Contains("--completo") || !a.Contains("--simples") && File.Exists(Mark));
    public static bool Set(bool full)
    {
        try
        {
            if (full) { Directory.CreateDirectory(Path.GetDirectoryName(Mark)!); File.WriteAllText(Mark, ""); } else File.Delete(Mark);
            Full = full;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Tela do modo simples: uma coluna que rola, com o mais importante em cima e o avançado numa linha no fim.</summary>
internal abstract class SimplePage : Page
{
    protected readonly StackPanel Body = new() { MaxWidth = 1120, HorizontalAlignment = HorizontalAlignment.Stretch };
    public override double Least => 300;
    public override Need Needs => Need.None;
    private readonly ScrollViewer _view;
    /// <param name="wide">Telas com gráfico usam a janela inteira. As de texto param antes, para a linha não ficar comprida.</param>
    protected SimplePage(MainWindow w, bool wide = true) : base(w)
    {
        var column = new Grid { Margin = new(0, 12, 0, 16) };
        column.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MaxWidth = wide ? 2000 : 1120 });
        Body.MaxWidth = double.PositiveInfinity; Body.VerticalAlignment = VerticalAlignment.Top; column.Children.Add(Body);
        Fill(_view = new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new(0, 0, -16, 0), Padding = new(0, 0, 16, 0) });
    }
    public override void Show(View v) { }

    /// <summary>Os gráficos crescem até a tela ficar cheia, e encolhem até o mínimo antes de ela rolar.</summary>
    protected void Elastic(Func<IReadOnlyList<Spark>> all, Func<int> rows, double min, double max)
    {
        void Fit()
        {
            if (_view.ActualHeight <= 0 || all() is not { Count: > 0 } l) return;
            var now = l[0].Height; var next = Math.Floor(Math.Clamp(now + (_view.ActualHeight - 30 - Body.ActualHeight) / Math.Max(1, rows()), min, max));
            if (Math.Abs(next - now) >= 2) foreach (var s in l) s.Height = next;
        }
        _view.SizeChanged += (_, _) => Fit(); Body.SizeChanged += (_, _) => Fit();
    }
    protected static int Rows(Cards c) => (c.Children.Count + Math.Max(1, c.Columns) - 1) / Math.Max(1, c.Columns);
    /// <summary>Nome da área com a cor dela ao lado.</summary>
    protected static StackPanel Area(string name, string ink, double size = 14)
    {
        var dot = new Border { Width = 10, Height = 10, CornerRadius = new(3), Margin = new(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center }; dot.SetResourceReference(Border.BackgroundProperty, ink);
        return new() { Orientation = Orientation.Horizontal, Children = { dot, Ui.Text(name, size, ink: size > 14 ? "Ink" : "Ink2") } };
    }
    /// <summary>Teto do gráfico de temperatura: o começo de "muito quente" e um pouco mais.</summary>
    protected static Spark Warmth(string name, Part p, string ink, double height = 64) => new($"{name}, temperatura nos últimos 10 minutos", ink, v => Say.C(v), height) { Min = 20, Max = ComfortScale.Of(p).VeryHot + 5, Mark = (ComfortScale.Of(p).Hot, "quente") };
    protected static string InkOf(Part p) => p switch { Part.Cpu => "ACpu", Part.Gpu => "AGpu", Part.Memory => "AMem", Part.Disk => "ADisk", _ => "ATime" };
    /// <summary>Caixa com borda. É o único recipiente do modo simples.</summary>
    protected static Border Box(UIElement child, Thickness margin = default)
    {
        var b = new Border { CornerRadius = new(6), BorderThickness = new(1), Padding = new(18, 14, 18, 16), Margin = margin, Child = child };
        b.SetResourceReference(Border.BorderBrushProperty, "Edge");
        return b;
    }
    protected static TextBlock Title(string s) => Ui.Text(s, 17, margin: new(0, 24, 0, 10));
    /// <summary>Sem o ícone ao lado do relógio, ninguém conta tempo de uso nem dá nome aos programas da pessoa. A falta aparece, com o caminho para resolver.</summary>
    protected static FrameworkElement Blind()
    {
        var open = Ui.Button("Ver no Windows", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })?.Dispose(), "Abrir os aplicativos de inicialização do Windows. Ligue o Lastro para o ícone abrir sozinho");
        open.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(open, Dock.Right);
        var t = Ui.Text("", 13.5, ink: "Warn", wrap: true); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(0, 0, 16, 0);
        return new DockPanel { Children = { open, t }, Margin = new(0, 0, 0, 20), Visibility = Visibility.Collapsed };
    }
    protected static void Blind(FrameworkElement box, View v)
    {
        box.Visibility = v.Sum.AgentLostMs >= 600_000 ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)((DockPanel)box).Children[1]).Text = $"O ícone do Lastro ficou fechado por {Time.Ms(v.Sum.AgentLostMs)}. Nesse tempo faltam o seu uso e o nome dos programas.";
    }
    protected static TextBlock Soft(string s, double top = 0) => Ui.Text(s, 13.5, ink: "Ink2", margin: new(0, top, 0, 0), wrap: true);
    /// <summary>Linha do fim da tela: o que é avançado, e o botão que leva lá.</summary>
    protected FrameworkElement More(string what, string page, string? tab = null)
    {
        var d = new DockPanel { Margin = new(0, 26, 0, 0) };
        var go = Ui.Button("Opções avançadas", () => W.Go(page, tab, true)); (go.Margin, go.VerticalAlignment) = (new(16, 0, 0, 0), VerticalAlignment.Center); DockPanel.SetDock(go, Dock.Right);
        AutomationProperties.SetName(go, "Opções avançadas: " + what);
        var t = Soft(what); t.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(go); d.Children.Add(t);
        return Ui.Stack(new FrameworkElement { Height = 0 }, d);
    }
    /// <summary>Barra de 0 a 1 sobre um trilho.</summary>
    protected static Border Bar(double part, string ink, double height = 8)
    {
        part = double.IsFinite(part) ? Math.Clamp(part, 0, 1) : 0;
        var fill = new Border { CornerRadius = new(height / 2) }; fill.SetResourceReference(Border.BackgroundProperty, ink);
        var track = new Border { Height = height, CornerRadius = new(height / 2), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Columns((Math.Max(.0001, part), fill), (Math.Max(.0001, 1 - part), new Border())) };
        track.SetResourceReference(Border.BackgroundProperty, "Back");
        return track;
    }
    /// <summary>Nome, barra e valor. Serve para comparar programas.</summary>
    protected static FrameworkElement Ranked(string name, double part, string value, string ink)
    {
        var g = new Grid { Height = 38 };
        foreach (var x in new GridLength[] { new(1.3, GridUnitType.Star), new(1.3, GridUnitType.Star), new(84) }) g.ColumnDefinitions.Add(new() { Width = x });
        var n = Ui.Text(name, 14); (n.VerticalAlignment, n.ToolTip, n.Margin) = (VerticalAlignment.Center, name, new(0, 0, 12, 0));
        var v = Ui.Text(value, 13.5, ink: "Ink2"); (v.VerticalAlignment, v.HorizontalAlignment) = (VerticalAlignment.Center, HorizontalAlignment.Right);
        var b = Bar(part, ink); SetColumn(b, 1); SetColumn(v, 2);
        g.Children.Add(n); g.Children.Add(b); g.Children.Add(v);
        return Ui.Stack(g, Ui.Rule());
    }
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MsMpEng"] = "Antivírus do Windows", ["MpDefenderCoreService"] = "Antivírus do Windows", ["audiodg"] = "Som do Windows", ["WmiPrvSE"] = "Serviços do Windows", ["Gerenciador de janelas do Windows"] = "Janelas do Windows", ["Desktop Window Manager"] = "Janelas do Windows",
        ["Lastro.Agent"] = "Lastro", ["Lastro.Sensores"] = "Lastro", ["Lastro.Service"] = "Lastro", ["Lastro.Overlay"] = "Lastro",
    };
    private const string Nobody = "Não identificado";
    /// <summary>Os maiores, com nome que se entende. O que não tem programa vai para uma frase no fim, sem sumir da conta.</summary>
    protected static void Rank(StackPanel to, IEnumerable<(string Name, long V)> all, Func<long, string> text, string ink, string none, long least)
    {
        to.Children.Clear();
        var l = all.Select(x => (Name: Known.GetValueOrDefault(Plain(x.Name), Plain(x.Name)), x.V)).GroupBy(x => x.Name).Select(g => (Name: g.Key, V: g.Sum(x => x.V))).ToArray();
        var top = l.Where(x => x.Name != Nobody && x.V >= least).OrderByDescending(x => x.V).Take(10).ToArray();
        foreach (var x in top) to.Children.Add(Ranked(x.Name, (double)x.V / top[0].V, text(x.V), ink));
        var rest = l.Where(x => x.Name == Nobody).Sum(x => x.V);
        if (rest >= least && rest > 0) to.Children.Add(Soft($"Mais {text(rest)} sem programa identificado.", 10));
        if (to.Children.Count == 0) to.Children.Add(Soft(none));
    }
    /// <summary>Peças que a pessoa conhece pelo nome, com o sensor que melhor fala por cada uma. O resto fica em Opções avançadas.</summary>
    protected static List<(string Name, string Model, Part Part, SensorRow S)> Pieces(ThermalLive? h)
    {
        var l = new List<(string, string, Part, SensorRow)>();
        var t = (h?.Sensors ?? []).Where(s => s is { Kind: SensorKind.Temperature, Present: true, Hidden: false }).ToArray();
        if (t.Where(s => SensorGroup.Of(s.Key) == "cpu").OrderByDescending(s => s.Name.Contains("Tctl", StringComparison.Ordinal)).FirstOrDefault() is { } cpu)
            // O sensor do próprio processador pode atrasar. A placa-mãe mede a mesma peça por outro caminho, e a tela diz de onde veio
            l.Add(cpu.Value is null && t.FirstOrDefault(s => s.Name == Lastro.Core.Thermal.Nct6687.CpuName && s.Value is not null) is { } spare
                ? ("Processador", "Pelo sensor da placa-mãe", Part.Cpu, cpu with { Value = spare.Value, Why = spare.Why, AgeMs = spare.AgeMs }) : ("Processador", cpu.Hardware, Part.Cpu, cpu));
        // A temperatura do chip vem primeiro. A da memória dela e o ponto mais quente têm outra faixa
        if (t.Where(s => SensorGroup.Of(s.Key) == "gpu" && !s.Name.Contains("Memória", StringComparison.Ordinal) && !s.Name.Contains("quente", StringComparison.Ordinal)).OrderByDescending(s => s.Key.StartsWith("nvml:", StringComparison.Ordinal)).FirstOrDefault() is { } gpu) l.Add(("Placa de vídeo", gpu.Hardware, Part.Gpu, gpu));
        var ram = t.Where(s => s.Key.Contains("dimm", StringComparison.OrdinalIgnoreCase) || s.Key.Contains("spd", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (ram.Where(s => s.Value is not null).MaxBy(s => s.Value) is { } hot) l.Add(("Memória RAM", ram.Length > 1 ? "O pente mais quente" : hot.Hardware, Part.Memory, hot));
        if (t.FirstOrDefault(s => s.Name == "Placa-mãe") is { } board) l.Add(("Placa-mãe", board.Hardware, Part.Board, board));
        foreach (var d in t.Where(s => SensorGroup.Of(s.Key) == "nvme").GroupBy(s => s.Hardware).Select(g => g.First())) l.Add((d.Key.StartsWith("nvme", StringComparison.Ordinal) || d.Hardware.Contains("SSD", StringComparison.OrdinalIgnoreCase) ? "SSD" : "Disco", d.Hardware, Part.Disk, d));
        return l;
    }
    protected static (string Word, string Ink) Word(Part p, double? c) => ComfortScale.Of(p, c) switch { Comfort.Normal => ("Normal", "Acc"), Comfort.Hot => ("Quente", "Warn"), Comfort.VeryHot => ("Muito quente", "Crit"), _ => ("Sem leitura", "Ink2") };
    /// <summary>Quem decide a velocidade das ventoinhas agora, em palavras.</summary>
    protected static (string Who, string Ink) Boss(ThermalLive h) =>
        h.Controls.Any(c => c.Mode == ChannelState.Fault) ? ("Precisa de atenção", "Crit") : FansHome.Ours(h) > 0 ? ("O Lastro cuida delas", "Acc") : FansHome.Rival(h) is { } r ? ($"O {r} cuida delas", "Ink2") : ("O próprio PC cuida delas", "Ink2");
}

/// <summary>Início: está tudo bem? E os números que qualquer pessoa entende.</summary>
internal sealed class StartPage : SimplePage
{
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3);
    private readonly StackPanel _todo = new();
    private readonly Dictionary<string, (TextBlock Value, TextBlock Sub, Button Box, Spark Chart)> _cards = [];
    private View? _v; private LiveReply? _l; private ThermalLive? _h;
    private string _said = "";
    public override Need Needs => Need.Events;

    public StartPage(MainWindow w) : base(w)
    {
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        var cards = new Cards(even: true) { Margin = new(0, 22, -12, 0) };
        void Card(string name, Spark chart, string ink, Action go)
        {
            TextBlock value = Ui.Text("–", 28, margin: new(0, 4, 0, 2)), sub = Soft("");
            var b = Ui.Button(Ui.Stack(Area(name, ink), value, sub, chart), go); chart.Margin = new(0, 10, 0, 0);
            (b.Height, b.MinHeight, b.Padding, b.Margin, b.HorizontalContentAlignment, b.VerticalContentAlignment) = (double.NaN, 126, new(18, 14, 18, 14), new(0, 0, 12, 12), HorizontalAlignment.Stretch, VerticalAlignment.Top);
            AutomationProperties.SetName(b, name);
            _cards[name] = (value, sub, b, chart); cards.Children.Add(b);
        }
        static string Mb(double v) => $"{View.Speed(v)} MB/s"; static string Mbps(double v) => $"{View.Speed(v)} Mbps";
        Card("Processador", Warmth("Processador", Part.Cpu, "ACpu"), "ACpu", () => W.Go("Temperaturas")); Card("Placa de vídeo", Warmth("Placa de vídeo", Part.Gpu, "AGpu"), "AGpu", () => W.Go("Temperaturas"));
        Card("Ventoinhas", new("Ventoinha mais rápida nos últimos 10 minutos", "AFan", v => Time.N(v) + " RPM") { Least = 1500 }, "AFan", () => W.Go("Ventoinhas"));
        Card("Memória", new("Memória em uso nos últimos 10 minutos", "AMem", v => Time.N(v, 1) + " GB") { Max = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0 }, "AMem", () => W.Go("Aplicativos"));
        Card("Disco", new("Leitura e gravação nos últimos 10 minutos", "ADisk", Mb) { Least = 5 }, "ADisk", () => W.Go("Armazenamento"));
        Card("Internet", new("Internet nos últimos 10 minutos", "ANet", Mbps) { Least = 2, Ink2 = "ANet2", NameA = "Baixando ", NameB = "enviando " }, "ANet", () => W.Go("Rede"));
        Card("Energia", new("Potência do processador e da placa de vídeo no período", "APower", v => Time.N(v) + " W") { Least = 50 }, "APower", () => W.Go("Energia"));
        Card("Tempo de uso", new("Uso do PC ao longo do período", "ATime", v => Time.Ms((long)(v * 60_000)) + " de uso"), "ATime", () => W.Go("Relatórios"));
        foreach (var x in new UIElement[] { _title, _sub, _todo, cards }) Body.Children.Add(x);
        Body.Children.Add(Soft("Gráficos dos últimos 10 minutos. Em ventoinhas, vale a mais rápida. Os de energia e tempo de uso são do período escrito no cartão. A energia soma processador e placa de vídeo, não o PC inteiro.", 6));
        Elastic(() => [.. _cards.Values.Select(c => c.Chart)], () => Rows(cards), 48, 220);
        Say_();
    }
    private void Put(string card, string value, string sub, string ink = "Ink2")
    {
        var c = _cards[card];
        (c.Value.Text, c.Sub.Text) = (value, sub); c.Sub.SetResourceReference(TextBlock.ForegroundProperty, ink);
        AutomationProperties.SetHelpText(c.Box, $"{value}. {sub}");
    }

    public override void Show(View v)
    {
        _v = v;
        Put("Tempo de uso", Time.Ms(v.Sum.InputMs + v.Sum.PresentMs), v.Sum.AgentLostMs >= 600_000 ? $"{v.Name}. Faltam {Time.Ms(v.Sum.AgentLostMs)} sem medida" : $"{v.Name}. PC ligado por {Time.Ms(v.Sum.OnMs)}", v.Sum.AgentLostMs >= 600_000 ? "Warn" : "Ink2");
        Put("Energia", View.Cost(v.Kwh), $"{v.Name}. {Time.Kwh(v.Kwh)}");
        _cards["Tempo de uso"].Chart.Use(v.S); _cards["Energia"].Chart.Curve(v.S.FromUtcMs, v.S.StepS, v.S.SumW);
        Say_();
    }
    public override void Calm(ThermalLive? h) { _h = h; if (_l is not null) Live(_l); else Say_(); }
    public override void Live(LiveReply? l)
    {
        _l = l;
        Put("Internet", l?.RxMbit is { } r ? $"{View.Speed(r)} Mbps" : "–", l?.TxMbit is { } t ? $"Baixando agora. Enviando {View.Speed(t)}" : "Sem leitura");
        var total = _h?.Simulated == true ? 32 : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0;
        Put("Memória", l?.RamMib is { } m ? $"{m / 1024.0 / total * 100:0} % em uso" : "–", l?.RamMib is { } g ? $"{Time.N(g / 1024.0, 1)} de {Time.N(total)} GB" : "Sem leitura");
        _cards["Memória"].Chart.Now("ram"); _cards["Internet"].Chart.Now("rx", "tx"); _cards["Disco"].Chart.Now("disk");
        Say_();
    }

    private void Say_()
    {
        List<(string Text, string Link, Action Go)> todo = [];
        var parts = Pieces(_h);
        foreach (var (card, part, use) in new[] { ("Processador", Part.Cpu, _l?.CpuPct), ("Placa de vídeo", Part.Gpu, _l?.GpuPct) })
        {
            var c = parts.FirstOrDefault(x => x.Part == part).S?.Value ?? (part == Part.Gpu ? _l?.GpuC : null);
            var (word, ink) = Word(part, c); if (parts.FirstOrDefault(x => x.Part == part).S is { } from) _cards[card].Chart.Now(Trails.Key(from));
            Put(card, Say.C(c), $"{word}{(use is { } u ? $". Usando {u:0} % da capacidade" : "")}", ink == "Acc" ? "Ink2" : ink);
        }
        foreach (var x in parts.Where(x => ComfortScale.Of(x.Part, x.S.Value) == Comfort.VeryHot)) todo.Add(($"{x.Name} muito quente: {Say.C(x.S.Value)}", "Ver temperaturas", () => W.Go("Temperaturas")));
        if (_h is { } h)
        {
            var (who, ink) = Boss(h);
            var top = h.Sensors.Where(s => s is { Kind: SensorKind.Rpm, Present: true, Hidden: false, Value: not null }).MaxBy(s => s.Value)?.Value;
            Put("Ventoinhas", top is { } r ? r == 0 ? "Paradas" : Time.N(r) + " RPM" : "–", who, ink); _cards["Ventoinhas"].Chart.Now(Trails.Fans);
            foreach (var c in h.Controls.Where(c => c.Mode == ChannelState.Fault)) todo.Add(($"{Say.Control(c)} precisa de atenção", "Ver ventoinhas", () => W.Go("Ventoinhas")));
            foreach (var a in h.Alerts.Where(a => !a.Silenced)) todo.Add((a.Text, "Ver alertas", () => W.Go("Temperaturas", "Alertas")));
        }
        else Put("Ventoinhas", "–", "Sem leitura");
        long free = 0, all = 0;
        // Com a placa simulada, disco e memória também são de exemplo: nada na tela é deste PC
        foreach (var d in _h?.Simulated == true ? Sample : Drives())
        {
            free += d.Free; all += d.Total;
            if (d.Free < d.Total * .1) todo.Add(($"{d.Name} está quase cheio: restam {Time.Bytes(d.Free)}", "Ver discos", () => W.Go("Armazenamento")));
        }
        Put("Disco", all > 0 ? Time.Bytes(free) + " livres" : "–", _l is { DiskReadMb: { } rd, DiskWriteMb: { } wr } ? $"Lendo e gravando {View.Speed(rd + wr)} MB/s agora" : all > 0 ? $"De {Time.Bytes(all)}, em todos os discos" : "Sem leitura");
        Machine.WatchDisks();
        foreach (var s in Machine.SickDisks) todo.Add((s, "Ver discos", () => W.Go("Peças")));
        if (_v is { } v)
        {
            if (v.Status.Paused) todo.Add(("A gravação do histórico está pausada", "Configurações", () => W.Go("Configurações")));
            var bad = v.Events.Where(e => e.Severity >= 1 && Worth(e)).ToArray();
            if (bad.Length > 0) todo.Add(($"{(bad.Length == 1 ? "1 aviso do Windows" : $"{bad.Length} avisos do Windows")} ({v.Name.ToLower(Time.Pt)})", "Ver o que foi", () => W.Go("Relatórios")));
        }
        var blind = _l is null && _h is null;
        _title.Text = blind ? "Esperando as leituras" : todo.Count == 0 ? "Tudo certo com o seu PC" : todo.Count == 1 ? "1 coisa para você ver" : $"{todo.Count} coisas para você ver";
        _sub.Text = blind ? "O gravador ainda não respondeu." : todo.Count > 0 ? "" : parts.Any(x => ComfortScale.Of(x.Part, x.S.Value) == Comfort.Hot) ? "Nenhum aviso. Uma peça está quente, o que é comum com jogo ou trabalho pesado." : parts.Any(x => x.S.Value is not null) ? "Nenhum aviso, temperaturas normais e espaço livre nos discos." : "Nenhum aviso. As temperaturas estão sem leitura agora.";
        _sub.Visibility = _sub.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var said = string.Join('\n', todo.Select(x => x.Text)); if (said == _said) return; // o botão com foco não some a cada leitura
        _said = said; _todo.Children.Clear();
        foreach (var (text, link, go) in todo.Take(5))
        {
            var d = new DockPanel { Margin = new(0, 8, 0, 8) };
            var b = Ui.Button(link, go); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
            var t = Ui.Text(text, 14.5, wrap: true); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t);
            _todo.Children.Add(d); _todo.Children.Add(Ui.Rule());
        }
        _todo.Margin = new(0, todo.Count > 0 ? 8 : 0, 0, 0);
    }
    private static readonly (string Name, long Free, long Total)[] Sample = [("Disco de exemplo", 1_240_000_000_000, 2_000_000_000_000)];
    private static (long At, (string Name, long Free, long Total)[] All) _drives = (long.MinValue / 2, []);
    /// <summary>Lido no máximo uma vez por minuto: perguntar a cada leitura acordaria um disco parado.</summary>
    private static (string Name, long Free, long Total)[] Drives()
    {
        if (Environment.TickCount64 - _drives.At < 60_000) return _drives.All;
        try { _drives = (Environment.TickCount64, [.. DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).Select(d => ($"{(d.VolumeLabel.Length > 0 ? d.VolumeLabel : "Disco")} ({d.Name[..2]})", d.TotalFreeSpace, d.TotalSize))]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _drives = (Environment.TickCount64, []); }
        return _drives.All;
    }
}

/// <summary>Ventoinhas no modo simples: quem cuida delas, em que modo, e quanto cada uma gira. Curvas, sensores e limites ficam em Opções avançadas.</summary>
internal sealed class FansHome : SimplePage
{
    /// <summary>Começo do identificador dos modos prontos. Cada um é um perfil só, com versões.</summary>
    public const string Model = "modelo-";
    private sealed record Choice(string Id, string Name, string Note, StarterKind? Kind, ProfileRow? Row);
    private static readonly (string Id, string Name, string Note, StarterKind Kind)[] Ready =
    [
        ("silencioso", "Silencioso", "Menos barulho. Acelera quando o PC esquenta.", StarterKind.Quiet), ("equilibrado", "Equilibrado", "Meio-termo entre barulho e temperatura.", StarterKind.Balanced),
        ("refrigerado", "Refrigerado", "PC mais frio, com mais barulho.", StarterKind.Cool),
    ];
    private const string Auto = "auto";
    private readonly TextBlock _title = Ui.Text("", 26), _sub = Soft("", 3), _plan = Ui.Text("", 14.5, wrap: true), _why = Soft("", 3), _done = Ui.Text("", 13.5, ink: "Acc", margin: new(0, 8, 0, 0), wrap: true);
    private readonly Button _back, _use;
    private readonly Cards _modes = new(212, true), _fans = new(264, true);
    private readonly Border _confirm;
    private readonly List<Action> _live = []; private readonly List<Spark> _sparks = [];
    private readonly Dictionary<int, ThermalProfile> _known = [];
    private ThermalLive? _h; private Inventory? _inv; private ProfileRow[] _rows = [];
    private string? _pick; private string _drawn = "", _drawnFans = "";
    private bool _busy, _loading;
    public override bool WantsHeat => true;

    public FansHome(MainWindow w) : base(w)
    {
        _back = Ui.Button("Voltar ao automático", Release, "As ventoinhas voltam a obedecer à placa-mãe e à placa de vídeo");
        (_back.VerticalAlignment, _back.Margin) = (VerticalAlignment.Center, new(16, 0, 0, 0)); DockPanel.SetDock(_back, Dock.Right);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite); AutomationProperties.SetLiveSetting(_done, AutomationLiveSetting.Polite);
        _use = Ui.Button("Usar este modo", () => _ = Use(), style: "Main"); (_use.VerticalAlignment, _use.Margin, _use.Height, _use.Padding) = (VerticalAlignment.Center, new(20, 0, 0, 0), 38, new(18, 0, 18, 0)); DockPanel.SetDock(_use, Dock.Right);
        _confirm = Box(new DockPanel { Children = { _use, Ui.Stack(_plan, _why) } }, new(0, 2, 0, 0));
        _confirm.SetResourceReference(Border.BackgroundProperty, "Back");
        foreach (var x in new UIElement[]
        {
            new DockPanel { Children = { _back, Ui.Stack(_title, _sub) } }, _done, Title("Como você quer as ventoinhas?"), _modes, _confirm, Title("Suas ventoinhas agora"), _fans, Soft("Gráficos dos últimos 10 minutos.", 2),
            More("Curvas, velocidade fixa, sensores, limites e calibração de cada ventoinha.", "Ventoinhas"),
        }) Body.Children.Add(x);
        _done.Visibility = _confirm.Visibility = _back.Visibility = Visibility.Collapsed;
        _title.Text = "Esperando as leituras";
        Elastic(() => _sparks, () => Rows(_fans), 48, 180);
    }

    internal static int Ours(ThermalLive h) => h.Controls.Count(c => c.Mode is ChannelState.Manual or ChannelState.Curve or ChannelState.Armed or ChannelState.Releasing);
    /// <summary>Outro programa aberto que comanda ventoinhas. O gravador diz o nome dele.</summary>
    internal static string? Rival(ThermalLive h) => h.Control is { } c && c.IndexOf(" está aberto", StringComparison.Ordinal) is > 2 and var i && c.StartsWith("O ", StringComparison.Ordinal) ? c[2..i] : null;

    public override void Show(View v) => _ = Reload();
    private async Task Reload()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            ProfileRow[] rows = []; Inventory? inv = null;
            if (!await W.Ask(async p => { rows = await p.AskAsync<ProfileRow[]>(Op.ProfileList); inv = await p.AskAsync<Inventory>(Op.ThermalInventory); })) return;
            (_rows, _inv) = (rows, inv);
            foreach (var r in Own().Where(r => !_known.ContainsKey(r.Revision)))
            {
                string? j = null;
                if (!await W.Ask(async p => j = await p.AskAsync<string>(Op.ProfileGet, new RevisionRequest(r.Revision)))) return;
                try { _known[r.Revision] = ThermalProfile.FromJson(j!); } catch (InvalidDataException) { /* só não ganha prévia */ }
            }
        }
        finally { _loading = false; }
        Draw();
    }
    public override void Heat(ThermalLive? h)
    {
        var first = _h is null || h is not null && (h.Epoch != _h.Epoch || h.Profile != _h.Profile);
        _h = h;
        if (first && h is not null) _ = Reload();
        Draw();
    }

    // Quais modos existem -------------------------------------------------------------------------
    /// <summary>Um cartão por perfil da pessoa: a versão em uso ou a mais nova.</summary>
    private IEnumerable<ProfileRow> Own() => _rows.Where(r => !r.Profile.StartsWith(Model, StringComparison.Ordinal)).GroupBy(r => r.Profile).Select(g => g.FirstOrDefault(InUse) ?? g.MaxBy(r => r.Revision)!).OrderByDescending(InUse).ThenByDescending(r => r.Revision).Take(3);
    private bool InUse(ProfileRow r) => _h?.Profile == r.Revision;
    private List<Choice> Choices() =>
    [
        new(Auto, "Automático do PC", "A placa-mãe e a placa de vídeo decidem sozinhas.", null, null),
        .. Ready.Select(r => new Choice(r.Id, r.Name, r.Note, r.Kind, _rows.FirstOrDefault(x => x.Profile == Model + r.Id && InUse(x)))),
        .. Own().Select(r => new Choice("p" + r.Profile, r.Name, r.Origin == "import" ? "Com as curvas que você trouxe de outro programa." : "Feito por você em Opções avançadas.", null, r)),
    ];
    private bool On(Choice c) => _h is { } h && (c.Id == Auto ? Ours(h) == 0 && Rival(h) is null : c.Row is { } r && InUse(r) && Ours(h) > 0);
    /// <summary>Com outro programa no comando, o impedimento é da hora, não da peça: a prévia continua valendo.</summary>
    private Inventory Pc => _inv! with { Controls = [.. _inv!.Controls.Select(c => c with { Blocked = _h?.Control is not null ? null : _h?.Controls.FirstOrDefault(r => r.Key == c.Key)?.Blocked })] };
    private ThermalProfile? ProfileOf(Choice c) => _inv is null ? null : c.Kind is { } k ? Starter.Make(Pc, k, Model + c.Id) : c.Row is { } r ? _known.GetValueOrDefault(r.Revision) : null;

    // Desenho ----------------------------------------------------------------------------------------
    private void Draw()
    {
        Status();
        var choices = Choices();
        if (_pick is not null && (choices.All(c => c.Id != _pick) || On(choices.First(c => c.Id == _pick)))) _pick = null;
        var key = string.Join('|', choices.Select(c => $"{c.Id}:{c.Name}:{On(c)}")) + "/" + _pick + "/" + (_h is null);
        if (key != _drawn)
        {
            _drawn = key;
            var focus = _modes.Children.OfType<Button>().FirstOrDefault(b => b.IsKeyboardFocused)?.Tag;
            _modes.Children.Clear();
            foreach (var c in choices) _modes.Children.Add(ModeCard(c));
            if (_rows.All(r => r.Origin != "import") && OtherCurves.Current() is not null)
                _modes.Children.Add(Tile("fc", "Trazer de outro programa", "Usa as curvas e os nomes que você já configurou lá.", null, false, () => { W.Go("Ventoinhas", null, true); if (W.Shown is FansPage f) f.BringCurves(); }));
            if (focus is not null) _modes.Children.OfType<Button>().FirstOrDefault(b => focus.Equals(b.Tag))?.Focus();
        }
        Confirm(choices.FirstOrDefault(c => c.Id == _pick));
        Fans();
    }
    private void Status()
    {
        string title, sub; var ink = "Ink"; var back = false;
        if (_h is not { } h) (title, sub) = ("Sem leitura das ventoinhas agora", "Esta tela volta sozinha quando o gravador responder.");
        else if (h.Controls.FirstOrDefault(c => c.Mode == ChannelState.Fault) is { } bad) (title, sub, ink, back) = ($"{Say.Control(bad)} precisa de atenção", bad.Note ?? "A ventoinha não respondeu como esperado.", "Crit", true);
        else if (Ours(h) is > 0 and var n) (title, sub, back) = ("O Lastro está cuidando das ventoinhas", $"Modo {_rows.FirstOrDefault(InUse)?.Name ?? "manual"}, em {n} de {h.Controls.Length}. Se algo falhar, elas aceleram ou voltam ao automático.", true);
        else if (Rival(h) is { } other) (title, sub) = ($"O {other} está cuidando das ventoinhas", $"Dois programas não podem mandar ao mesmo tempo. Para usar um modo do Lastro, feche o {other} primeiro.");
        else if (h.Control is { } why) (title, sub) = ("O próprio PC está cuidando das ventoinhas", $"Por enquanto o Lastro só mostra os números. {why}.");
        else (title, sub) = ("O próprio PC está cuidando das ventoinhas", "Está bom assim. Se quiser mudar, escolha um modo abaixo.");
        if (h_Simulated) sub = "Placa simulada, nada aqui é deste PC. " + sub;
        (_title.Text, _sub.Text) = (title, sub); _title.SetResourceReference(TextBlock.ForegroundProperty, ink);
        _back.Visibility = back ? Visibility.Visible : Visibility.Collapsed;
    }
    private bool h_Simulated => _h?.Simulated == true;

    private Button ModeCard(Choice c) => Tile(c.Id, c.Name, c.Note, On(c) ? "Em uso" : _pick == c.Id ? "Escolhido" : null, On(c) || _pick == c.Id, () => { _pick = On(c) || _pick == c.Id ? null : c.Id; Told(null); Draw(); });
    private static Button Tile(string id, string name, string note, string? tag, bool strong, Action go)
    {
        var top = new DockPanel();
        if (tag is not null) { var t = Ui.Text(tag, 12.5, true, "Acc", new(8, 0, 0, 0)); t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Right); top.Children.Add(t); }
        var n = Ui.Text(name, 16, wrap: true); top.Children.Add(n);
        var b = Ui.Button(Ui.Stack(top, Ui.Text(note, 13, ink: "Ink2", margin: new(0, 4, 0, 0), wrap: true)), go);
        (b.Tag, b.Height, b.MinHeight, b.Padding, b.Margin, b.HorizontalContentAlignment, b.VerticalContentAlignment) = (id, double.NaN, 88, new(16, 13, 16, 13), new(0, 0, 12, 12), HorizontalAlignment.Stretch, VerticalAlignment.Top);
        if (strong) { b.SetResourceReference(BackgroundProperty, "Sel"); b.SetResourceReference(Control.BorderBrushProperty, "Ctl"); }
        AutomationProperties.SetName(b, $"{name}. {note}"); AutomationProperties.SetItemStatus(b, tag ?? "");
        return b;
    }

    private double? Read(string key) => _h?.Sensors.FirstOrDefault(s => s.Key == key)?.Value;
    private void Confirm(Choice? c)
    {
        _confirm.Visibility = c is null ? Visibility.Collapsed : Visibility.Visible;
        if (c is null || _h is not { } h) return;
        var p = ProfileOf(c);
        var ours = (p?.Channels ?? []).Where(x => x.Mode != ChannelMode.Firmware).ToArray();
        string? no = _busy ? "Um instante…" : null;
        if (c.Id == Auto) _plan.Text = Rival(h) is { } r ? $"Quando o {r} fechar, as ventoinhas já voltam ao automático do PC." : "As ventoinhas voltam a obedecer à placa-mãe e à placa de vídeo.";
        else if (p is null || ours.Length == 0) { _plan.Text = $"{c.Name} não pode ser usado agora."; no ??= _inv is null ? "Lendo as peças deste PC." : c.Kind is not null ? "Falta a temperatura do processador ou um medidor de rotação." : "Este perfil não comanda nenhuma ventoinha."; }
        else
        {
            var ask = ours.Select(x => Preview.Pct(p, Read, x)).OfType<double>().ToArray();
            _plan.Text = ask.Length == 0 ? $"{c.Name} cuida de {Count(ours.Length)}." : ask.Max() - ask.Min() < 1 ? $"{c.Name} cuida de {Count(ours.Length)}. Neste momento, pediria {ask.Max():0} % da velocidade." : $"{c.Name} cuida de {Count(ours.Length)}. Neste momento, pediria de {ask.Min():0} % a {ask.Max():0} % da velocidade.";
        }
        if (c.Id != Auto && Rival(h) is { } other) no ??= $"Para usar, feche o {other} primeiro.";
        else if (c.Id != Auto && h.Control is { } why) no ??= why + ".";
        if (c.Id == Auto && Rival(h) is { } x2) no ??= $"Quem manda agora é o {x2}.";
        _use.IsEnabled = no is null;
        _why.Text = no ?? (c.Id == Auto ? "Você pode escolher outro modo quando quiser." : "Se uma leitura falhar ou o PC esquentar demais, elas aceleram ou voltam ao automático.");
        static string Count(int n) => n == 1 ? "1 ventoinha" : $"{n} ventoinhas";
    }

    private void Fans()
    {
        if (_h is not { } h) return;
        SensorRow? Named(ControlRow c) => h.Sensors.FirstOrDefault(s => s.Id == c.NameId);
        // Conector vazio não é ventoinha: sem medidor, só aparece em Opções avançadas
        var shown = Arrangement.Ordered(h.Controls.Where(c => c.Rpm is not null && Named(c)?.Hidden != true).OrderByDescending(c => Named(c)?.Favorite == true).ThenBy(Say.Control), UserPrefs.Now.FanOrder, c => c.Key).ToArray();
        var key = string.Join('|', shown.Select(c => c.Key + Say.Control(c)));
        if (key != _drawnFans)
        {
            _drawnFans = key; _live.Clear(); _sparks.Clear(); _fans.Children.Clear();
            if (shown.Length == 0) _fans.Children.Add(Soft("Nenhuma ventoinha com medidor de rotação foi encontrada."));
            foreach (var c in shown)
            {
                TextBlock rpm = Ui.Text("–", 24, margin: new(0, 4, 0, 2)), sub = Soft(""); var name = Say.Control(c);
                var top = new DockPanel { Margin = new(0, 0, -10, 0) };
                Button edit = null!; edit = Ui.Button(Ui.Icon("\uE70F", 13), () => Rename(edit, c.Key), $"Mudar o nome de {name}", "Bare"); (edit.Width, edit.Height, edit.Padding) = (32, 28, new(0)); DockPanel.SetDock(edit, Dock.Right);
                var n = Ui.Text(name, 14.5); (n.ToolTip, n.VerticalAlignment) = (name, VerticalAlignment.Center); top.Children.Add(edit); top.Children.Add(n);
                var chart = new Spark($"{name}, rotação nos últimos 10 minutos", "AFan", v => Time.N(v) + " RPM", _sparks.FirstOrDefault()?.Height ?? 64) { Least = 800, Margin = new(0, 10, 0, 0) }; _sparks.Add(chart);
                var meter = h.Sensors.FirstOrDefault(s => s.Key == c.Rpm);
                _fans.Children.Add(Box(Ui.Stack(top, rpm, sub, chart), new(0, 0, 12, 12)));
                _live.Add(() =>
                {
                    var r = _h?.Controls.FirstOrDefault(x => x.Key == c.Key);
                    if (meter is not null) chart.Now(Trails.Key(meter));
                    rpm.Text = r?.RpmNow is { } v ? v == 0 ? "Parada" : Time.N(v) + " RPM" : "–";
                    var asks = Choices().FirstOrDefault(x => x.Id == _pick) is { } pick && ProfileOf(pick) is { } p && p.Channels.FirstOrDefault(x => x.Control == c.Key) is { } ch ? Preview.Pct(p, Read, ch) : null;
                    sub.Text = r is null ? "Sem leitura" : r.Mode == ChannelState.Fault ? r.Note ?? "Não respondeu" : r.RpmNow == 0 && SensorGroup.Of(c.Key) == "gpu" ? "Fica parada com a placa fria"
                        : r.DutyPct is not { } d ? "Velocidade não informada" : asks is { } y ? $"Agora {d:0} %, neste modo {y:0} %" : $"{d:0} % da velocidade";
                    sub.SetResourceReference(TextBlock.ForegroundProperty, r?.Mode == ChannelState.Fault ? "Crit" : "Ink2");
                });
            }
        }
        foreach (var f in _live) f();
    }

    // Ações -------------------------------------------------------------------------------------------
    private void Rename(UIElement at, string key)
    {
        if (_h?.Controls.FirstOrDefault(c => c.Key == key) is not { NameId: { } id } || _h.Sensors.FirstOrDefault(s => s.Id == id) is not { } s) { Told("Esta ventoinha não aceita outro nome.", "Ink2"); return; }
        Parts.Prompt(at, "Nome desta ventoinha. Vazio volta ao original", s.Alias ?? "", "Salvar", async n => { if (await W.Ask(p => p.AskAsync<bool>(Op.SensorEdit, new SensorEditRequest(s.Id, n.Length == 0 ? null : n, s.Favorite, s.Hidden)))) Told("Nome salvo."); });
    }
    private void Told(string? s, string ink = "Acc") { _done.Text = s ?? ""; _done.SetResourceReference(TextBlock.ForegroundProperty, ink); _done.Visibility = s is null ? Visibility.Collapsed : Visibility.Visible; }
    private async void Release()
    {
        if (!await W.Ask(p => p.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(null)))) { Told("O pedido não foi aceito. Tente de novo.", "Crit"); return; }
        _pick = null; Told("Pedido feito. As ventoinhas estão voltando ao automático do PC."); await Reload();
    }
    /// <summary>O botão é a confirmação: a faixa acima dele já disse o que vai acontecer e o que protege o PC.</summary>
    private async Task Use()
    {
        if (_busy || Choices().FirstOrDefault(c => c.Id == _pick) is not { } c) return;
        if (c.Id == Auto) { Release(); return; }
        _busy = true; Told(null); Draw();
        string? fail = null;
        try
        {
            // As peças de agora, não as de quando a tela abriu
            var ok = await W.Ask(async p => _inv = await p.AskAsync<Inventory>(Op.ThermalInventory));
            if (!ok || ProfileOf(c) is not { } profile) fail = "Não deu para montar este modo agora.";
            else
            {
                var json = profile.ToJson(); int? revision = c.Row?.Revision; ProfileCheck? check = null;
                if (c.Kind is not null)
                {
                    revision = null;
                    // Modelo igual ao já guardado não vira versão nova
                    if (_rows.Where(r => r.Profile == Model + c.Id).MaxBy(r => r.Revision) is { } old) await W.Ask(async p => { if (ThermalProfile.FromJson(await p.AskAsync<string>(Op.ProfileGet, new RevisionRequest(old.Revision))).ToJson() == json) revision = old.Revision; });
                }
                if (!await W.Ask(async p => check = await p.AskAsync<ProfileCheck>(Op.ProfileCheck, json))) fail = "O gravador não respondeu.";
                else if (check!.Issues.FirstOrDefault(i => i.Fatal) is { } bad) fail = $"Este modo não pode ser usado: {bad.Text}";
                else
                {
                    if (revision is null && await W.Ask(async p => check = await p.AskAsync<ProfileCheck>(Op.ProfileSave, new ProfileSave(json, "user")))) revision = check!.Revision;
                    if (revision is not { } r || !await W.Ask(p => p.AskAsync<bool>(Op.ProfileActivate, new RevisionRequest(r)))) fail = "O modo não foi ligado. As ventoinhas continuam como estavam.";
                }
            }
        }
        finally { _busy = false; }
        if (fail is null) { _pick = null; Told($"{c.Name} ligado."); } else Told(fail, "Crit");
        await Reload();
    }

    // Só para a captura de conferência
    internal void Choose(string id) { _pick = id; Draw(); }
    internal Task Apply() => Use();
}

/// <summary>Temperaturas no modo simples: cada peça, uma palavra e a máxima do período.</summary>
internal sealed class HeatHome : SimplePage
{
    private readonly TextBlock _title = Ui.Text("Esperando as leituras", 26), _sub = Soft("", 3);
    private readonly Cards _list = new(264, true) { Margin = new(0, 20, -12, 0) }; private readonly List<Spark> _sparks = [];
    private readonly ChartBlock _chart;
    private readonly List<Action> _live = [];
    private ThermalLive? _h; private View? _v; private Dictionary<long, SensorStat> _max = [];
    private string _drawn = ""; private int _seq;
    public override bool WantsHeat => true;

    public HeatHome(MainWindow w) : base(w)
    {
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        _chart = new("Como foi", "", new TimeChart { Unit = Say.CUnit }) { Height = 260, Margin = new(0, 24, 0, 0) };
        foreach (var x in new UIElement[] { _title, _sub, _list, Soft("Gráficos dos últimos 10 minutos. A linha tracejada marca onde a peça passa a estar quente.", 2), _chart, More("Todos os sensores, alertas e comparações.", "Temperaturas") }) Body.Children.Add(x);
        Elastic(() => _sparks, () => Rows(_list), 76, 180);
    }
    public override void Heat(ThermalLive? h)
    {
        var first = _h is null && h is not null; _h = h;
        Draw();
        if (first && _v is { } v) Show(v);
    }
    public override async void Show(View v)
    {
        _v = v; _chart.Title = $"Como foi, {v.Name.ToLower(Time.Pt)}";
        var seq = ++_seq; var parts = Pieces(_h); if (parts.Count == 0) return;
        SensorStat[] st = []; ThermalSeriesReply? s = null;
        var lines = parts.Where(x => x.Part is Part.Cpu or Part.Gpu).ToArray();
        if (!await W.Ask(async p =>
        {
            st = await p.AskAsync<SensorStat[]>(Op.ThermalStats, new ThermalStatsRequest([.. parts.Select(x => x.S.Id)], v.From, v.To));
            if (lines.Length > 0) s = await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([.. lines.Select(x => x.S.Id)], v.From, v.S.StepS, v.S.N));
        }) || seq != _seq) return;
        _max = st.ToDictionary(x => x.Id);
        _chart.Show(v, [.. lines.Select(x => s?.Lines.FirstOrDefault(l => l.Id == x.S.Id) is { } l ? new Line(x.Name, InkOf(x.Part), Say.DegreesOf(SensorLine.Unpack(l.Mean))) : null).OfType<Line>()]);
        Draw();
    }

    private void Draw()
    {
        var parts = Pieces(_h);
        var state = parts.Select(x => (x.Name, C: ComfortScale.Of(x.Part, x.S.Value))).ToArray();
        string Names(Comfort c) => string.Join(", ", state.Where(x => x.C == c).Select(x => x.Name).Distinct());
        var worst = state.Max(x => x.C);
        (_title.Text, _sub.Text) = worst switch
        {
            Comfort.VeryHot => ($"Muito quente: {Names(Comfort.VeryHot)}", "Vale fechar o que estiver pesado e conferir se as ventoinhas estão girando."),
            Comfort.Hot => ($"Quente: {Names(Comfort.Hot)}", "Comum com jogo ou trabalho pesado. Com o PC parado, vale conferir as ventoinhas."),
            Comfort.Normal => ("Temperaturas normais", "Todas as peças lidas agora estão em uma faixa tranquila."),
            _ => ("Sem leitura das temperaturas agora", "Esta tela volta sozinha quando o gravador responder."),
        };
        _title.SetResourceReference(TextBlock.ForegroundProperty, worst == Comfort.VeryHot ? "Crit" : "Ink");
        var key = string.Join('|', parts.Select(x => x.S.Id));
        if (key != _drawn)
        {
            _drawn = key; _live.Clear(); _list.Children.Clear();
            _sparks.Clear();
            foreach (var x in parts)
            {
                TextBlock now = Ui.Text("–", 26), word = Ui.Text("", 14, margin: new(10, 0, 0, 4)), max = Soft(""); word.VerticalAlignment = VerticalAlignment.Bottom;
                var model = Ui.Text(x.Model, 12.5, ink: "Ink2", margin: new(18, 1, 0, 2)); model.ToolTip = x.Model;
                var chart = Warmth(x.Name, x.Part, InkOf(x.Part), _sparks.FirstOrDefault()?.Height ?? 64); chart.Margin = new(0, 10, 0, 0); _sparks.Add(chart);
                _list.Children.Add(Box(Ui.Stack(Area(x.Name, InkOf(x.Part), 15), model, new StackPanel { Orientation = Orientation.Horizontal, Children = { now, word } }, max, chart), new(0, 0, 12, 12)));
                var (part, id) = (x.Part, x.S.Id);
                _live.Add(() =>
                {
                    var s = _h?.Sensors.FirstOrDefault(s => s.Id == id); var (w, ink) = Word(part, s?.Value);
                    (now.Text, word.Text) = (Say.C(s?.Value), w); word.SetResourceReference(TextBlock.ForegroundProperty, ink);
                    max.Text = _max.GetValueOrDefault(id) is { } m ? $"Máxima de {Say.C(m.Max)}, {_v!.Name.ToLower(Time.Pt)}" : "Máxima sem leitura";
                    if (s is not null) chart.Now(Trails.Key(s));
                });
            }
        }
        foreach (var f in _live) f();
    }
}

/// <summary>Internet no modo simples: velocidade de agora, quanto passou e quem usou.</summary>
internal sealed class NetHome : SimplePage
{
    private readonly TextBlock _down = Ui.Text("–", 32), _up = Ui.Text("–", 32), _total = Ui.Text("–", 32), _totalSub = Soft(""), _scale = Soft("Últimos 10 minutos.", 6), _note = Soft("", 8), _head = Title("Quem usou a internet");
    private readonly Spark _now = new("Internet nos últimos 10 minutos", "ANet", v => View.Speed(v) + " Mbps", 150) { Least = 2, Ink2 = "ANet2", NameA = "Baixando ", NameB = "enviando ", Margin = new(0, 16, 0, 0) };
    private readonly ChartBlock _past = new("Como foi", "Megabits por segundo", new TimeChart { Unit = "Mbps" }) { Height = 250, Margin = new(0, 28, 0, 0) };
    private readonly StackPanel _list = new();
    public override Need Needs => Need.Net;
    public NetHome(MainWindow w) : base(w)
    {
        var top = Ui.Columns((1, Ui.Stack(Area("Baixando agora", "ANet"), _down)), (1, Ui.Stack(Area("Enviando agora", "ANet2"), _up)), (1.3, Ui.Stack(_totalSub, _total))); top.Margin = new(0, 4, 0, 0);
        foreach (var x in new UIElement[] { top, _now, _scale, _head, _list, _note, Go_("Bloquear a internet de um programa", "Bloquear internet"), _past, More("Destinos, trechos e a comparação com o contador do Windows.", "Rede") }) Body.Children.Add(x);
    }
    private Button Go_(string text, string page) { var b = Ui.Button(text, () => W.Go(page)); (b.HorizontalAlignment, b.Margin) = (HorizontalAlignment.Left, new(0, 16, 0, 0)); return b; }
    public override void Live(LiveReply? l) { (_down.Text, _up.Text) = (l?.RxMbit is { } r ? View.Speed(r) + " Mbps" : "–", l?.TxMbit is { } t ? View.Speed(t) + " Mbps" : "–"); _now.Now("rx", "tx"); var top = Trails.Of("rx").Where(p => float.IsFinite(p.V)).Select(p => (double)p.V).DefaultIfEmpty(double.NaN).Max(); _scale.Text = double.IsFinite(top) ? $"Últimos 10 minutos. Maior velocidade baixando: {View.Speed(top)} Mbps." : "Últimos 10 minutos."; }
    public override void Show(View v)
    {
        _total.Text = Time.Bytes(v.Sum.RxB + v.Sum.TxB);
        _totalSub.Text = $"{v.Name}: {Time.Bytes(v.Sum.RxB)} baixados e {Time.Bytes(v.Sum.TxB)} enviados"; _past.Title = $"Como foi, {v.Name.ToLower(Time.Pt)}";
        _past.Show(v, new("Baixado", "ANet", v.S.Rx, Area: true), new Line("Enviado", "ANet2", v.S.Tx));
        var apps = v.Net?.Apps ?? [];
        Rank(_list, apps.Select(a => (a.Name, a.Total)), b => Time.Bytes(b), "ANet", "Nenhum programa com leitura neste período.", 1_000_000);
        _note.Text = apps.Length == 0 ? "A leitura por programa pode estar desligada. Dá para ligar em Opções avançadas de Configurações, na parte Gravação." : "";
        _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>Programas no modo simples: onde foi o tempo e o que mais exigiu do PC.</summary>
internal sealed class AppsHome : SimplePage
{
    private readonly StackPanel _time = new(), _work = new();
    private readonly Spark _use = new("Uso do PC ao longo do período", "ATime", v => Time.Ms((long)(v * 60_000)) + " de uso", 90), _cpu = new("Uso do processador ao longo do período", "ACpu", v => Time.N(v) + " %", 90) { Max = 100 };
    private readonly TextBlock _timeSub = Soft("", 2), _workSub = Soft("Tempo em que o processador trabalhou para cada um", 2), _useSub = Soft("", 2), _cpuSub = Soft("", 2);
    private readonly FrameworkElement _blind = Blind();
    public override Need Needs => Need.Apps;
    public AppsHome(MainWindow w) : base(w)
    {
        Body.Children.Add(_blind);
        var up = Ui.Button("Ver programas para atualizar", () => W.Go("Atualizar programas")); var plan = Ui.Button("Regras por programa", () => W.Go("Energia por programa")); plan.Margin = new(10, 0, 0, 0); var line = Ui.Across(up, plan); line.Margin = new(0, 0, 0, 20); Body.Children.Add(line);
        var both = Ui.Columns((1, Ui.Stack(Ui.Text("Os que você mais usou", 17), _timeSub, new FrameworkElement { Height = 10 }, _time)), (0, Ui.VRule(28, 28)), (1, Ui.Stack(Ui.Text("Os que mais exigiram do PC", 17), _workSub, new FrameworkElement { Height = 10 }, _work)));
        var when = Ui.Columns((1, Ui.Stack(Area("Quando você usou o PC", "ATime", 17), _useSub, _use)), (0, new FrameworkElement { Width = 57 }), (1, Ui.Stack(Area("Quanto o processador trabalhou", "ACpu", 17), _cpuSub, _cpu)));
        _use.Margin = _cpu.Margin = new(0, 8, 0, 0); when.Margin = new(0, 0, 0, 28);
        Body.Children.Add(when); Body.Children.Add(both);
        Body.Children.Add(More("Memória, placa de vídeo, disco, histórico e tipo de cada programa.", "Aplicativos"));
    }
    public override void Show(View v)
    {
        _timeSub.Text = $"Tempo com a janela na frente. {v.Name}"; Blind(_blind, v);
        _useSub.Text = $"Minutos com alguém usando. {v.Name}"; _cpuSub.Text = $"De 0 a 100 % da capacidade. {v.Name}";
        _use.Use(v.S); _cpu.Curve(v.S.FromUtcMs, v.S.StepS, v.S.CpuPct);
        Rank(_time, v.Apps.Select(a => (a.Name, a.FgMs)), x => Time.Ms(x), "ATime", "Nenhum programa ficou 1 minuto na frente neste período.", 60_000);
        Rank(_work, v.Apps.Select(a => (a.Name, a.CpuMs ?? 0)), x => Time.Ms(x), "ACpu", "Nenhuma medida neste período.", 60_000);
    }
}

/// <summary>Histórico no modo simples: o resumo do período, o que aconteceu e os caminhos para o resto.</summary>
internal sealed class PastHome : SimplePage
{
    private readonly Cards _cards = new(212, true); private readonly StackPanel _events = new();
    private int _seq;
    public override Need Needs => Need.Events;
    public PastHome(MainWindow w) : base(w)
    {
        foreach (var x in new UIElement[] { _cards, Title("Problemas registrados"), _events, Title("Ver com mais detalhe") }) Body.Children.Add(x);
        var g = new Cards();
        foreach (var (name, note, page) in new[] { ("Dia a dia", "Resumo completo e uma linha por dia", "Relatórios"), ("Energia e custo", "Consumo do processador e da placa de vídeo", "Energia"), ("Meu uso", "Quando o PC foi usado", "Atividade"), ("Jogos", "Partidas e desempenho", "Jogos"),
            ("Peças do PC", "Processador, placa de vídeo e memória", "Hardware"), ("Discos", "Espaço e saúde", "Armazenamento"), ("Travamentos e avisos", "Tudo o que o Windows registrou", "Saúde do sistema"), ("Vezes que ligou", "Cada período com o PC ligado", "Sessões") })
        {
            var b = Ui.Button(Ui.Stack(Ui.Text(name, 14.5), Ui.Text(note, 12.5, ink: "Ink2", margin: new(0, 2, 0, 0), wrap: true)), () => W.Go(page, null, true));
            (b.Height, b.MinHeight, b.Padding, b.Margin, b.HorizontalContentAlignment, b.VerticalContentAlignment) = (double.NaN, 66, new(16, 10, 16, 10), new(0, 0, 12, 12), HorizontalAlignment.Left, VerticalAlignment.Top);
            AutomationProperties.SetName(b, $"{name}. {note}"); g.Children.Add(b);
        }
        Body.Children.Add(g);
    }
    public override async void Show(View v)
    {
        var seq = ++_seq;
        Spark Used() { var s = new Spark("Uso do PC ao longo do período", "ATime", x => Time.Ms((long)(x * 60_000)) + " de uso"); s.Use(v.S); return s; }
        Spark Curve(string name, string ink, Func<double, string> say, float[] y, double least, double min = 0) { var s = new Spark(name, ink, say) { Least = least, Min = min }; s.Curve(v.S.FromUtcMs, v.S.StepS, y); return s; }
        List<(string, string, string, string, Spark?)> l =
        [
            ("Tempo de uso", Time.Ms(v.Sum.InputMs + v.Sum.PresentMs), v.Sum.AgentLostMs >= 600_000 ? $"Faltam {Time.Ms(v.Sum.AgentLostMs)} sem medida" : $"PC ligado por {Time.Ms(v.Sum.OnMs)}", "ATime", Used()), ("Energia", View.Cost(v.Kwh), $"{Time.Kwh(v.Kwh)}, processador e placa de vídeo", "APower", Curve("Potência no período", "APower", x => Time.N(x) + " W", v.S.SumW, 50)),
            ("Internet", Time.Bytes(v.Sum.RxB + v.Sum.TxB), $"{Time.Bytes(v.Sum.RxB)} baixados", "ANet", Curve("Internet baixada no período", "ANet", x => View.Speed(x) + " Mbps", v.S.Rx, 2)),
            ("Placa de vídeo, máxima", Say.C(v.Sum.GpuCMax), Word(Part.Gpu, v.Sum.GpuCMax).Word, "AGpu", Curve("Temperatura da placa de vídeo no período", "AGpu", x => Say.C(x), v.S.GpuC, 90, 20)),
        ];
        if (v.Sum.GameMs >= 60_000) l.Add(("Jogos", Time.Ms(v.Sum.GameMs), "Com o jogo na frente", "ATime", null));
        Put(l);
        _events.Children.Clear();
        var bad = v.Events.Where(e => e.Severity >= 1 && Worth(e)).OrderByDescending(e => e.UtcMs).ToArray();
        foreach (var e in bad.Take(6)) _events.Children.Add(Ui.Fact(e.Title, Day(e.UtcMs), Ink(e)));
        if (bad.Length == 0) _events.Children.Add(Soft($"Nenhum. Período: {v.Name}."));
        else if (bad.Length > 6) _events.Children.Add(Soft($"E mais {bad.Length - 6}, em Travamentos e avisos.", 8));
        // A do processador vem dos sensores, que o período não traz junto
        ThermalLive? h = null; SensorStat[] st = []; ThermalSeriesReply? heat = null;
        if (!await W.Ask(async p => { h = await p.AskAsync<ThermalLive>(Op.ThermalLive, false); if (Pieces(h).FirstOrDefault(x => x.Part == Part.Cpu).S is { } c) st = await p.AskAsync<SensorStat[]>(Op.ThermalStats, new ThermalStatsRequest([c.Id], v.From, v.To)); if (st.Length > 0) heat = await p.AskAsync<ThermalSeriesReply>(Op.ThermalSeries, new ThermalSeriesRequest([st[0].Id], v.S.FromUtcMs, v.S.StepS, v.S.N)); }) || seq != _seq || st.Length == 0) return;
        l.Insert(3, ("Processador, máxima", Say.C(st[0].Max), Word(Part.Cpu, st[0].Max).Word, "ACpu", heat?.Lines.FirstOrDefault() is { } y ? Curve("Temperatura do processador no período", "ACpu", x => Say.C(x), SensorLine.Unpack(y.Mean), 90, 20) : null)); Put(l);
    }
    private void Put(List<(string Name, string Value, string Sub, string Ink, Spark? Chart)> l)
    {
        _cards.Children.Clear();
        foreach (var (n, v, s, ink, chart) in l)
        {
            var all = Ui.Stack(Area(n, ink), Ui.Text(v, 26, margin: new(0, 4, 0, 2)), Soft(s));
            if (chart is not null) { (chart.Parent as Panel)?.Children.Remove(chart); chart.Margin = new(0, 10, 0, 0); all.Children.Add(chart); }
            _cards.Children.Add(Box(all, new(0, 0, 12, 12)));
        }
    }
}

/// <summary>As configurações que quase todo mundo procura. O resto fica em Opções avançadas.</summary>
internal sealed class SettingsHome : SimplePage
{
    private readonly TextBlock _saved = Ui.Text("", 13, ink: "Acc", margin: new(0, 10, 0, 0));
    public SettingsHome(MainWindow w) : base(w, false) { AutomationProperties.SetLiveSetting(_saved, AutomationLiveSetting.Polite); Build(); }
    private void Save(UserPrefs p) { var ok = UserPrefs.Save(p); _saved.Text = ok ? "Salvo" : "Não deu para gravar a preferência no seu perfil"; _saved.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Acc" : "Crit"); }
    private void Build()
    {
        Body.Children.Clear();
        static string Cap(string s) => char.ToUpper(s[0]) + s[1..];
        (int, string)[] heat = [.. new[] { 0, 75, 80, 83, 85, 90 }.Select(c => (c, c == 0 ? "Não avisar" : Say.C(c)))], room = [(0, "Não avisar"), (5, "5 % livres"), (10, "10 % livres"), (20, "20 % livres")];
        var p = UserPrefs.Now;
        Body.Children.Add(SettingsPage.Two(
            Ui.Stack(SettingsPage.Group("Aparência",
                SettingsPage.Line("Tema", "Sistema acompanha o Windows", Ui.Picker("Tema", ["Sistema", "Claro", "Escuro"], () => Cap(UserPrefs.Now.Theme), t => { Save(UserPrefs.Now with { Theme = t.ToLowerInvariant() }); W.Dispatcher.BeginInvoke(W.Retheme); })),
                SettingsPage.Line("Temperatura em", "", Ui.Picker("Unidade de temperatura", ["Celsius (°C)", "Fahrenheit (°F)"], () => UserPrefs.Now.Fahrenheit ? "Fahrenheit (°F)" : "Celsius (°C)", x => { Save(UserPrefs.Now with { Fahrenheit = x == "Fahrenheit (°F)" }); W.RefreshTemperatures(); Build(); })),
                SettingsPage.Line("Números por cima do jogo", $"Mostra quadros por segundo e temperaturas. Liga e desliga com {OverlayPrefs.Hotkey}", Ui.Switch("Números por cima do jogo", p.OverlayNow.On, x => Save(UserPrefs.Now with { Overlay = UserPrefs.Now.OverlayNow with { On = x } })))),
                Pad(SettingsPage.Group("Conta de luz",
                    SettingsPage.Line("Moeda", "", Ui.Picker("Moeda", ["US$", "R$", "€", "£"], () => UserPrefs.Now.Currency, c => { Save(UserPrefs.Now with { Currency = c }); Build(); })),
                    SettingsPage.Line("Preço do kWh", $"Em {p.Currency}, como aparece na conta", Parts.Number("Preço do kWh", p.Tariff, 0, 99, "", v => Save(UserPrefs.Now with { Tariff = v }), 4, 90))), 0, 26, 0, 0)),
            Ui.Stack(SettingsPage.Group("Avisar quando",
                SettingsPage.Line("A placa de vídeo esquentar", "Depois de 1 minuto nesta temperatura", SettingsPage.Choice("Temperatura para avisar", heat, () => UserPrefs.Now.GpuAlertC, x => Say.C(x), x => Save(UserPrefs.Now with { GpuAlertC = x }))),
                SettingsPage.Line("Um disco piorar", "Quando a saúde dele passa a atenção ou ruim", Ui.Switch("Avisar quando um disco piorar", p.DiskHealthNotice, x => Save(UserPrefs.Now with { DiskHealthNotice = x }))),
                SettingsPage.Line("Um disco estiver enchendo", "No máximo um aviso por dia", SettingsPage.Choice("Espaço para avisar", room, () => UserPrefs.Now.DiskAlertPct, x => $"{x} % livres", x => Save(UserPrefs.Now with { DiskAlertPct = x }))),
                SettingsPage.Line("Uma ventoinha ou temperatura sair do normal", "", Ui.Switch("Avisar de ventoinha e temperatura", p.HeatNotice, x => Save(UserPrefs.Now with { HeatNotice = x }))),
                SettingsPage.Line("O PC desligar sem aviso", "Pergunta o que você viu quando ele volta", Ui.Switch("Avisar de desligamento inesperado", p.CrashNotice, x => Save(UserPrefs.Now with { CrashNotice = x })))),
                Pad(SettingsPage.Group("Modo do Lastro",
                    SettingsPage.Line("Mostrar tudo sempre", "Troca este modo simples pelo menu completo, com todas as telas e gráficos. Dá para voltar em Configurações, Geral", Ui.Switch("Mostrar tudo sempre", false, x => W.Dispatcher.BeginInvoke(() => W.SetFull(x))))), 0, 26, 0, 0))));
        Body.Children.Add(_saved);
        Body.Children.Add(More("Gravação, cópias de segurança, espaço usado, atalhos e aparência dos números no jogo.", "Configurações"));
    }
}
