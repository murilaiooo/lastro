using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using Lastro.Contracts;
using Microsoft.Win32;

namespace Lastro.App;

internal static class Time
{
    public static CultureInfo Pt => Lang.Culture;
    /// <summary>O formato de data no idioma da tela: dia antes do mês em português, mês antes do dia em inglês.</summary>
    public static string F(string format) => !Lang.English ? format : format.Replace("dd/MM", "MM/dd").Replace("d 'de' MMMM", "MMMM d").Replace("d MMM yyyy", "MMM d, yyyy").Replace("ddd d", "ddd d").Replace("d MMM", "MMM d");
    /// <summary>Número digitado: aceita vírgula ou ponto.</summary>
    public static bool Read(string s, out double v) => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    /// <summary>Meia-noite local de uma data fixa. Todo pixel da régua é um número inteiro de passos a partir daqui.</summary>
    public static readonly DateTime Origin = new(2020, 1, 1);

    public static DateTime Local(long utcMs) => TimeZoneInfo.ConvertTimeFromUtc(DateTimeOffset.FromUnixTimeMilliseconds(utcMs).UtcDateTime, TimeZoneInfo.Local);
    public static long Utc(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(local)).ToUnixTimeMilliseconds();
    public static double Unit(long utcMs, int step) => (Local(utcMs) - Origin).TotalSeconds / step;
    public static long UtcOf(long unit, int step) => Utc(Origin.AddSeconds((double)unit * step));

    public static string Span(TimeSpan t) =>
        t.TotalDays >= 2 ? $"{t.TotalDays:0} dias" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00}" : t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} min" : $"{t.TotalSeconds:0} s";
    public static string Ms(long? ms) => ms is not { } v ? "–" : v < 1000 ? "0 s" : v >= 48 * 3_600_000L ? N(v / 3.6e6) + " h" : Span(TimeSpan.FromMilliseconds(v));
    public static string N(double? v, int digits = 0) => v is { } x && !double.IsNaN(x) ? x.ToString("N" + digits, Pt) : "–";
    /// <summary>Abaixo de 1 kWh, em Wh: "0,00 kWh" pareceria zero.</summary>
    public static string Kwh(double v) => v >= 1 ? N(v, 2) + " kWh" : N(v * 1000, v < .01 ? 1 : 0) + " Wh";
    public static string Bytes(double b) => b >= 1e12 ? N(b / 1e12, 2) + " TB" : b >= 1e9 ? N(b / 1e9, 1) + " GB" : b >= 1e6 ? N(b / 1e6) + " MB" : N(b / 1e3) + " kB";
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (Command.Wanted(args)) { Environment.ExitCode = Command.Run(args); return; }
        var captureIndex = Array.IndexOf(args, "--captura");
        var shot = captureIndex >= 0;
        var dev = args.Contains("--dev");
        if (shot && (captureIndex + 1 >= args.Length || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LASTRO_TELA")))) { Environment.ExitCode = 2; return; }
        if (!WindowActivation.TryParse(args, out var action)) { Environment.ExitCode = 2; return; }
        var instance = shot ? null : new WindowActivation(dev);
        if (instance is { First: true } && action.Kind == WindowAction.Show && Newer.Ready(dev) is { } newer)
        {
            instance.Dispose(); // a janela nova precisa ser a primeira
            if (Newer.Launch(newer, args)) return;
            instance = new(dev);
        }
        using var one = instance;
        if (shot) { var seen = new HashSet<string>(); Lang.Missed = t => { if (seen.Add(t)) try { System.IO.File.AppendAllText(System.IO.Path.Combine(args[captureIndex + 1], "sem-ingles.txt"), t.Replace("\n", "\\n") + "\n"); } catch (System.IO.IOException) { } }; }
        if (instance is { First: false }) { Environment.ExitCode = instance.Send(action); return; }
        if (action.Kind != WindowAction.Show) { Environment.ExitCode = 1; return; }
        UserPrefs.Refresh(); Speech.Follow(); Speech.Start(); CultureInfo.CurrentUICulture = Time.Pt;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Time.Pt.Name)));
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            // Gravando as telas não há ninguém para fechar o aviso: vai para um arquivo
            if (Array.IndexOf(args, "--captura") is >= 0 and var at && at + 1 < args.Length) { System.IO.File.AppendAllText(System.IO.Path.Combine(args[at + 1], "erros.txt"), e.Exception + "\n\n"); e.Handled = true; return; }
            if (Breaker.On) { Breaker.Failed(e.Exception); e.Handled = true; return; }
            MessageBox.Show("Algo falhou nesta tela, e a gravação continua no serviço.\n\n" + e.Exception.Message, "Lastro", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new("/Lastro;component/Theme.xaml", UriKind.Relative)));
        if (args.Contains("--escuro") || args.Contains("--claro")) Theme.Apply(app, args.Contains("--escuro")); else Theme.Apply();
        // A tela pedida na abertura já faz perguntas ao gravador enquanto a janela é montada. Sem isto, antes de app.Run, a resposta
        // chega em outra linha de execução, mexe na tela de lá e o Lastro fecha
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        var w = new MainWindow(PipeClient.FromArgs(args), args);
        if (instance is not null)
        {
            if (!dev) { _ = System.Threading.Tasks.Task.Run(Awake.Up); AppUpdate.Clean(); } // fechado por completo antes: volta tudo junto
            instance.Listen(w);
            if (!dev && !args.Contains("--sem-bandeja")) Icon();
        }
        Newer.Confirm(w);
        app.Run(w);
    }

    /// <summary>Sem o ícone da bandeja não há medida de uso. Abrir o aplicativo o traz de volta. O próprio agente recusa uma segunda cópia.</summary>
    internal static void Icon()
    {
        var exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lastro", "Lastro.Agent.exe");
        try { if (System.IO.File.Exists(exe)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}

internal static class Theme
{
    public static bool Dark { get; private set; }

    /// <param name="dark">Nulo segue o Windows.</param>
    public static void Apply(Application app, bool? dark)
    {
        Dark = dark ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        // Grafite neutro. Cor aparece só em dado e em estado: navegação e botão usam tinta e papel.
        // Back é a moldura, Plot é o conteúdo, Pri é a ação principal e o que está escolhido
        Fill(app.Resources, Dark);
    }
    /// <summary>Cores do tema escuro só para uma parte da tela.</summary>
    public static void OnlyDark(ResourceDictionary r) => Fill(r, true);
    private static void Fill(ResourceDictionary to, bool dark)
    {
        foreach (var (k, light, night) in new[]
        {
            ("Back", "#EDEEEC", "#131412"), ("Plot", "#FBFBFA", "#1B1C1A"), ("Ink", "#1B1D19", "#EDEDE8"), ("Ink2", "#565A52", "#A8ABA2"),
            ("Rule", "#DCDED8", "#2D2F2B"), ("Edge", "#C6C9C1", "#3D403A"), ("Ctl", "#767B70", "#7C8076"), ("Focus", "#1460B0", "#8CC2FF"),
            ("Acc", "#2C7230", "#8FCC84"), ("Warn", "#865200", "#F0B95A"), ("Crit", "#B0261F", "#FF8D80"), ("Down", "#1E62AC", "#7FB4F2"), ("Up", "#7A45A3", "#CDA2EC"),
            ("Sel", "#E0E2DC", "#2F312D"), ("Hover", "#E8E9E5", "#252724"), ("Idle", "#80857A", "#6D7168"), ("Pri", "#1B1D19", "#EDEDE8"), ("OnPri", "#FBFBFA", "#1B1C1A"),
            // Uma cor por área do PC, a mesma em todas as telas. Ordem conferida nos dois temas, inclusive para daltonismo. Só em desenho: texto usa tinta
            ("ACpu", "#257DE0", "#4A94EA"), ("AGpu", "#1F8A2E", "#3FAE4C"), ("AFan", "#D6498A", "#E2508F"), ("AMem", "#7A4FD0", "#9F80EE"), ("ADisk", "#E0601C", "#E8702E"), ("ANet", "#00A3A8", "#19A9AD"), ("APower", "#B98200", "#C79210"),
            ("ATime", "#5F7186", "#93A5BB"), ("ADisk2", "#8F3A0C", "#FFC09A"), ("ANet2", "#0B5F63", "#94E2E4"),
            // Uma cor por sensor escolhido, na ordem, com contraste verificado nos dois temas. Não dizem estado
            ("S1", "#286BB5", "#6FAEF7"), ("S2", "#2C7230", "#8FCC84"), ("S3", "#AC4815", "#EA9050"), ("S4", "#B0407C", "#EE81B7"), ("S5", "#646F14", "#A5B439"), ("S6", "#7B56C2", "#B891F5"),
        })
        {
            var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(dark ? night : light));
            b.Freeze();
            to[k] = b;
        }
    }
    public static void Apply() => Apply(Application.Current, UserPrefs.Now.Theme switch { "claro" => false, "escuro" => true, _ => null });
}
