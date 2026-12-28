using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lastro.Contracts;

namespace Lastro.App;

// As saídas de texto da janela. Estas classes ficam no lugar das do WPF dentro do projeto: quem lê o texto de volta recebe
// o que escreveu, em português, e a tela mostra no idioma escolhido.

internal class TextBlock : System.Windows.Controls.TextBlock
{
    private string _own = "";
    public new string Text { get => _own; set { _own = value ?? ""; base.Text = Lang.Show(_own); } }
}
internal class Button : System.Windows.Controls.Button
{
    private object? _own;
    public Button() => SetResourceReference(StyleProperty, typeof(System.Windows.Controls.Button));
    public new object Content { get => _own!; set { _own = value; base.Content = value is string s ? Lang.Show(s) : value; } }
}
internal class RadioButton : System.Windows.Controls.RadioButton
{
    private object? _own;
    public new object Content { get => _own!; set { _own = value; base.Content = value is string s ? Lang.Show(s) : value; } }
}
internal class CheckBox : System.Windows.Controls.CheckBox
{
    private object? _own;
    public new object Content { get => _own!; set { _own = value; base.Content = value is string s ? Lang.Show(s) : value; } }
}
internal class MenuItem : System.Windows.Controls.MenuItem
{
    private object? _own;
    public MenuItem() => SetResourceReference(StyleProperty, typeof(System.Windows.Controls.MenuItem));
    public new object Header { get => _own!; set { _own = value; base.Header = value is string s ? Lang.Show(s) : value; } }
}

internal static class AutomationProperties
{
    public static readonly DependencyProperty NameProperty = System.Windows.Automation.AutomationProperties.NameProperty;
    private static readonly DependencyProperty Own = DependencyProperty.RegisterAttached("OwnName", typeof(string), typeof(AutomationProperties));
    public static void SetName(DependencyObject o, string s) { o.SetValue(Own, s); System.Windows.Automation.AutomationProperties.SetName(o, Lang.Show(s)); }
    public static string GetName(DependencyObject o) => o.GetValue(Own) as string ?? System.Windows.Automation.AutomationProperties.GetName(o);
    public static void SetHelpText(DependencyObject o, string s) => System.Windows.Automation.AutomationProperties.SetHelpText(o, Lang.Show(s));
    public static void SetItemStatus(DependencyObject o, string s) => System.Windows.Automation.AutomationProperties.SetItemStatus(o, Lang.Show(s));
    public static string GetItemStatus(DependencyObject o) => System.Windows.Automation.AutomationProperties.GetItemStatus(o);
    public static void SetLiveSetting(DependencyObject o, System.Windows.Automation.AutomationLiveSetting s) => System.Windows.Automation.AutomationProperties.SetLiveSetting(o, s);
    public static void SetHeadingLevel(DependencyObject o, System.Windows.Automation.AutomationHeadingLevel l) => System.Windows.Automation.AutomationProperties.SetHeadingLevel(o, l);
}

internal static class MessageBox
{
    public static MessageBoxResult Show(string text, string title, MessageBoxButton b = MessageBoxButton.OK, MessageBoxImage i = MessageBoxImage.None, MessageBoxResult d = MessageBoxResult.None) => System.Windows.MessageBox.Show(Lang.Show(text), Lang.Show(title), b, i, d);
    public static MessageBoxResult Show(Window w, string text, string title, MessageBoxButton b = MessageBoxButton.OK, MessageBoxImage i = MessageBoxImage.None, MessageBoxResult d = MessageBoxResult.None) => System.Windows.MessageBox.Show(w, Lang.Show(text), Lang.Show(title), b, i, d);
}

internal static class Speech
{
    /// <summary>A dica do mouse é traduzida na hora de abrir.</summary>
    public static void Start() => EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler((o, _) =>
    {
        if (o is FrameworkElement { ToolTip: string s } e && Lang.Show(s) is var t && t != s) e.SetCurrentValue(FrameworkElement.ToolTipProperty, t);
    }));
    /// <returns>Verdadeiro se o idioma mudou.</returns>
    public static bool Follow()
    {
        var changed = Lang.Follow(UserPrefs.Now.Language);
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = Lang.Culture;
        return changed;
    }
    public const string Auto = "Igual ao do Windows";
    public static FrameworkElement Line(MainWindow w) => SettingsPage.Line("Idioma", "Language", Ui.Picker("Idioma", [Auto, "Português", "English"], () => UserPrefs.Now.Language switch { "en" => "English", "pt" => "Português", _ => Auto }, t =>
    {
        UserPrefs.Save(UserPrefs.Now with { Language = t switch { "English" => "en", Auto => "", _ => "pt" } });
        w.Dispatcher.BeginInvoke(() => { if (Follow()) w.Retheme(); });
    }));
}
