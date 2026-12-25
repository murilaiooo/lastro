using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Lastro.App;

/// <summary>Barras de tempo por hora ou dia. Passar o mouse, ou as setas, dizem o valor.</summary>
internal sealed class Bars : Drawn
{
    private long _from, _to;
    private int _step = 3600, _at = -1;
    private int _top;
    private (long Start, long Ms)[] _v = [];
    public Bars() { Height = 118; Focusable = true; FocusVisualStyle = null; }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    public void Show(long from, long to, int step, long[] start, long[] ms)
    {
        (_from, _to, _step) = (from, Math.Max(from + step * 1000L, to), step);
        _v = [.. start.Zip(ms).Where(x => x.Second > 0)];
        _top = 0;
        for (var i = 1; i < _v.Length; i++) if (_v[i].Ms > _v[_top].Ms) _top = i;
        _at = -1;
        AutomationProperties.SetHelpText(this, _v.Length == 0 ? "Sem uso no período" : string.Join(". ", _v.OrderByDescending(x => x.Ms).Take(5).Select(Say)));
        InvalidateVisual();
    }
    private string Say((long Start, long Ms) b) => $"{Time.Local(b.Start).ToString(_step >= 86_400 ? Time.F("ddd, d MMM") : _to - _from > 86_400_000 ? "ddd, HH:mm" : "HH:mm", Time.Pt)}: {Time.Ms(b.Ms)}";

    private Rect Box(int i)
    {
        double w = ActualWidth, one = w * _step * 1000 / (_to - _from), h = ActualHeight - 40, top = _v[_top].Ms;
        return new(Math.Max(0, (double)(_v[i].Start - _from) / (_to - _from) * w), 20 + h * (1 - _v[i].Ms / top), Math.Max(2, one - Math.Clamp(one * .18, 1, 4)), Math.Max(2, h * _v[i].Ms / top));
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        if (ActualWidth < 60 || _to == 0) return;
        var y = ActualHeight - 20;
        H(dc, B("Rule"), y, 0, ActualWidth);
        if (_v.Length == 0) { dc.DrawText(T("Sem uso no período"), new(0, 24)); return; }
        dc.DrawText(T((_at < 0 ? "Maior · " : "") + Say(_v[_at >= 0 ? _at : _top]), _at < 0 ? "Ink2" : "Ink"), new(0, 0));
        var bar = Fade("Acc", 1, 20, y, .45);
        for (var i = 0; i < _v.Length; i++)
        {
            var dim = _at >= 0 && i != _at;
            if (dim) dc.PushOpacity(.45);
            dc.DrawRoundedRectangle(bar, null, Box(i), 4, 4);
            if (dim) dc.Pop();
        }
        var edge = -100.0;
        foreach (var (at, text) in Ticks(_from, _to, ActualWidth))
        {
            var t = T(text);
            var x = Math.Clamp((double)(Time.Utc(at) - _from) / (_to - _from) * ActualWidth, 0, ActualWidth - t.Width);
            if (x < edge + 8) continue;
            dc.DrawText(t, new(x, y + 4));
            edge = x + t.Width;
        }
        if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(B("Focus"), 2), new(1, 1, ActualWidth - 2, ActualHeight - 2), 4, 4);
    }

    private void At(int i) { if (i != _at) { _at = i; InvalidateVisual(); } }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        for (int i = 0; i < _v.Length; i++)
        {
            var b = Box(i);
            if (x >= b.Left - 1 && x <= b.Right + 3) { At(i); return; }
        }
        At(-1);
    }
    protected override void OnMouseLeave(MouseEventArgs e) => At(-1);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || _v.Length == 0) return;
        e.Handled = true;
        At(Math.Clamp(_at + (e.Key == Key.Left ? -1 : 1), 0, _v.Length - 1));
        Announce(Say(_v[_at]));
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { _at = -1; InvalidateVisual(); }
}

/// <summary>Uma barra por processador lógico, agora.</summary>
internal sealed class Cores : Drawn
{
    private float[] _v = [];
    public Cores() { Height = 56; AutomationProperties.SetName(this, "Uso de cada processador lógico agora"); }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
    public void Show(float[]? v)
    {
        _v = v ?? [];
        AutomationProperties.SetHelpText(this, _v.Length == 0 ? "Sem leitura" : $"Mais ocupado {_v.Max():0} %, média {_v.Average():0} %");
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (_v.Length == 0) { dc.DrawText(T("Sem leitura"), new(0, 18)); return; }
        double one = ActualWidth / _v.Length, w = Math.Max(1, one - Math.Clamp(one * .25, 1, 4));
        var core = Fade("ACpu", 1, 0, ActualHeight, .5);
        for (var i = 0; i < _v.Length; i++)
        {
            dc.DrawRoundedRectangle(B("Back"), null, new(i * one, 0, w, ActualHeight), 3, 3);
            var h = Math.Max(1.5, ActualHeight * _v[i] / 100);
            dc.DrawRoundedRectangle(core, null, new(i * one, ActualHeight - h, w, h), Math.Min(3, h / 2), Math.Min(3, h / 2));
        }
    }
}
