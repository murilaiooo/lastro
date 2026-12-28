using System.IO;
using System.Text;
using Lastro.Core.Machine;
using Microsoft.Win32;

namespace Lastro.App;

/// <summary>Prova os ajustes no Windows de verdade: liga, relê, desfaz e compara. Só roda no Windows descartável, que some ao fechar.</summary>
internal static class TweakBench
{
    public const string Word = "--ensaio-ajustes";
    public static async Task<int> Run(string phase, TextWriter o)
    {
        if (Environment.UserName != "WDAGUtilityAccount") { o.WriteLine("Só no Windows descartável."); return 2; }
        var file = Path.Combine(Path.GetTempPath(), "..", "ajustes-antes.txt"); var ok = true;
        void Check(string what, bool good) { ok &= good; o.WriteLine((good ? "PASSOU " : "FALHOU ") + what); }
        string Now() => string.Join('\n', Tweaks.All.SelectMany(t => t.Values.Select(v => $"{t.Id} {v.Name} {v.Part}={Tweaker.Read(v) ?? "(nada)"}")));
        switch (phase)
        {
            case "chaves":
                File.WriteAllText(file, Now());
                // O Windows como vem; depois como se outro programa já tivesse ligado tudo, sem o Lastro ter lembrança nenhuma
                foreach (var round in new[] { "de fábrica", "tudo já ligado por fora" })
                {
                    if (round != "de fábrica")
                    {
                        foreach (var v in Tweaks.All.SelectMany(t => t.Values))
                        {
                            using var root = RegistryKey.OpenBaseKey(v.Hive == Hive.User ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64); using var k = root.CreateSubKey(v.Key, true);
                            if (v.Part is { } part) k.SetValue(v.Name, Inside.Set(k.GetValue(v.Name) as string, part, v.On) ?? "", RegistryValueKind.String); else if (v.Text) k.SetValue(v.Name, v.On, RegistryValueKind.String); else k.SetValue(v.Name, int.Parse(v.On), RegistryValueKind.DWord);
                        }
                        Check("tudo ligado por fora", Tweaks.All.All(Tweaker.On) && Tweaker.Mine().Length == 0);
                    }
                    var all = Now();
                    foreach (var t in Tweaks.All)
                    {
                        var first = Tweaker.On(t); var x = first ? await Tweaker.TurnOff([t]) : await Tweaker.TurnOn([t]); var turned = Tweaker.On(t) != first && x.Done == 1; var kept = Tweaker.Mine().Any(m => m.Id == t.Id);
                        var y = first ? await Tweaker.TurnOn([t]) : await Tweaker.TurnOff([t]); Check($"{round}: {t.Id} {(first ? "desliga e religa" : "liga e desliga")} {x.Why}{y.Why}", turned && kept && y.Done == 1 && Tweaker.On(t) == first && Now() == all && !Tweaker.Mine().Any(m => m.Id == t.Id));
                    }
                    if (round != "de fábrica")
                    {
                        var off = await Tweaker.TurnOff(Tweaks.All); Check($"desliga tudo: {off.Done} {off.Why} {string.Join(", ", off.Failed)}", off.Done == Tweaks.All.Length && !Tweaks.All.Any(Tweaker.On));
                        var undo = await Tweaker.Undo(); Check($"desfazer tudo religa: {undo.Done}", undo.Failed.Length == 0 && Now() == all && Tweaker.Mine().Length == 0);
                    }
                }
                // Volta ao de fábrica para as próximas partes
                foreach (var v in Tweaks.All.SelectMany(t => t.Values).Zip(File.ReadAllText(file).Split('\n').Select(l => l[(l.IndexOf('=') + 1)..])))
                {
                    using var root = RegistryKey.OpenBaseKey(v.First.Hive == Hive.User ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64); using var k = root.CreateSubKey(v.First.Key, true); var had = v.Second == "(nada)" ? null : v.Second;
                    if (v.First.Part is { } part) { if (Inside.Set(k.GetValue(v.First.Name) as string, part, had) is { } s) k.SetValue(v.First.Name, s, RegistryValueKind.String); else k.DeleteValue(v.First.Name, false); }
                    else if (had is null) k.DeleteValue(v.First.Name, false); else if (v.First.Text) k.SetValue(v.First.Name, had, RegistryValueKind.String); else k.SetValue(v.First.Name, unchecked((int)uint.Parse(had)), RegistryValueKind.DWord);
                }
                Check("de volta ao de fábrica", Now() == File.ReadAllText(file));
                break;
            case "ligar":
                File.WriteAllText(file, Now()); o.WriteLine(Now());
                var left = Tweaker.Left(); var a = await Tweaker.TurnOn(left); Check($"um clique: {a.Done} de {left.Length} {a.Why} {string.Join(", ", a.Failed)}", a.Done == left.Length && Tweaker.Left().Length == 0);
                foreach (var t in Tweaks.All.Where(t => !Tweaker.On(t))) { var r = await Tweaker.TurnOn([t]); Check($"liga {t.Id} {r.Why}", r.Done == 1 && Tweaker.On(t)); }
                break;
            case "voltar":
                Check("continua ligado em outra abertura", Tweaks.All.All(Tweaker.On)); var mine = Tweaker.Mine();
                var b = await Tweaker.Undo(); Check($"desfaz {b.Done} de {mine.Length} {b.Why} {string.Join(", ", b.Failed)}", b.Failed.Length == 0 && Tweaker.Mine().Length == 0);
                var was = File.ReadAllText(file).Split('\n'); var now = Now().Split('\n'); Check("Windows idêntico ao de antes", was.SequenceEqual(now)); foreach (var (x, y) in was.Zip(now)) if (x != y) o.WriteLine($"  era {x}  ficou {y}");
                break;
            case "resto":
                using (var u = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run")) u.SetValue("Ensaio daqui", @"C:\Windows\System32\notepad.exe /a");
                using (var m = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run")) m.SetValue("Ensaio de todos", "\"C:\\Windows\\System32\\notepad.exe\"");
                foreach (var name in new[] { "Ensaio daqui", "Ensaio de todos" }) foreach (var on in new[] { false, true }) { var i = Startup.List().First(x => x.Key == name); var why = await Startup.Set(i, on); Check($"abrir com o Windows, {name}: {on} {why}", why is null && Startup.List().First(x => x.Key == name).On == on); }
                var tmp = Path.GetTempPath(); var far = Directory.CreateDirectory(Path.Combine(tmp, "..", "fora-da-temp")).FullName; var safe = Path.Combine(far, "fica.txt"); var old = Path.Combine(tmp, "velho.txt"); var fresh = Path.Combine(tmp, "novo.txt");
                foreach (var f in new[] { safe, old, fresh }) File.WriteAllText(f, "x"); foreach (var f in new[] { safe, old }) { File.SetCreationTimeUtc(f, DateTime.UtcNow.AddDays(-5)); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-5)); }
                using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(tmp, "atalho")}\" \"{far}\"") { CreateNoWindow = true })) p!.WaitForExit();
                var gone = Cleaner.ClearTemp(); Check($"limpeza: {gone} bytes", !File.Exists(old) && File.Exists(fresh) && File.Exists(safe));
                var have = Bundled.List(); o.WriteLine("aplicativos: " + string.Join(", ", have.Keys)); var pick = BuiltIns.All.Where(x => have.ContainsKey(x.Package)).Take(2).ToArray();
                var stay = await Bundled.Remove(pick, _ => { }); Check($"remove {string.Join(", ", pick.Select(x => x.Package))}", pick.Length > 0 && stay.Length == 0 && pick.All(x => !Bundled.List().ContainsKey(x.Package)));
                foreach (var bad in new[] { "envio:0:1 nada:0:1", "iniciar:0:0", "inicio:Run:00:1" }) Check("recusa " + bad, await Tweaker.Elevated(bad) is not null);
                break;
        }
        return ok ? 0 : 1;
    }
}
