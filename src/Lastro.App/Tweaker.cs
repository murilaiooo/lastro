using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core.Machine;
using Microsoft.Win32;

namespace Lastro.App;

/// <param name="Failed">O que não ficou como pedido depois de reler o Windows.</param>
internal sealed record TweakResult(int Done, string[] Failed, string? Why = null);

/// <summary>
/// Liga e desfaz os ajustes do Windows, só quando a pessoa clica. O que é dela é gravado aqui mesmo. O que é do PC inteiro vai numa segunda cópia do Lastro,
/// aberta com o Sim do Windows, que só aceita ajustes da lista e fecha em seguida.
/// </summary>
internal static class Tweaker
{
    public const string Word = "--ajustar-pc";
    private static readonly string FileName = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "otimizacoes.json");
    private static Dictionary<string, TweakPast> _past = Load();
    public static bool Working { get; private set; }
    public static event Action? Changed;
    /// <summary>A captura de telas aperta os botões sozinha. Com os dados de verdade, ela nunca pode mudar nada.</summary>
    internal static readonly bool Rehearsal = !Machine.Sample && Environment.GetCommandLineArgs().Contains("--captura");
    private static readonly Dictionary<(string, string), string> Pretend = new() { [(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled")] = "0", [(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt")] = "0" };

    public static string? Read(TweakValue v)
    {
        if (Machine.Sample) return Pretend.GetValueOrDefault((v.Key, v.Part ?? v.Name));
        try { using var root = RegistryKey.OpenBaseKey(v.Hive == Hive.User ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64); using var k = root.OpenSubKey(v.Key); var had = Say(k?.GetValue(v.Name)); return v.Part is { } p ? Inside.Get(had, p) : had; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
    private static string? Say(object? o) => o switch { null => null, int i => unchecked((uint)i).ToString(System.Globalization.CultureInfo.InvariantCulture), string s => s, _ => "?" };
    public static bool On(Tweak t) => Tweaks.On(t, Read);
    public static Tweak[] Left() => Tweaks.Left(Read);
    /// <summary>Os que o Lastro ligou e continuam ligados: são os que "Desfazer tudo" leva.</summary>
    public static Tweak[] Mine() => [.. Tweaks.All.Where(t => _past.ContainsKey(t.Id) && On(t))];

    public static Task<TweakResult> TurnOn(Tweak[] which) => Change(which, true);
    public static Task<TweakResult> TurnOff(Tweak[] which) => Change(which, false);

    private static async Task<TweakResult> Change(Tweak[] which, bool on)
    {
        if (Working || which.Length == 0) return new(0, []);
        if (Rehearsal) return new(0, [.. which.Select(t => t.Name)], "Isto é só um ensaio");
        Working = true; Changed?.Invoke();
        try
        {
            var todo = which.Where(t => On(t) != on).ToArray(); string? why = null;
            var work = todo.Select(t => (T: t, W: on ? Tweaks.TurnOn(t, Read) : Tweaks.TurnOff(t, _past.GetValueOrDefault(t.Id), Read))).ToArray();
            if (Machine.Sample) { foreach (var w in work.SelectMany(x => x.W)) { if (w.To is null) Pretend.Remove((w.Value.Key, w.Value.Part ?? w.Value.Name)); else Pretend[(w.Value.Key, w.Value.Part ?? w.Value.Name)] = w.To; } await Task.Delay(700); }
            // O valor antigo vai para o disco antes de qualquer mudança. Sem conseguir guardar, nada muda
            if (on) { var next = new Dictionary<string, TweakPast>(_past); foreach (var t in todo) next[t.Id] = Tweaks.Remember(t, Read, DateTime.Now); if (!Machine.Sample && !Save(next)) return new(0, [.. todo.Select(t => t.Name)], "Não deu para guardar o estado de antes. Nada mudou"); _past = next; }
            if (!Machine.Sample)
            {
                // Cada ajuste vai inteiro por um caminho só: nunca metade aqui e metade lá
                await Task.Run(() => { foreach (var w in work.Where(x => !x.T.Admin).SelectMany(x => x.W)) { try { Write(Registry.CurrentUser, w); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { } } });
                if (work.Where(x => x.T.Admin && x.W.Length > 0).ToArray() is { Length: > 0 } high) why = await Elevated(Tweaks.Ask(high));
                await Task.Run(Tell);
            }
            var bad = todo.Where(t => On(t) != on).ToArray();
            // O que não pegou não vira lembrança, e o que voltou não precisa mais dela
            foreach (var t in todo) if (_past.TryGetValue(t.Id, out var was) && (on ? bad.Contains(t) && t.Values.Select(Read).SequenceEqual(was.Was) : !bad.Contains(t))) _past.Remove(t.Id);
            if (!Machine.Sample) Save(_past);
            return new(todo.Length - bad.Length, [.. bad.Select(t => t.Name)], bad.Length > 0 ? why : null);
        }
        finally { Working = false; Changed?.Invoke(); }
    }

    private static void Write(RegistryKey root, TweakWrite w)
    {
        if (w.Value.Part is { } part) { using var one = root.CreateSubKey(w.Value.Key, true); if (Inside.Set(one.GetValue(w.Value.Name) as string, part, w.To) is { } all) one.SetValue(w.Value.Name, all, RegistryValueKind.String); else one.DeleteValue(w.Value.Name, false); return; }
        if (w.To is null) { using var k = root.OpenSubKey(w.Value.Key, true); k?.DeleteValue(w.Value.Name, false); return; }
        using var made = root.CreateSubKey(w.Value.Key, true);
        if (w.Value.Text) made.SetValue(w.Value.Name, w.To, RegistryValueKind.String); else made.SetValue(w.Value.Name, unchecked((int)uint.Parse(w.To, System.Globalization.CultureInfo.InvariantCulture)), RegistryValueKind.DWord);
    }

    /// <returns>Nulo quando a parte com administrador terminou. Quem confere o resultado é a releitura.</returns>
    internal static async Task<string?> Elevated(string words)
    {
        try
        {
            using var me = WindowsIdentity.GetCurrent();
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Word} {me.User!.Value} {words}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory });
            await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2)); return p.ExitCode == 0 ? null : "O Windows não aceitou a mudança";
        }
        catch (System.ComponentModel.Win32Exception) { return "Você não deu o Sim do Windows"; }
        catch (TimeoutException) { return "O Windows não respondeu"; }
    }

    /// <summary>A parte com administrador. Recebe quem pediu e os ajustes, confere tudo contra a lista e só então grava.</summary>
    public static int Serve(string[] a)
    {
        if (a.Length < 2 || !System.Text.RegularExpressions.Regex.IsMatch(a[0], @"^S-1-(5-21|12-1)(-\d{1,10}){4}$")) return 2;
        if (a[1].StartsWith("inicio:", StringComparison.Ordinal)) return a.Length == 2 && Startup.Serve(a[1]) ? 0 : 2;
        if (Tweaks.Hear(a[1..]) is not { } l) return 2;
        try
        {
            using var pc = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); using var person = Registry.Users.OpenSubKey(a[0], true);
            foreach (var w in l) Write(w.Value.Hive == Hive.Machine ? pc : person ?? throw new IOException(), w);
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return 1; }
    }

    /// <summary>Avisa o Windows de que algo mudou, para valer sem reiniciar.</summary>
    private static void Tell()
    {
        if (Tweaks.Find("ponteiro") is { } m && int.TryParse(Read(m.Values[0]), out var s) && int.TryParse(Read(m.Values[1]), out var x) && int.TryParse(Read(m.Values[2]), out var y)) SystemParametersInfoW(0x0004, 0, [x, y, s], 0);
        SHChangeNotify(0x08000000, 0, 0, 0); // extensões de arquivo
        foreach (var t in new[] { "TraySettings", "Policy", "ImmersiveColorSet" }) SendNotifyMessageW(0xffff, 0x001A, 0, t);
    }
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint a, int[] b, uint how);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SendNotifyMessageW(nint w, uint m, nint a, string b);
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int what, uint how, nint a, nint b);

    private static Dictionary<string, TweakPast> Load()
    {
        try { return !Machine.Sample && File.Exists(FileName) ? JsonSerializer.Deserialize<Dictionary<string, TweakPast>>(File.ReadAllText(FileName)) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }
    private static bool Save(Dictionary<string, TweakPast> p)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(FileName)!); File.WriteAllText(FileName + ".novo", JsonSerializer.Serialize(p)); File.Move(FileName + ".novo", FileName, true); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
