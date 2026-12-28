using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Lastro.Core.Machine;

namespace Lastro.App;

/// <param name="Slot">Lugar no Windows. De 0 a 3 no XInput, e de 100 em diante nos outros.</param>
internal sealed record Pad(int Slot, string Name, bool Xbox, bool Sony, int Buttons);

/// <summary>Controles ligados e o que eles informam agora. Só lê, menos a vibração, que a pessoa pede.</summary>
internal static class Pads
{
    private static int _tick; internal static bool Still; // no exemplo, as alavancas param quando a pessoa mede a folga
    public static Pad[] List()
    {
        if (Machine.Sample) return [new(0, "Controle", true, false, 14)];
        var l = new List<Pad>();
        try
        {
            for (var i = 0; i < 4; i++) if (XInputGetState(i, out _) == 0) l.Add(new(i, i == 0 ? "Controle" : $"Controle {i + 1}", true, false, 14));
            // Os do Xbox aparecem também na lista antiga: ela só completa com os de outras marcas
            for (var i = 0u; i < 16; i++)
            {
                var s = Info(); if (joyGetPosEx(i, ref s) != 0 || joyGetDevCapsW(i, out var c, Marshal.SizeOf<JoyCaps>()) != 0) continue;
                var sony = c.Maker == 0x054C; if (c.Maker == 0x045E || !sony && l.Any(p => p.Xbox) || c.Axes < 2) continue;
                l.Add(new(100 + (int)i, sony ? c.Product switch { 0x0CE6 or 0x0DF2 => "Controle do PlayStation 5", _ => "Controle do PlayStation 4" } : "Controle", false, sony, (int)c.Buttons));
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return [.. l];
    }
    /// <returns>Nulo quando o controle saiu.</returns>
    public static PadState? Now(Pad p)
    {
        if (Machine.Sample) { var t = ++_tick / 40.0; return Gamepad.FromXInput((ushort)((t % 6) switch { < 1 => 0x1000, < 2 => 0x2000, < 3 => 0x0001, < 4 => 0x4000, < 5 => 0x0200, _ => 0 }), (byte)(127 + 127 * Math.Sin(t)), 0, (short)(Still ? 700 : 26000 * Math.Cos(t)), (short)(Still ? 400 : 26000 * Math.Sin(t)), 900, -700); }
        if (p.Xbox) return XInputGetState(p.Slot, out var s) == 0 ? Gamepad.FromXInput(s.Buttons, s.Lt, s.Rt, s.Lx, s.Ly, s.Rx, s.Ry) : null;
        var j = Info(); return joyGetPosEx((uint)(p.Slot - 100), ref j) == 0 ? Gamepad.FromJoystick(j.X, j.Y, j.Z, j.R, j.U, j.V, j.Buttons, j.Hat, p.Sony, p.Buttons) : null;
    }
    public static async Task Shake(Pad p)
    {
        if (!p.Xbox || Machine.Sample || Tweaker.Rehearsal) return;
        var v = new Rumble { Left = 40000 }; XInputSetState(p.Slot, ref v); await Task.Delay(600); v = new() { Right = 40000 }; XInputSetState(p.Slot, ref v); await Task.Delay(600); v = default; XInputSetState(p.Slot, ref v);
    }
    private static JoyInfo Info() => new() { Size = Marshal.SizeOf<JoyInfo>(), Flags = 0xFF, Hat = 65535 };
    [StructLayout(LayoutKind.Sequential)] private struct XState { public uint Packet; public ushort Buttons; public byte Lt, Rt; public short Lx, Ly, Rx, Ry; }
    [StructLayout(LayoutKind.Sequential)] private struct Rumble { public ushort Left, Right; }
    [StructLayout(LayoutKind.Sequential)] private struct JoyInfo { public int Size; public uint Flags, X, Y, Z, R, U, V, Buttons, Number, Hat, A, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct JoyCaps
    {
        public ushort Maker, Product; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Xmin, Xmax, Ymin, Ymax, Zmin, Zmax, Buttons, PeriodMin, PeriodMax, Rmin, Rmax, Umin, Umax, Vmin, Vmax, Caps, MaxAxes, Axes, MaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Oem;
    }
    [DllImport("xinput1_4")] private static extern int XInputGetState(int user, out XState s);
    [DllImport("xinput1_4")] private static extern int XInputSetState(int user, ref Rumble v);
    [DllImport("winmm")] private static extern int joyGetPosEx(uint id, ref JoyInfo i);
    [DllImport("winmm", CharSet = CharSet.Unicode)] private static extern int joyGetDevCapsW(nuint id, out JoyCaps c, int size);
}

/// <summary>O desenho do controle, com o que está apertado aceso. O lugar das peças segue o controle: alavanca esquerda em cima no Xbox, as duas embaixo no PlayStation.</summary>
internal sealed class PadView : FrameworkElement
{
    private PadState? _s; private readonly bool _sony; private readonly HashSet<string> _seen;
    public PadView(bool sony, HashSet<string> seen) { (_sony, _seen, Height, MaxWidth) = (sony, seen, 290, 460); AutomationProperties.SetName(this, "Desenho do controle"); }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
    public void Put(PadState? s) { if (_s is { } a && s is { } b && a.Down == b.Down && Math.Abs(a.LeftX - b.LeftX) + Math.Abs(a.LeftY - b.LeftY) + Math.Abs(a.RightX - b.RightX) + Math.Abs(a.RightY - b.RightY) + Math.Abs(a.LeftTrigger - b.LeftTrigger) + Math.Abs(a.RightTrigger - b.RightTrigger) < .004) return; _s = s; InvalidateVisual(); }
    private Brush B(string k) => (Brush)FindResource(k);
    private static readonly Geometry Shell = Geometry.Parse("M 122,70 C 150,62 176,66 192,74 L 268,74 C 284,66 310,62 338,70 C 372,80 392,130 402,186 C 410,232 396,262 368,262 C 340,262 326,232 306,212 C 296,203 286,200 270,200 L 190,200 C 174,200 164,203 154,212 C 134,232 120,262 92,262 C 64,262 50,232 58,186 C 68,130 88,80 122,70 Z");
    protected override void OnRender(DrawingContext dc)
    {
        var k = Math.Min(ActualWidth / 460, ActualHeight / 290); if (k <= 0) return; dc.PushTransform(new TranslateTransform((ActualWidth - 460 * k) / 2, 0)); dc.PushTransform(new ScaleTransform(k, k));
        Brush line = B("Rule"), ink = B("Ink2"), on = B("Acc"), back = B("Back"), text = B("Ink"); var edge = new Pen(ink, 1.6); var thin = new Pen(ink, 1.2);
        bool Is(string n) => _s is { } s && Array.IndexOf(s.Names, n) is >= 0 and var i && s.Is(i);
        Trigger(108, _s?.LeftTrigger ?? 0); Trigger(292, _s?.RightTrigger ?? 0);
        Bar(100, _sony ? "L1" : "LB"); Bar(284, _sony ? "R1" : "RB");
        dc.DrawGeometry(B("Plot"), edge, Shell);
        var (l, r, cross) = _sony ? (new Point(180, 172), new Point(280, 172), new Point(124, 122)) : (new Point(130, 118), new Point(276, 168), new Point(184, 168)); var face = new Point(334, 118);
        Stick(l, _s?.LeftX ?? 0, _s?.LeftY ?? 0, _sony ? "L3" : "Alavanca esquerda"); Stick(r, _s?.RightX ?? 0, _s?.RightY ?? 0, _sony ? "R3" : "Alavanca direita");
        foreach (var (n, dx, dy) in new[] { ("Cima", 0, -14), ("Baixo", 0, 14), ("Esquerda", -14, 0), ("Direita", 14, 0) }) dc.DrawRoundedRectangle(Is(n) ? on : Used(n) ? B("Edge") : back, thin, new(cross.X + dx - 7, cross.Y + dy - 7, 14, 14), 3, 3);
        foreach (var (n, sign, dx, dy) in _sony ? new[] { ("Triângulo", "△", 0, -20), ("Xis", "✕", 0, 20), ("Quadrado", "□", -20, 0), ("Bolinha", "○", 20, 0) } : [("Y", "Y", 0, -20), ("A", "A", 0, 20), ("X", "X", -20, 0), ("B", "B", 20, 0)])
        { var c = new Point(face.X + dx, face.Y + dy); dc.DrawEllipse(Is(n) ? on : Used(n) ? B("Edge") : back, thin, c, 11, 11); var t = new FormattedText(sign, Time.Pt, FlowDirection.LeftToRight, new("Segoe UI Symbol"), 11.5, Is(n) ? back : text, 1.25); dc.DrawText(t, new(c.X - t.Width / 2, c.Y - t.Height / 2)); }
        Small(210, _sony ? "Create" : "Exibir"); Small(250, _sony ? "Options" : "Menu"); if (_sony) { dc.DrawEllipse(Is("PS") ? on : back, thin, new(230, 176), 8, 8); dc.DrawRoundedRectangle(Is("Touchpad") ? on : null, thin, new(196, 82, 68, 22), 5, 5); }
        dc.Pop(); dc.Pop();
        bool Used(string n) => _seen.Contains(n);
        void Trigger(double x, double v) { dc.DrawRoundedRectangle(back, thin, new(x, 4, 60, 28), 6, 6); if (v > .01) dc.DrawRoundedRectangle(on, null, new(x + 2, 6 + 24 * (1 - v), 56, 24 * v), 4, 4); }
        void Bar(double x, string n) => dc.DrawRoundedRectangle(Is(n) ? on : Used(n) ? B("Edge") : back, thin, new(x, 42, 76, 16), 7, 7);
        void Small(double x, string n) => dc.DrawRoundedRectangle(Is(n) ? on : Used(n) ? B("Edge") : back, thin, new(x - 8, 116, 16, 9), 4, 4);
        void Stick(Point c, double x, double y, string n) { dc.DrawEllipse(back, edge, c, 27, 27); var d = Math.Max(1, Math.Sqrt(x * x + y * y)); dc.DrawEllipse(Is(n) ? on : Used(n) ? B("Edge") : B("Plot"), thin, new(c.X + x / d * 15, c.Y - y / d * 15), 13, 13); dc.DrawEllipse(on, null, new(c.X + x / d * 15, c.Y - y / d * 15), 3.5, 3.5); }
    }
}
