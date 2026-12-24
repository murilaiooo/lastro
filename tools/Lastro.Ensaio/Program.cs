using System.Diagnostics;
using Lastro.Contracts;
using Lastro.Core.Thermal;

// Uso: Lastro.Ensaio <raiz do projeto>. Precisa do serviço em Release e do componente em .local/aot
var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
var data = Path.Combine(root, ".local", "ensaio"); if (Directory.Exists(data)) Directory.Delete(data, true); Directory.CreateDirectory(data);
var clock = Stopwatch.StartNew(); var bad = 0; var mine = new List<Process>();
void Say(string s) => Console.WriteLine($"[{clock.Elapsed.TotalSeconds,5:0.0}] {s}");
void Check(bool ok, string s) { if (!ok) bad++; Say((ok ? "OK    " : "FALHA ") + s); }
Process Go(string exe, params string[] a) { var p = Process.Start(new ProcessStartInfo(exe, a) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = false })!; mine.Add(p); return p; }
Process Component() => Go(Path.Combine(root, ".local", "aot", "Lastro.Sensores.exe"), "--simulado", "110");
Process Service() => Go(Path.Combine(root, @"src\Lastro.Service\bin\Release\net10.0-windows\Lastro.Service.exe"), "--dev", data, "110");
PipeClient? link = null;
async Task<T?> Ask<T>(Op op, object? q = null)
{
    try { link ??= new(PipeClient.Development); return await link.AskAsync<T>(op, q); }
    catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException) { link?.Dispose(); link = null; return default; }
}
const string Fan = "sim:/lpc/it8689e/control/1";
async Task<ControlRow?> Row() => (await Ask<ThermalLive>(Op.ThermalLive))?.Controls.FirstOrDefault(c => c.Key == Fan);
async Task<double?> Until(int ms, Func<ControlRow?, bool> ok) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (ok(await Row())) return w.Elapsed.TotalSeconds; await Task.Delay(250); } return null; }
bool Ours(ControlRow? r) => r is { Mode: ChannelState.Curve, Owner: ControlOwner.Lastro } && Math.Abs((r.DutyPct ?? 0) - 57) < 1;
try
{
    var c = Component(); var s = Service();
    Check(await Until(20_000, r => r is not null) is { } t0, "Inventário pelo componente");
    var p = new ThermalProfile("ensaio", "Ensaio", [new FlatCurve("a", "Fixa", 57)], [new(Fan, ChannelMode.Curve, "a", UpPerS: 0, DownPerS: 0)]);
    var rev = (await Ask<ProfileCheck>(Op.ProfileSave, new ProfileSave(p.ToJson(), "user")))!.Revision!.Value;
    Check(await Ask<bool>(Op.ProfileActivate, new RevisionRequest(rev)), $"Perfil {rev} ativado");
    Check(await Until(15_000, Ours) is { } t1, $"Ventoinha a 57 %");
    c.Kill(); Say("Componente encerrado à força");
    Check(await Until(12_000, r => !Ours(r)) is not null, "A queda aparece");
    c = Component();
    var back = await Until(35_000, Ours); Check(back is not null, $"Perfil voltou sozinho em {back:0.0} s");
    s.Kill(); s.WaitForExit(); link?.Dispose(); link = null; Say("Serviço encerrado à força");
    await Task.Delay(1500); s = Service();
    back = await Until(25_000, Ours); Check(back is not null, $"Depois de reabrir o serviço, voltou em {back:0.0} s");
    Check(await Ask<bool>(Op.ControlRelease, new ReleaseRequest(null)), "Devolvido de propósito");
    Check(await Until(6000, r => r is { Owner: ControlOwner.Firmware }) is not null, "Firmware no comando");
    File.WriteAllText(Path.Combine(data, "parar"), ""); s.WaitForExit(8000); link?.Dispose(); link = null;
    s = Service(); await Until(15_000, r => r is not null); await Task.Delay(4000);
    Check(!Ours(await Row()), "Quem devolveu de propósito não é religado");
}
catch (Exception e) { Check(false, e.ToString()); }
finally { link?.Dispose(); foreach (var p in mine) try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { } }
Say(bad == 0 ? "Sem falhas" : $"{bad} falhas"); return bad;
