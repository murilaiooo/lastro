using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Lastro.App;

/// <summary>Barra fina de andamento. Com porcentagem, enche. Sem, um trecho corre de um lado ao outro: está trabalhando, e o quanto falta ninguém disse.</summary>
internal sealed class Flow : FrameworkElement
{
    private static readonly DependencyProperty AtProperty = DependencyProperty.Register("at", typeof(double), typeof(Flow), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private int? _value = 0; private bool _runs;
    public Flow() { Height = 4; HorizontalAlignment = HorizontalAlignment.Stretch; Loaded += (_, _) => Set(false); Unloaded += (_, _) => Stop(); IsVisibleChanged += (_, _) => { if (IsVisible) Set(false); else Stop(); }; }
    public int? Value { get => _value; set { if (_value == value && (_value is not null || _runs)) return; _value = value; if (IsLoaded) Set(true); } }
    private void Stop() { BeginAnimation(AtProperty, null); _runs = false; }
    private void Set(bool smooth)
    {
        if (!IsVisible) return;
        if (_value is { } v)
        {
            var from = _runs ? 0 : (double)GetValue(AtProperty); _runs = false; var to = Math.Clamp(v / 100.0, 0, 1);
            if (smooth && Moving.On) BeginAnimation(AtProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(400)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else { BeginAnimation(AtProperty, null); SetValue(AtProperty, to); }
        }
        else if (!_runs)
        {
            _runs = true;
            if (Moving.On) BeginAnimation(AtProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            else { BeginAnimation(AtProperty, null); SetValue(AtProperty, .5); }
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var (w, h, at) = (ActualWidth, ActualHeight, (double)GetValue(AtProperty)); if (w <= 0) return;
        var all = new RectangleGeometry(new(0, 0, w, h), h / 2, h / 2);
        dc.PushClip(all); dc.DrawRectangle((Brush)FindResource("Rule"), null, new(0, 0, w, h));
        var part = w * .3; var fill = _runs ? new Rect(at * (w + part) - part, 0, part, h) : new Rect(0, 0, w * at, h);
        if (fill.Width > 0) dc.DrawRoundedRectangle((Brush)FindResource("Pri"), null, fill, h / 2, h / 2);
        dc.Pop();
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer(Flow f) : FrameworkElementAutomationPeer(f), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.RangeValue && f._value is not null ? this : base.GetPattern(p);
        public bool IsReadOnly => true; public double LargeChange => 0; public double SmallChange => 0; public double Maximum => 100; public double Minimum => 0; public double Value => f._value ?? 0;
        public void SetValue(double value) => throw new InvalidOperationException();
    }
}
