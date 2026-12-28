using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Nome, explicação e valor numa linha. Sem espaço para a explicação inteira, ela some e fica na dica do mouse.</summary>
internal sealed class Trio : Panel
{
    private readonly TextBlock _name, _sub, _value;
    private readonly bool _right;
    /// <param name="right">A explicação encosta no valor. Senão, vem logo depois do nome.</param>
    public Trio(TextBlock name, TextBlock sub, TextBlock? value = null)
    {
        (_name, _sub, _value, _right) = (name, sub, value ?? new(), value is not null);
        Children.Add(name); Children.Add(_sub); Children.Add(_value);
    }
    protected override Size MeasureOverride(Size s)
    {
        var free = new Size(double.PositiveInfinity, s.Height);
        _value.Measure(free); _sub.Measure(free);
        var wide = double.IsInfinity(s.Width);
        _name.Measure(new(wide ? double.PositiveInfinity : Math.Max(0, s.Width - _value.DesiredSize.Width), s.Height));
        return new(wide ? _name.DesiredSize.Width + _sub.DesiredSize.Width + _value.DesiredSize.Width : s.Width, new[] { _name, _sub, _value }.Max(x => x.DesiredSize.Height));
    }
    protected override Size ArrangeOverride(Size s)
    {
        double n = _name.DesiredSize.Width, v = _value.DesiredSize.Width, u = _sub.DesiredSize.Width;
        void Put(TextBlock t, double x, double w) => t.Arrange(new(x, _right ? (s.Height - t.DesiredSize.Height) / 2 : s.Height - t.DesiredSize.Height, w, t.DesiredSize.Height));
        Put(_name, 0, n); Put(_value, s.Width - v, v);
        var fits = n + u + v <= s.Width + .5;
        Put(_sub, !fits ? -10_000 : _right ? s.Width - v - u : n, u);
        ToolTip = fits || _sub.Text.Length == 0 ? null : _sub.Text;
        return s;
    }
}

/// <param name="Sort">Valor que ordena a coluna. Nulo vai para o fim.</param>
/// <param name="Ink">Cor do texto no tema.</param>
/// <param name="Part">De 0 a 1, desenha a barra da coluna.</param>
internal sealed record Cell(string Text, IComparable? Sort = null, string Ink = "Ink2", double? Part = null)
{
    public string Shown => Lang.Show(Text);
    public double PartWidth => Math.Clamp(Part ?? 0, 0, 1) * 64;
    public Brush Brush => (Brush)Application.Current.Resources[Ink];
}

internal sealed class Row(object? tag, params Cell[] c) : System.ComponentModel.INotifyPropertyChanged
{
    public object? Tag { get; } = tag;
    public Cell[] C { get; private set; } = c;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Valores novos na mesma linha: foco, seleção e rolagem não se mexem.</summary>
    public void Take(Row other) { if (C.SequenceEqual(other.C)) return; C = other.C; PropertyChanged?.Invoke(this, new(nameof(C))); }
    public override string ToString() => string.Join(", ", C.Select(x => x.Shown)); // nome da linha para leitor de tela
}

/// <param name="Width">0 divide o que sobra.</param>
/// <param name="Bar">Barra da parte antes do texto.</param>
internal sealed record Col(string Header, bool Right = true, double Width = 0, bool Bar = false);

/// <summary>Tabela única do aplicativo. Guarda ordem, seleção e rolagem quando os dados se renovam.</summary>
internal sealed class Table : DataGrid
{
    private Col[] _cols = [];
    private List<Row> _rows = [];
    private int _sort = -1;
    private bool _desc;
    public bool Refreshing { get; private set; }
    /// <summary>O que dizer quando não há linha nenhuma.</summary>
    public string None { get; init; } = "";
    protected override void OnRender(DrawingContext d)
    {
        base.OnRender(d);
        if (_rows.Count > 0 || None.Length == 0 || ActualWidth < 60) return;
        d.DrawText(new FormattedText(Lang.Show(None), Time.Pt, FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 13, (Brush)FindResource("Ink2"), VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = ActualWidth - 16 }, new(8, 48));
    }
    public event Action<Row>? Opened;

    public Table()
    {
        SetResourceReference(StyleProperty, typeof(DataGrid));
        Margin = new(-8, 0, -8, 0); // o texto alinha com os títulos
        AutomationProperties.SetName(this, "Tabela do período");
        Sorting += (_, e) =>
        {
            e.Handled = true;
            var i = Columns.IndexOf(e.Column);
            (_desc, _sort) = (i == _sort ? !_desc : _cols[i].Right, i);
            Put();
        };
        MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(this, d) is DataGridRow { Item: Row r }) Opened?.Invoke(r); };
        SizeChanged += (_, e) => { if (e.WidthChanged) Fit(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && SelectedItem is Row r) { e.Handled = true; Opened?.Invoke(r); } };
    }

    public void Show(Col[] cols, IEnumerable<Row> rows, int sort = -1, bool desc = true)
    {
        _rows = [.. rows];
        if (None.Length > 0) { AutomationProperties.SetHelpText(this, _rows.Count == 0 ? None : ""); InvalidateVisual(); }
        if (!ReferenceEquals(cols, _cols))
        {
            (_cols, _sort, _desc) = (cols, sort, desc);
            Columns.Clear();
            for (var i = 0; i < cols.Length; i++) Columns.Add(Column(cols[i], i));
            Fit();
        }
        Put();
    }

    /// <summary>Janela estreita: somem colunas da direita, e nunca o nome da linha nem a coluna que ordena.</summary>
    private void Fit()
    {
        const double name = 150;
        if (ActualWidth < 60) return;
        var room = ActualWidth - 24 - _cols.Sum(c => c.Width > 0 ? c.Width : name);
        for (var i = _cols.Length - 1; i >= 0; i--)
        {
            var hide = room < 0 && i > 1 && i != _sort;
            if (hide) room += _cols[i].Width > 0 ? _cols[i].Width : name;
            Columns[i].Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Marca uma linha sem avisar como se fosse um clique.</summary>
    public void Choose(object tag) { Refreshing = true; SelectedItem = _rows.FirstOrDefault(r => tag.Equals(r.Tag)); Refreshing = false; }
    public void ClearSort() { _sort = -1; Arrow(); }

    private void Arrow() { for (var i = 0; i < Columns.Count; i++) Columns[i].SortDirection = i != _sort ? null : _desc ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending; }

    private void Put()
    {
        Refreshing = true;
        var chosen = (SelectedItem as Row)?.Tag;
        var view = Find<ScrollViewer>(this);
        var at = view?.VerticalOffset ?? 0;
        if (_sort >= 0)
        {
            var known = _rows.Where(r => r.C[_sort].Sort is not null);
            _rows = [.. _desc ? known.OrderByDescending(r => r.C[_sort].Sort) : known.OrderBy(r => r.C[_sort].Sort), .. _rows.Where(r => r.C[_sort].Sort is null)];
        }
        Arrow();
        if (ItemsSource is List<Row> shown && shown.Count == _rows.Count && shown.Zip(_rows).All(p => p.First.C.Length == p.Second.C.Length && p.First.Tag is { } a && a.Equals(p.Second.Tag)))
        {
            for (var i = 0; i < shown.Count; i++) shown[i].Take(_rows[i]);
            _rows = shown;
            Refreshing = false;
            return;
        }
        var focused = IsKeyboardFocusWithin && chosen is not null && Keyboard.FocusedElement is DataGridCell;
        ItemsSource = _rows;
        Arrow(); // trocar a lista apaga a seta
        if (chosen is not null) SelectedItem = _rows.FirstOrDefault(r => chosen.Equals(r.Tag));
        view?.ScrollToVerticalOffset(at);
        if (focused && SelectedItem is { } item && Columns.Count > 0)
        {
            UpdateLayout();
            if (Columns[0].GetCellContent(item)?.Parent is DataGridCell cell) cell.Focus();
        }
        Refreshing = false;
    }

    private static DataGridTemplateColumn Column(Col c, int i)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"C[{i}].Shown"));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding($"C[{i}].Brush"));
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (c.Right)
        {
            text.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            if (c.Bar)
            {
                var bar = new FrameworkElementFactory(typeof(Border));
                bar.SetBinding(FrameworkElement.WidthProperty, new Binding($"C[{i}].PartWidth"));
                bar.SetValue(FrameworkElement.HeightProperty, 4.0);
                bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
                bar.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                bar.SetValue(FrameworkElement.MarginProperty, new Thickness(16, 0, 0, 0));
                bar.SetResourceReference(Border.BackgroundProperty, "Acc");
                grid.AppendChild(bar);
            }
        }
        else
        {
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetBinding(FrameworkElement.ToolTipProperty, new Binding($"C[{i}].Shown"));
        }
        grid.AppendChild(text);
        var col = new DataGridTemplateColumn { Header = Lang.Show(c.Header), CellTemplate = new() { VisualTree = grid }, CanUserSort = true, SortMemberPath = $"C[{i}].Sort", Width = c.Width > 0 ? new(c.Width) : new(1, DataGridLengthUnitType.Star) };
        // A célula é reciclada. O nome deve acompanhar a mesma linha e o mesmo valor do texto.
        var style = new Style(typeof(DataGridCell), (Style)Application.Current.Resources[typeof(DataGridCell)]);
        style.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding($"C[{i}].Shown")
        {
            Converter = new CellName(Lang.Show(c.Header))
        }));
        col.CellStyle = style;
        if (c.Right) col.HeaderStyle = (Style)Application.Current.Resources["HeadRight"];
        return col;
    }

    private sealed class CellName(string header) : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture)
        {
            var text = value as string;
            if (string.IsNullOrWhiteSpace(text) || text is "–" or "—") text = Lang.Show("sem informação");
            return string.IsNullOrWhiteSpace(header) ? text : $"{header}, {text}";
        }

        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) =>
            Binding.DoNothing;
    }

    private static T? Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            if (VisualTreeHelper.GetChild(o, i) is var c && (c as T ?? Find<T>(c)) is { } found) return found;
        return null;
    }
}

/// <summary>Peças das telas. Uma só forma de escrever título, número, linha e botão.</summary>
internal static class Ui
{
    public static TextBlock Text(string s = "", double size = 13, bool bold = false, string ink = "Ink", Thickness margin = default, bool wrap = false)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, Margin = margin };
        t.SetResourceReference(TextBlock.FontFamilyProperty, size >= 16 ? "Display" : "Body");
        if (bold) t.FontWeight = FontWeights.SemiBold;
        t.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return t;
    }
    public const double FactHeight = 28;
    public static TextBlock Head(string s) => Text(s, 14.5, true);
    public static TextBlock Icon(string glyph, double size = 14, string ink = "Ink2")
    {
        var t = Text(glyph, size, ink: ink);
        t.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    public static Button Button(object content, Action click, string? name = null, string? style = null)
    {
        var b = new Button { Content = content };
        if (name is not null) { AutomationProperties.SetName(b, name); b.ToolTip = name; }
        if (style is not null) b.SetResourceReference(FrameworkElement.StyleProperty, style);
        b.Click += (_, _) => click();
        return b;
    }
    public static Button Link(string s, Action click) => Button(s + "  →", click, style: "Link");

    /// <summary>Botão com lista. O texto mostra a escolha atual.</summary>
    public static Button Picker(string label, string[] options, Func<string> current, Action<string> pick)
    {
        var text = Text(current());
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(text);
        p.Children.Add(Icon("\uE70D", 10)); ((TextBlock)p.Children[1]).Margin = new(10, 1, 0, 0);
        Button b = null!;
        b = Button(p, () => Menu(b, options, current(), o =>
        {
            pick(o);
            text.Text = current();
            AutomationProperties.SetName(b, $"{label}, {text.Text}");
        }));
        AutomationProperties.SetName(b, $"{label}, {text.Text}");
        b.ToolTip = label;
        return b;
    }
    public static void Menu(UIElement at, string[] options, string current, Action<string> pick)
    {
        var m = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4 };
        foreach (var o in options) { var i = new MenuItem { Header = o, IsChecked = o == current }; i.Click += (_, _) => pick(o); m.Items.Add(i); }
        m.IsOpen = true;
    }

    /// <summary>Escolha entre partes da mesma tela.</summary>
    public static StackPanel Tabs(string label, string[] options, string current, Action<string> pick)
    {
        var p = Across();
        AutomationProperties.SetName(p, label);
        foreach (var o in options)
        {
            var r = new RadioButton { Content = o, IsChecked = o == current, Margin = new(0, 0, 4, 0), GroupName = label };
            r.SetResourceReference(FrameworkElement.StyleProperty, "Tab");
            r.Checked += (_, _) => pick(o);
            p.Children.Add(r);
        }
        return p;
    }
    /// <summary>Marca a aba sem clique, para quem chega por atalho ou link.</summary>
    public static void Pick(Panel tabs, string option) { foreach (var r in tabs.Children.OfType<RadioButton>()) if (option.Equals(r.Content)) r.IsChecked = true; }

    public static System.Windows.Controls.Primitives.ToggleButton Switch(string label, bool on, Action<bool> set)
    {
        var t = new System.Windows.Controls.Primitives.ToggleButton { IsChecked = on };
        (t.Resources["SwitchOn"], t.Resources["SwitchOff"], t.Resources["SwitchWide"]) = (Lang.Show("Ligado"), Lang.Show("Desligado"), Lang.English ? 24.0 : 62.0);
        t.SetResourceReference(FrameworkElement.StyleProperty, "Switch");
        AutomationProperties.SetName(t, label);
        t.Click += (_, _) => set(t.IsChecked == true);
        return t;
    }

    public static Border Rule(double top = 0, double bottom = 0)
    {
        var b = new Border { Height = 1, Margin = new(0, top, 0, bottom), SnapsToDevicePixels = true };
        b.SetResourceReference(Border.BackgroundProperty, "Rule");
        return b;
    }
    public static Border VRule(double left = 24, double right = 24)
    {
        var b = new Border { Width = 1, Margin = new(left, 0, right, 0), SnapsToDevicePixels = true };
        b.SetResourceReference(Border.BackgroundProperty, "Rule");
        return b;
    }

    /// <summary>Nome à esquerda, valor à direita e uma linha embaixo.</summary>
    public static FrameworkElement Fact(string name, string value, string ink = "Ink2")
    {
        var d = new DockPanel { Height = FactHeight - 1 };
        var v = Text(value, ink: ink); v.VerticalAlignment = VerticalAlignment.Center; v.Margin = new(12, 0, 0, 0);
        // Valor longo encolhe com reticências e mostra o texto inteiro ao parar o mouse; o nome nunca some
        (v.TextTrimming, v.ToolTip) = (TextTrimming.CharacterEllipsis, value.Length > 28 ? value : null);
        d.SizeChanged += (_, e) => v.MaxWidth = Math.Max(80, e.NewSize.Width * .62);
        DockPanel.SetDock(v, Dock.Right);
        d.Children.Add(v);
        var n = Text(name); n.VerticalAlignment = VerticalAlignment.Center; n.TextTrimming = TextTrimming.CharacterEllipsis;
        d.Children.Add(n);
        var s = new StackPanel();
        s.Children.Add(d); s.Children.Add(Rule());
        return s;
    }

    public static Grid Columns(params (double Star, UIElement E)[] c)
    {
        var g = new Grid();
        for (var i = 0; i < c.Length; i++)
        {
            g.ColumnDefinitions.Add(new() { Width = c[i].Star > 0 ? new(c[i].Star, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(c[i].E, i);
            g.Children.Add(c[i].E);
        }
        return g;
    }
    /// <summary>Linhas: altura 0 é automática, positiva é proporcional.</summary>
    public static Grid Rows(params (double Star, UIElement E)[] c)
    {
        var g = new Grid();
        for (var i = 0; i < c.Length; i++)
        {
            g.RowDefinitions.Add(new() { Height = c[i].Star > 0 ? new(c[i].Star, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(c[i].E, i);
            g.Children.Add(c[i].E);
        }
        return g;
    }
    public static StackPanel Stack(params UIElement[] e) { var s = new StackPanel(); foreach (var x in e) s.Children.Add(x); return s; }
    public static StackPanel Across(params UIElement[] e) { var s = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in e) s.Children.Add(x); return s; }
}

/// <summary>Número grande com nome em cima e contexto embaixo.</summary>
internal sealed class Kpi : StackPanel
{
    private readonly TextBlock _v = Ui.Text("–", 22, margin: new(0, 0, 0, 1)), _s = Ui.Text("", 12.5, ink: "Ink2");
    public Kpi(string name) { Children.Add(Ui.Text(name, 12.5, ink: "Ink2")); Children.Add(_v); Children.Add(_s); }
    public void Set(string value, string sub = "", string ink = "Ink2")
    {
        (_v.Text, _s.Text) = (value, sub);
        _s.SetResourceReference(TextBlock.ForegroundProperty, ink);
    }
    public static Grid Line(params Kpi[] k)
    {
        var g = new Grid { Margin = new(0, 10, 0, 10) };
        for (var i = 0; i < k.Length; i++)
        {
            g.ColumnDefinitions.Add(new());
            FrameworkElement e = k[i];
            if (i > 0) { var d = new DockPanel(); var r = Ui.VRule(0, 16); DockPanel.SetDock(r, Dock.Left); d.Children.Add(r); d.Children.Add(k[i]); e = d; }
            Grid.SetColumn(e, i);
            g.Children.Add(e);
        }
        return g;
    }
}

/// <summary>Título, legenda, gráfico e a frase sobre as lacunas.</summary>
internal sealed class ChartBlock : DockPanel
{
    public readonly TimeChart Chart;
    private readonly TextBlock _title, _sub;
    public readonly TextBlock Caption = Ui.Text("", 12, ink: "Ink2");
    private readonly WrapPanel _legend = new();
    private readonly StackPanel _names;
    private (string Name, string Ink, bool Faint)[] _legendKeys = [];
    private string? _legendSelection;

    public ChartBlock(string title, string sub, TimeChart chart, UIElement? link = null)
    {
        Chart = chart;
        (_title, _sub) = (Ui.Head(title), Ui.Text(sub, 12.5, ink: "Ink2", margin: new(0, 2, 0, 0)));
        var top = new DockPanel { Margin = new(0, 0, 0, 8) };
        _legend.VerticalAlignment = VerticalAlignment.Bottom;
        SetDock(_legend, Dock.Right);
        _names = Ui.Stack(_title, _sub); top.Children.Add(_legend); top.Children.Add(_names);
        top.SizeChanged += (_, e) => { if (e.WidthChanged) Place(e.NewSize.Width); };
        SetDock(top, Dock.Top);
        Children.Add(top);
        var foot = new DockPanel { Margin = new(0, 6, 0, 0) };
        if (link is FrameworkElement l) { SetDock(l, Dock.Right); foot.Children.Add(l); }
        Caption.VerticalAlignment = VerticalAlignment.Center;
        foot.Children.Add(Caption);
        SetDock(foot, Dock.Bottom);
        Children.Add(foot);
        Children.Add(chart);
        AutomationProperties.SetName(chart, title);
    }

    /// <summary>Ao lado do título quando cabe. Se não cabe, embaixo dele e em quantas linhas precisar.</summary>
    private void Place(double width)
    {
        if (width <= 0) return;
        double need = 0; foreach (UIElement x in _legend.Children) { x.Measure(new(double.PositiveInfinity, double.PositiveInfinity)); need += x.DesiredSize.Width; }
        var beside = need + Math.Max(Wide(_title), Wide(_sub)) + 12 <= width;
        SetDock(_legend, beside ? Dock.Right : Dock.Bottom); _legend.Margin = beside ? new(0) : new(-20, 6, 0, 0);
        static double Wide(TextBlock t) { var c = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight }; c.Measure(new(double.PositiveInfinity, double.PositiveInfinity)); return c.DesiredSize.Width; }
    }

    public string Title { set { _title.Text = value; AutomationProperties.SetName(Chart, value); } }
    public string Sub { set { _sub.Text = value; _sub.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } }
    /// <summary>A legenda continua quando há um trecho escolhido.</summary>
    public bool KeepLegend { get; init; }

    public void Show(View v, params Line[] lines)
    {
        string? selection = !KeepLegend && v.Sel is { } s ? $"{v.Clock(s.From)} a {v.Clock(s.To)} selecionado" : null;
        var keysChanged = selection is null && (lines.Length != _legendKeys.Length ||
            lines.Where((l, i) => (l.Name, l.Ink, l.Faint) != _legendKeys[i]).Any());
        if (_legendSelection != selection || keysChanged)
        {
            _legendSelection = selection;
            _legend.Children.Clear();
            if (selection is not null) _legend.Children.Add(Ui.Text(selection, 12.5, ink: "Acc"));
            else
            {
                _legendKeys = [.. lines.Select(l => (l.Name, l.Ink, l.Faint))];
                foreach (var (name, ink, faint) in _legendKeys)
                {
                    Shape key = faint ? new Rectangle { Width = 14, Height = 1.5 } : new Ellipse { Width = 7, Height = 7 };
                    key.SetResourceReference(Shape.FillProperty, ink);
                    (key.VerticalAlignment, key.Margin) = (VerticalAlignment.Center, new(20, 2, 7, 0));
                    _legend.Children.Add(Ui.Across(key, Ui.Text(name, 12.5, ink: "Ink2")));
                }
            }
            Place(_names.Parent is FrameworkElement { ActualWidth: var w } ? w : 0);
        }
        if (!Chart.Busy) Chart.Selection = v.Sel;
        Chart.Show(v.From, v.To, v.S.Ground, [], lines);
        var min = float.PositiveInfinity;
        var max = float.NegativeInfinity;
        var count = 0;
        var sum = 0.0;
        if (lines.Length > 0)
            foreach (var v0 in lines[0].V)
            {
                if (!float.IsFinite(v0)) continue;
                min = Math.Min(min, v0); max = Math.Max(max, v0); sum += v0; count++;
            }
        AutomationProperties.SetHelpText(Chart, count == 0 ? "Sem dados no período" : $"Mínimo {min:0}, média {sum / count:0}, máximo {max:0} {Chart.Unit}. {v.Gaps()}");
    }
}
