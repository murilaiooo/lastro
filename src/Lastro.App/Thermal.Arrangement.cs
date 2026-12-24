using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Lastro.App;

internal static class Arrangement
{
    public static T[] Ordered<T>(IEnumerable<T> defaults, string[]? keys, Func<T, string> key)
    {
        if (keys is not { Length: > 0 }) return defaults.ToArray();
        var rank = keys.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i, StringComparer.Ordinal);
        return defaults.OrderBy(x => rank.GetValueOrDefault(key(x), int.MaxValue)).ToArray();
    }

    public static string[] Move(string[] full, string[] visible, string current, int by)
    {
        var index = Array.IndexOf(visible, current);
        if (index < 0 || index + by < 0 || index + by >= visible.Length) return full;
        var i = Array.IndexOf(full, current);
        var j = Array.IndexOf(full, visible[index + by]);
        if (i < 0 || j < 0) return full;
        var result = (string[])full.Clone();
        (result[i], result[j]) = (result[j], result[i]);
        return result;
    }

    public static void Menu(UIElement at, params (string Text, bool Enabled, Action Action)[] actions)
    {
        var menu = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
        foreach (var (text, enabled, action) in actions)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
