using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Rede: o total da placa, o gráfico e quem usou, sempre falando do mesmo intervalo.</summary>
internal sealed partial class NetworkPage : Page
{
    // Sem movimento de agora quando o período já passou: velocidade ao vivo ao lado de um total antigo confunde
    private static readonly Col[] WideNow = [new("Aplicativo", false), new("Baixando agora", true, 124), new("Enviando agora", true, 124), new("Download", true, 104), new("Upload", true, 104), new("Total", true, 104), new("Parte dos apps", true, 168, true)];
    private static readonly Col[] MidNow = [new("Aplicativo", false), new("Agora", true, 104), new("Download", true, 96), new("Upload", true, 96), new("Total", true, 96), new("Parte dos apps", true, 168, true)];
    private static readonly Col[] Past = [new("Aplicativo", false), new("Download", true, 104), new("Upload", true, 104), new("Total", true, 104), new("Parte dos apps", true, 168, true)];
    private static readonly Col[] Slices = [new("Horário", false), new("Download", true, 130), new("Upload", true, 130), new("Velocidade média", true, 150)];
    private const int Listed = 25;

    private readonly Kpi _down = new("Download agora"), _up = new("Upload agora"), _got = new("Recebido"), _sent = new("Enviado"), _all = new("Total");
    private readonly ChartBlock _chart;
    private readonly Table _table = new();
    private readonly TextBox _find = new() { Width = 220 };
    private readonly TextBlock _hint = Ui.Text("Buscar aplicativo", ink: "Ink2"), _head = Ui.Head("Maiores trechos"), _note = Ui.Text("", ink: "Ink2", wrap: true), _foot = Ui.Text("", 12, ink: "Ink2", margin: new(0, 8, 0, 10), wrap: true);
    private readonly TextBlock _noteTitle = Ui.Text("", 14, true);
    private readonly StackPanel _tabs, _curve;
    private readonly Button _zoom, _clear, _allApps, _turnOn;
    private readonly FrameworkElement _search, _strip;
    private View? _v;
    private LiveReply? _l;
    private NetNowReply? _now;
    private string _part = "Aplicativos", _line = "Média";
    private (long Id, string Name)? _app;
    private int _seq;
    private bool _starting;

    public override double Least => 640;
    public override Need Needs => Need.Net;
    public override bool WantsNet => true;

    public NetworkPage(MainWindow w) : base(w)
    {
        var plot = new TimeChart { Unit = "Mbps" };
        plot.Selected += w.Select;
        plot.ToolTip = null;
        _zoom = Ui.Button("Ampliar", w.Zoom, "Mostrar só este trecho, com mais detalhe");
        _clear = Ui.Button("Ver tudo", () => { if (_v?.Sel is not null) w.Select(null); else w.Whole(); }, "Voltar ao período inteiro (Esc)");
        _curve = Ui.Tabs("Curva", ["Média", "Pico"], _line, c => { _line = c; Curve(); });
        _curve.ToolTip = "Média de cada ponto do gráfico, ou a maior janela de 2 s dentro dele";
        _clear.Margin = new(8, 0, 0, 0); _curve.Margin = new(16, 0, 0, 0);
        _chart = new("Tráfego da placa de rede", "", plot, Ui.Across(_zoom, _clear, _curve)) { KeepLegend = true };
        AutomationProperties.SetHelpText(_find, "Filtra a lista pelo nome");

        _tabs = Ui.Tabs("Parte da tela", ["Aplicativos", "Maiores trechos", "Destinos"], _part, p => { _part = p; _table.SelectedItem = null; Draw(); });
        _allApps = Ui.Button("", () => Choose(null), "Voltar a mostrar o tráfego todo da placa");
        _allApps.Margin = new(0, 0, 10, 0);
        _find.TextChanged += (_, _) => { _hint.Visibility = _find.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; _hint.Text = _part == "Destinos" ? "Buscar domínio ou aplicativo" : "Buscar aplicativo"; Draw(); };
        AutomationProperties.SetName(_find, "Buscar aplicativo");
        (_hint.IsHitTestVisible, _hint.VerticalAlignment, _hint.Margin) = (false, VerticalAlignment.Center, new(11, 0, 0, 0));
        _search = new Grid { Children = { _find, _hint } };
        _skip = Ui.Button("", Skip, "Este aplicativo deixa de entrar no histórico de destinos, e o que já havia dele é apagado");
        _skip.Margin = new(0, 0, 10, 0);
        var right = Ui.Across(_skip, _allApps, _search); DockPanel.SetDock(right, Dock.Right);
        _head.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Margin = new(0, 12, 0, 6), MinHeight = 32 };
        bar.Children.Add(right); bar.Children.Add(new Grid { Children = { _tabs, _head } });

        _turnOn = Ui.Button("Ligar", TurnOn, "Ligar a rede por aplicativo");
        _turnOn.SetResourceReference(StyleProperty, "Main");
        (_turnOn.VerticalAlignment, _turnOn.Margin) = (VerticalAlignment.Center, new(24, 0, 0, 0));
        DockPanel.SetDock(_turnOn, Dock.Right);
        _note.Margin = new(0, 3, 0, 0);
        var words = new DockPanel { Margin = new(0, 14, 0, 14) };
        words.Children.Add(_turnOn); words.Children.Add(Ui.Stack(_noteTitle, _note));
        _strip = Ui.Stack(words, Ui.Rule());

        _table.SelectionChanged += (_, _) => { if (!_table.Refreshing && _part == "Aplicativos" && _table.SelectedItem is Row { Tag: long id } r) Choose((id, r.C[0].Text)); else if (!_table.Refreshing && _part == "Destinos") SkipButton(); };
        _table.SizeChanged += (_, e) => { if (Wide(e.PreviousSize.Width) != Wide(e.NewSize.Width)) Dispatcher.BeginInvoke(Draw); };
        AutomationProperties.SetName(_table, "Rede por aplicativo no intervalo");
        Fill(Ui.Rows((0, Kpi.Line(_down, _up, _got, _sent, _all)), (0, Ui.Rule()), (1.35, Pad(_chart, 0, 14, 0, 10)), (0, Ui.Rule()), (0, _strip), (0, bar), (1, _table), (0, _foot)));
    }
    private static bool Wide(double w) => w > 940;

    // Ações ------------------------------------------------------------------------------
    public override void Tab(string name) => Ui.Pick(_tabs, name);
    public override bool Back() { if (_app is null) return false; Choose(null); return true; }
    public void Find(string s) => _find.Text = s;
    /// <summary>Escolhe pela posição na lista. Negativo desfaz.</summary>
    public void Pick(int i) { if (i < 0) Choose(null); else _table.SelectedIndex = i; }

    private void Choose((long, string)? app)
    {
        if (app == _app) return;
        _app = app;
        if (app is null) _table.SelectedItem = null;
        Curve();
        Draw();
    }

    private async void TurnOn()
    {
        _turnOn.IsEnabled = false;
        ServiceSettings? s = null;
        var dest = _part == "Destinos";
        if (await W.Ask(async p => { s = await p.AskAsync<ServiceSettings>(Op.Settings); await p.AskAsync<bool>(Op.SaveSettings, s with { NetByApp = true, Destinations = s.Destinations || dest }); })) { _starting = true; W.Reset("Configurações"); await Task.Delay(2500); W.Load(); }
        _turnOn.IsEnabled = true;
    }

    // Dados ---------------------------------------------------------------------------------
    public override void Live(LiveReply? l) { _l = l; Numbers(); }
    public override void Net(NetNowReply? n) { _now = n; if (_part == "Aplicativos") Draw(); }
    public override void Show(View v) { _v = v; _dest = null; Numbers(); Curve(); Draw(); }

    private (int From, int To) Span(View v)
    {
        if (v.Sel is not { } s) return (0, v.S.N);
        var w = v.S.StepS * 1000.0;
        var lo = Math.Clamp((int)((s.From - v.From) / w), 0, v.S.N - 1);
        return (lo, Math.Clamp((int)Math.Ceiling((s.To - v.From) / w), lo + 1, v.S.N));
    }

    /// <summary>Tempo com leitura da placa e tempo em que ela era esperada, no trecho ou no período.</summary>
    private (long Read, long On) Covered(View v)
    {
        var (lo, hi) = Span(v);
        double read = 0, on = 0, step = v.S.StepS * 1000.0;
        var end = v.Held ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 3000; // a última leitura ainda está a caminho
        for (var i = lo; i < hi; i++)
        {
            var part = float.IsNaN(v.S.NetPart[i]) ? 0 : v.S.NetPart[i] * step;
            if (part > 0 || (GroundKind)v.S.Ground[i] is GroundKind.On or GroundKind.Void) on += Math.Max(part, Math.Clamp(end - v.From - i * step, 0, step));
            read += part;
        }
        return ((long)read, (long)on);
    }
    public override double? Cover(View v) => Covered(v) is { On: > 0 } c ? c.Read / (double)c.On : 0;

    private void Numbers()
    {
        _down.Set(_l?.RxMbit is { } r ? View.Speed(r) + " Mbps" : "–");
        _up.Set(_l?.TxMbit is { } t ? View.Speed(t) + " Mbps" : "–");
        if (_v is not { } v) return;
        var fine = v.Net?.Period;
        var (rx, tx) = fine is { } f ? (f.RxB, f.TxB) : (v.Sum.RxB, v.Sum.TxB);
        var none = fine is { CovMs: 0 } || fine is null && v.Empty;
        string Peak(float[] series, double? max, long? at)
        {
            if (none || max is not > 0) return "Sem pico no período";
            if (at is null)
            {
                var (lo, hi) = Span(v);
                var best = -1;
                for (var i = lo; i < hi; i++) if (!float.IsNaN(series[i]) && (best < 0 || series[i] > series[best])) best = i;
                at = best < 0 ? null : v.From + (long)best * v.S.StepS * 1000;
            }
            return $"Pico {View.Speed(max)}" + (at is { } a ? " · " + v.Clock(a) : "");
        }
        _down.Set(_l?.RxMbit is { } r2 ? View.Speed(r2) + " Mbps" : "–", Peak(v.S.RxPeak, fine?.RxMaxMbit ?? v.Sum.RxMaxMbit, fine?.RxMaxUtcMs), "Ink2");
        _up.Set(_l?.TxMbit is { } t2 ? View.Speed(t2) + " Mbps" : "–", Peak(v.S.TxPeak, fine?.TxMaxMbit ?? v.Sum.TxMaxMbit, fine?.TxMaxUtcMs), "Ink2");
        _got.Set(none ? "–" : Time.Bytes(rx), v.Until);
        _sent.Set(none ? "–" : Time.Bytes(tx), v.Until);
        var (read, on) = Covered(v);
        var cov = on > 0 ? read / (double)on : 0;
        _all.Set(none ? "–" : Time.Bytes(rx + tx), none ? "Sem leitura" : fine is null && v.Sum.GapNetB * 100 > rx + tx ? $"{Time.Bytes(v.Sum.GapNetB)} sem gravação" : cov < .985 ? $"Leitura em {Time.N(Math.Min(99, cov * 100))} % do tempo" : "Na placa de rede", !none && cov < .985 ? "Warn" : "Ink2");
        _all.ToolTip = fine is null && v.Sum.GapNetB > 0 ? $"{Time.Bytes(v.Sum.GapNetB)} passaram pela placa enquanto o Lastro não gravava. Entram no total pelo contador do Windows, mas não no gráfico" : null;
    }

    private static string Detail(int seconds) => seconds < 60 ? $"{seconds} s" : seconds < 3600 ? $"{seconds / 60} min" : seconds < 86_400 ? $"{seconds / 3600} h" : "1 dia";

    private async void Curve()
    {
        if (_v is not { } v) return;
        var seq = ++_seq;
        NetSeriesReply? n = null;
        var app = _app;
        if (app is { } a && !await W.Ask(async p => n = await p.AskAsync<NetSeriesReply>(Op.NetSeries, new NetSeriesRequest(a.Id, v.From, v.S.StepS, v.S.N)))) return;
        if (seq != _seq || _v != v) return; // resposta de uma escolha que já mudou
        _zoom.Visibility = v.Sel is not null ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = v.Sel is not null || v.Zoomed ? Visibility.Visible : Visibility.Collapsed;
        _curve.Visibility = app is null && v.S.StepS > 2 ? Visibility.Visible : Visibility.Collapsed;
        var each = Math.Max(v.S.StepS, n?.ResolutionS ?? 0);
        if (n is not null)
        {
            static float[] F(float?[] x) => [.. x.Select(y => y ?? float.NaN)];
            _chart.Title = app!.Value.Name;
            _chart.Sub = "Megabits por segundo · só os bytes deste aplicativo, sem cabeçalhos";
            _chart.Show(v, new("Download", "ANet", F(n.Rx), Area: true), new("Upload", "ANet2", F(n.Tx), Area: true));
        }
        else
        {
            var peak = _line == "Pico" && v.S.StepS > 2;
            _chart.Title = "Tráfego da placa de rede";
            _chart.Sub = peak ? "Megabits por segundo · a maior janela de 2 s de cada ponto" : "Megabits por segundo · arraste para escolher um trecho";
            _chart.Show(v, new("Download", "ANet", peak ? v.S.RxPeak : v.S.Rx, Area: true, Also: peak ? v.S.Rx : v.S.RxPeak, AlsoName: peak ? "média" : "pico"),
                new("Upload", "ANet2", peak ? v.S.TxPeak : v.S.Tx, Area: true, Also: peak ? v.S.Tx : v.S.TxPeak, AlsoName: peak ? "média" : "pico"));
        }
        _chart.Caption.Text = v.Sel is { } s ? $"{v.Clock(s.From)} a {v.Clock(s.To)} · {Time.Span(TimeSpan.FromMilliseconds(s.To - s.From))} · um ponto a cada {Detail(each)}" : $"{v.Gaps(Covered(v) is var c ? c.On - c.Read : 0)} · um ponto a cada {Detail(each)}";
        _chart.Caption.SetResourceReference(TextBlock.ForegroundProperty, v.Sel is null ? "Ink2" : "Acc");
    }

    private void Draw()
    {
        if (_v is not { Net: { } n } v) return;
        var measured = n.CovMs + n.LostMs > 0;
        if (measured) _starting = false;
        var source = v.Status.Sources.FirstOrDefault(s => s.Name == "Rede por aplicativo");
        var off = source is null || source.Detail.StartsWith("Desligada", StringComparison.Ordinal);
        var broken = source is { Ok: false } && !off && source.Detail != "Ligando";
        // A faixa fala só quando há algo a saber: nunca ligada, parada, ou um período anterior à primeira leitura
        (_noteTitle.Text, _note.Text) = broken ? ("Rede por aplicativo indisponível", source!.Detail + ". O total da placa continua sendo medido.")
            : off && n.SinceUtcMs is null ? ("Rede por aplicativo ainda não era coletada", "Ligada, mostra quanto cada programa baixou e enviou, daqui em diante. Lê só o tamanho do tráfego e o processo: nunca o conteúdo, e nenhum endereço é guardado.")
            : off ? ("Rede por aplicativo desligada", "O que já foi gravado continua aqui. Nada novo é lido até ligar de novo.")
            : measured ? ("", "")
            : _starting || n.SinceUtcMs is null ? ("Lendo", "O primeiro trecho aparece em alguns segundos.")
            : n.SinceUtcMs > (v.Sel?.To ?? v.To) ? ("Rede por aplicativo ainda não era coletada", $"Neste período só existe o total da placa. A leitura por aplicativo começou em {Day(n.SinceUtcMs.Value)}.")
            : ("Sem leitura por aplicativo neste intervalo", "O total da placa está acima.");
        _strip.Visibility = _noteTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _turnOn.Visibility = off ? Visibility.Visible : Visibility.Collapsed;

        var apps = measured && _part == "Aplicativos";
        _tabs.Visibility = measured ? Visibility.Visible : Visibility.Collapsed;
        _head.Visibility = measured ? Visibility.Collapsed : Visibility.Visible;
        _search.Visibility = _foot.Visibility = apps ? Visibility.Visible : Visibility.Collapsed;
        _allApps.Visibility = _app is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_app is { } on) _allApps.Content = Ui.Across(Short(on.Name), Ui.Icon("", 10));
        _skip.Visibility = Visibility.Collapsed;
        if (_part == "Destinos") { _tabs.Visibility = Visibility.Visible; _head.Visibility = Visibility.Collapsed; _search.Visibility = _foot.Visibility = Visibility.Visible; _allApps.Visibility = Visibility.Collapsed; Dests(v); return; }
        if (apps) Apps(v, n); else Parts(v);
    }
    private static TextBlock Short(string name) { var t = Ui.Text(Lang.Show("Só") + " " + name, margin: new(0, 0, 10, 0)); t.MaxWidth = 220; return t; }

    private void Apps(View v, NetAppsReply n)
    {
        var live = v.Sel is null && v.Period.Back == 0 && v.To >= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 180_000 || v.Held is not null && v.Sel is null;
        var wide = Wide(_table.ActualWidth);
        var cols = !live ? Past : wide ? WideNow : MidNow;
        var now = _now is { Ok: true } ok ? ok.Rows.ToDictionary(r => r.Id) : null;
        Cell Speed(double? bps) => new(now is null || bps is null ? "–" : bps < 125 ? "0" : $"{Rate(bps.Value * 8 / 1e6)} Mbps", now is null ? null : bps ?? 0, bps >= 125 ? "Ink" : "Ink2");
        static string Rate(double mbps) => mbps < .1 ? "< " + Time.N(.1, 1) : View.Speed(mbps);
        static Cell B(long b) => new(b == 0 ? "–" : Time.Bytes(b), b);
        double all = n.Attributed;
        Row Line(object tag, string name, long rx, long tx, (double, double)? speed, bool share, bool last, string ink)
        {
            var c = new List<Cell> { new(name, last ? null : name, ink) };
            if (live && wide) { c.Add(Speed(speed?.Item1)); c.Add(Speed(speed?.Item2)); }
            else if (live) c.Add(Speed(speed is { } s ? s.Item1 + s.Item2 : null));
            c.Add(B(rx)); c.Add(B(tx)); c.Add(new(Time.Bytes(rx + tx), rx + tx, last ? "Ink2" : "Ink"));
            c.Add(share && all > 0 ? new(Percent((rx + tx) / all), rx + tx, "Ink2", (rx + tx) / all) : new("–"));
            return new(tag, last ? [.. c.Select(x => x with { Sort = null })] : [.. c]);
        }
        (double, double)? At(long id) => now is null ? null : now.TryGetValue(id, out var r) ? (r.RxBps, r.TxBps) : (0, 0);

        var find = _find.Text.Trim();
        var hits = n.Apps.Where(a => a.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        // O escolhido fica na lista mesmo sem tráfego no intervalo novo
        var rows = hits.Take(Listed).Select(a => Line(a.Id, a.Name, a.RxB, a.TxB, At(a.Id), true, false, "Ink")).ToList();
        if (_app is { } on && !rows.Any(r => on.Id.Equals(r.Tag)) && on.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase)) rows.Add(Line(on.Id, on.Name, n.Apps.FirstOrDefault(a => a.Id == on.Id)?.RxB ?? 0, n.Apps.FirstOrDefault(a => a.Id == on.Id)?.TxB ?? 0, At(on.Id), true, false, "Ink"));
        var rest = hits.Skip(Listed).Where(a => a.Id != _app?.Id).ToArray();
        if (rest.Length > 0) rows.Add(Line("outros", $"Outros {rest.Length} aplicativos", rest.Sum(a => a.RxB), rest.Sum(a => a.TxB), now is null ? null : (rest.Sum(a => At(a.Id)!.Value.Item1), rest.Sum(a => At(a.Id)!.Value.Item2)), true, true, "Ink2"));
        if (find.Length == 0)
        {
            if (n.Unattributed > 0) rows.Add(Line("sem-dono", "Não atribuído", n.UnRxB, n.UnTxB, null, false, true, "Ink2"));
            if (n.VpnRxB + n.VpnTxB > 0) rows.Add(Line("vpn", "Transporte da VPN, já contado acima", n.VpnRxB, n.VpnTxB, null, false, true, "Ink2"));
        }
        _table.Show(cols, rows, cols.Length - 2);
        if (_app is { } chosen && (_table.SelectedItem as Row)?.Tag is not long) _table.Choose(chosen.Id);
        _foot.Text = find.Length > 0 && hits.Length == 0 ? $"Nenhum aplicativo com \"{find}\" usou a rede neste intervalo." : Words(v, n);
    }
    private static string Percent(double p) => p is > 0 and < .001 ? "< " + Time.N(.1, 1) + " %" : Time.N(p * 100, p < .0995 ? 1 : 0) + " %";

    /// <summary>De onde vêm os números e o que falta neles.</summary>
    private static string Words(View v, NetAppsReply n)
    {
        long card = n.CardRxB + n.CardTxB;
        var l = new List<string> { $"Os aplicativos somam {Time.Bytes(n.Attributed)}, sem cabeçalhos" + (card > 0 ? $". No mesmo tempo a placa mediu {Time.Bytes(card)}" : "") };
        if (n.Unattributed > 0) l.Add($"Não atribuído: {Time.Bytes(n.Unattributed)} vistos sem saber de qual programa");
        var expected = v.Net?.Period is { CovMs: > 0 } p ? p.CovMs : v.Sum.OnMs;
        if (v.To >= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 60_000 && v.Sel is null) expected -= 45_000; // os últimos trechos ainda estão chegando
        if (n.SinceUtcMs is { } since && since > (v.Sel?.From ?? v.From) + 60_000) l.Add($"Leitura por aplicativo desde {Day(since)}");
        else if (expected > 0 && n.CovMs + n.LostMs < expected * .97) l.Add($"Leitura por aplicativo em {Time.N(100.0 * (n.CovMs + n.LostMs) / expected)} % do tempo");
        if (n.LostMs > 0) l.Add($"Em {Time.Ms(Math.Max(1000, n.LostMs))} o Windows perdeu parte dos eventos, e ali os valores são um mínimo");
        if (n.ResolutionS >= 3600) l.Add("Período arredondado para horas inteiras");
        return string.Join(". ", l) + ".";
    }

    /// <summary>Doze fatias do período, ou do trecho escolhido.</summary>
    private void Parts(View v)
    {
        var (lo, hi) = Span(v);
        long At(int i) => v.From + (long)i * v.S.StepS * 1000;
        var size = Math.Max(1, (int)Math.Ceiling((hi - lo) / 12.0));
        var rows = new List<Row>();
        for (var a = lo; a < hi; a += size)
        {
            var z = Math.Min(hi, a + size);
            double rx = 0, tx = 0, n = 0; // pelo tempo lido de cada ponto, e não pelo ponto inteiro
            for (var i = a; i < z; i++) if (!float.IsNaN(v.S.Rx[i])) { rx += v.S.Rx[i] * v.S.NetPart[i]; tx += v.S.Tx[i] * v.S.NetPart[i]; n += v.S.NetPart[i]; }
            if (n <= 0) continue;
            var k = v.S.StepS * 1e6 / 8;
            rows.Add(new(At(a).ToString(), new($"{v.Clock(At(a))} a {v.Clock(At(z))}", At(a), "Ink"), new(Time.Bytes(rx * k), rx), new(Time.Bytes(tx * k), tx), new($"{View.Speed((rx + tx) / n)} Mbps", (rx + tx) / n)));
        }
        _table.Show(Slices, rows, 1);
    }
}
