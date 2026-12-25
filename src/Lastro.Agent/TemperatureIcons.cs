using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Lastro.Contracts;
using Lastro.Core.Thermal;

namespace Lastro.Agent;

internal static partial class Program
{
    private const int WmTemperatureTray = 0x8002, WmTemperatureRefresh = 0x8003;
    private sealed record TemperatureTrayValue(string Id, string PixelText, string Tip);
    private sealed class TemperatureTrayIcon(Guid item)
    {
        public Guid Item { get; } = item;
        public bool Registered { get; set; }
        public string PixelText { get; set; } = "";
        public string Tip { get; set; } = "";
        public int Size { get; set; }
        public nint Handle { get; set; }
    }

    private static TemperatureTrayValue[] _temperatureValues = [];
    private static readonly Dictionary<string, TemperatureTrayIcon> TemperatureTray = [];

    private static void PublishTemperatures(UserPrefs prefs, ThermalLive? heat)
    {
        var keys = prefs.TrayTemperatures ?? [];
        if (keys.Length == 0 && Volatile.Read(ref _temperatureValues).Length == 0) return;
        var values = new List<TemperatureTrayValue>(keys.Length);
        foreach (var key in keys)
        {
            if (!long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) continue;
            var s = heat?.Sensors.FirstOrDefault(s => s.Id == id && s.Kind == SensorKind.Temperature);
            double? reading = s is { Present: true, Why: Quality.Good, Value: { } value } &&
                s.AgeMs <= Math.Max(2000L, s.CadenceMs * 2L + 1000) && double.IsFinite(value) ? value : null;
            var display = reading is { } c ? TemperatureDisplay.Format(c, prefs.Fahrenheit, 1) : "sem leitura";
            var glyph = reading is { } gc ? Math.Round(TemperatureDisplay.ToDisplay(gc, prefs.Fahrenheit)).ToString("0", CultureInfo.InvariantCulture) : "-";
            if (glyph.Length > 3) glyph = "-";
            var name = s is { } sensor ? $"{sensor.Title} · {sensor.Hardware}" : "Sensor de temperatura";
            const int maxTip = 127;
            var suffix = " · " + display + (heat?.Simulated == true ? " · simulado" : "");
            if (name.Length + suffix.Length > maxTip)
            {
                var end = maxTip - suffix.Length - 1;
                if (char.IsHighSurrogate(name[end - 1])) end--;
                name = name[..end] + "…";
            }
            values.Add(new(key, glyph, name + suffix));
        }
        Volatile.Write(ref _temperatureValues, values.ToArray());
        PostMessageW(_hwnd, WmTemperatureRefresh, 0, 0);
    }

    // Ícones e HICON pertencem à thread da janela da bandeja.
    private static void UpdateTemperatures()
    {
        var values = Volatile.Read(ref _temperatureValues);
        foreach (var key in TemperatureTray.Keys.Where(k => values.All(v => v.Id != k)).ToArray())
        {
            RemoveTemperatureIcon(TemperatureTray[key]);
            TemperatureTray.Remove(key);
        }
        if (values.Length == 0) return;
        var size = Math.Clamp(GetSystemMetrics(49), 16, 64);
        foreach (var value in values)
        {
            if (!TemperatureTray.TryGetValue(value.Id, out var icon))
            {
                var hash = SHA256.HashData(Encoding.UTF8.GetBytes("Lastro.Temperatura/" + (_args.Contains("--dev") ? "dev/" : "user/") + value.Id));
                TemperatureTray[value.Id] = icon = new(new Guid(hash.AsSpan(0, 16)));
            }
            var changed = icon.Handle == 0 || icon.PixelText != value.PixelText || icon.Size != size;
            if (changed && DrawThermometerIcon(value.PixelText, size) is var handle && handle != 0)
            {
                if (icon.Handle != 0) DestroyIcon(icon.Handle);
                icon.Handle = handle;
                icon.PixelText = value.PixelText;
                icon.Size = size;
            }
            if (icon.Registered && !changed && icon.Tip == value.Tip) continue;
            icon.Tip = value.Tip;
            var data = TemperatureIconData(icon);
            if (!icon.Registered || !Shell_NotifyIconW(1, ref data))
            {
                icon.Registered = Shell_NotifyIconW(0, ref data);
                if (icon.Registered) Shell_NotifyIconW(4, ref data);
            }
        }
    }

    private static NotifyData TemperatureIconData(TemperatureTrayIcon icon) => new()
    {
        Size = Marshal.SizeOf<NotifyData>(), Hwnd = _hwnd, Item = icon.Item, Message = WmTemperatureTray,
        Id = 2, Flags = 0x20 | 0x80 | 1 | 2 | 4, Icon = icon.Handle != 0 ? icon.Handle : _icon,
        Tip = Lang.Show(icon.Tip), Info = "", Title = "", Version = 4,
    };

    private static void RestoreTemperatures()
    {
        foreach (var icon in TemperatureTray.Values) icon.Registered = false;
        UpdateTemperatures();
    }

    private static void RemoveTemperatureIcon(TemperatureTrayIcon icon)
    {
        var data = TemperatureIconData(icon);
        if (icon.Registered) Shell_NotifyIconW(2, ref data);
        if (icon.Handle != 0) DestroyIcon(icon.Handle);
    }

    private static void DeleteTemperatures()
    {
        foreach (var icon in TemperatureTray.Values) RemoveTemperatureIcon(icon);
        TemperatureTray.Clear();
    }

    // Dígitos 4 × 7, com contraste próprio nas barras claras e escuras de 16 pixels.
    private static readonly string[] Digits = ["6999996", "2622227", "691248F", "6912196", "915F111", "F88E196", "688E996", "F112244", "6996996", "6997166"];
    private static string Digit(char c) => c is >= '0' and <= '9' ? Digits[c - '0'] : "000F000";
    private static nint DrawThermometerIcon(string text, int size)
    {
        const int fill = unchecked((int)0xff123e3a), empty = unchecked((int)0xff354349), white = unchecked((int)0xfff4f6f7);
        var info = new BitmapHeader { Size = 40, Width = size, Height = -size, Planes = 1, BitCount = 32 };
        var color = CreateDIBSection(0, ref info, 0, out var pixels, 0, 0);
        var mask = CreateBitmap(size, size, 1, 1, new byte[(((size + 15) / 16) * 2) * size]);
        try
        {
            if (color == 0 || mask == 0 || pixels == 0) return 0;
            var data = new int[size * size];
            var background = text == "-" ? empty : fill;
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    if ((x > 0 && x < size - 1) || (y > 0 && y < size - 1)) data[y * size + x] = background;
            var scale = Math.Max(1, (size - 2) / Math.Max(7, 5 * text.Length - 1));
            var left = (size - (5 * text.Length - 1) * scale) / 2;
            var top = (size - 7 * scale) / 2;
            foreach (var c in text)
            {
                var digit = Digit(c);
                for (var y = 0; y < 7; y++)
                {
                    var row = digit[y] <= '9' ? digit[y] - '0' : 15;
                    for (var x = 0; x < 4; x++)
                        if ((row & (8 >> x)) != 0)
                            for (var dy = 0; dy < scale; dy++)
                                data.AsSpan((top + y * scale + dy) * size + left + x * scale, scale).Fill(white);
                }
                left += 5 * scale;
            }
            Marshal.Copy(data, 0, pixels, data.Length);
            var icon = new IconBitmap { Icon = 1, Mask = mask, Color = color };
            return CreateIconIndirect(ref icon);
        }
        finally
        {
            if (mask != 0) DeleteObject(mask);
            if (color != 0) DeleteObject(color);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct IconBitmap { public int Icon, HotX, HotY; public nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int DpiX, DpiY;
        public uint ColorsUsed, ImportantColors;
    }
    [DllImport("user32")] private static extern bool PostMessageW(nint h, int message, nint w, nint l);
    [DllImport("user32")] private static extern nint CreateIconIndirect(ref IconBitmap icon);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader info, uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, byte[] data);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint gdi);
}
