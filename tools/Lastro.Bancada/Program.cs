using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Lastro.Contracts;
using Lastro.Core.Thermal;
using Lastro.Thermal;

// Uso, elevado: Lastro.Bancada <pasta do relatório> [--so-leitura]
// O próprio programa se chama com --vigia e --componente para fazer os outros dois papéis.
var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
using var me = WindowsIdentity.GetCurrent();
if (args is ["--protocolo"]) // sem elevar, contra o componente simulado: confere a conversa inteira
{
    using var l = new BrokerClient(BrokerClient.Development, [me.User!]) { Fast = true };
    var c = l.Discover().Controls[1]; var set = l.Set(c.Key, 60, 5000); var refuse = l.Set(c.Key, double.MaxValue, 5000); Thread.Sleep(1500);
    var (_, r) = l.Read(0); Console.WriteLine($"{l.Engine}: {set} {refuse} {r.First(x => x.Key == c.Key)} {l.Release(c.Key)}"); return 0;
}
if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)) { Console.Error.WriteLine("Precisa de administrador."); return 5; }
if (args is ["--vigia", _, _, _, var home, ..])
{
    var d = new Diary(home);
    try { return Watcher.Run(args, home, m => d.Say("[vigia] " + m)); } catch (Exception e) { d.Say("[vigia] " + e.Message); return 8; }
}
if (args is ["--componente", var place, var secs]) { using var s = new Server(false, admins, admins, Bench.Pipe, place, true, new(place), $"\"{place}\""); return s.Run(["", secs]); }
if (args.Length == 0) return 2;

var folder = Path.GetFullPath(args[0]);
var inner = Path.Combine(folder, "componente"); Directory.CreateDirectory(inner);
var b = new Bench(folder, inner);
try { b.Run(args.Contains("--so-leitura")); return b.Failures; }
catch (Exception e) { b.Say("ERRO " + e); return 99; }
finally { b.Finish(); }

namespace Lastro.Thermal
{
    internal sealed partial class Bench(string folder, string inner)
    {
        public const string Pipe = "Lastro.Sensores.bancada";
        private readonly StreamWriter _out = new(Path.Combine(folder, "relatorio.txt"), false, new UTF8Encoding(false)) { AutoFlush = true };
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private Process? _component; private int _blind;
        public int Failures { get; private set; }
        public void Say(string s) { var l = $"[{_clock.Elapsed.TotalSeconds,6:0.0}] {s}"; Console.WriteLine(l); _out.WriteLine(l); }
        private void Check(bool ok, string what) { if (!ok) Failures++; Say((ok ? "OK    " : "FALHA ") + what); }

        // Só leitura do chip, por uma conexão própria: confere de fora o que o componente diz
        private T Chip<T>(Func<Nct6687, LpcBus, T> f) { using var bus = new LpcBus(); return f(new(bus), bus); }
        private static string Show(EcReading r) => $"modo {r.Manual:b8}  °C {string.Join(' ', r.Temps.Select(t => t.ToString("0.0")))}  RPM {string.Join(' ', r.Rpm)}  saída% {string.Join(' ', r.Duty.Select(d => Nct6687.ToPct(d).ToString("0")))}  pedido% {string.Join(' ', r.Command.Select(d => Nct6687.ToPct(d).ToString("0")))}";
        private void GpuLine(string when) { try { using var g = new GpuFans(); Say($"{when} GPU: " + string.Join("  ", g.Fans.Select((f, i) => { var r = g.Read(i, 0); return $"{f.Name} {r.DutyPct:0}% dono {r.Owner} faixa {f.Min:0}-{f.Max:0}"; }))); } catch (Exception e) { Say("GPU: " + e.Message); } }

        public void Run(bool readOnly)
        {
            Say($"Bancada em {DateTime.Now:yyyy-MM-dd HH:mm:ss}. Só leitura: {readOnly}");
            Chip((c, bus) =>
            {
                Say($"Chip NCT6687D em {bus.Base:X4}");
                bus.Enter(500); try { Say($"Firmware do chip {bus.Read(0x608)}.{bus.Read(0x609)}, {bus.Read(0x606):x2}/{bus.Read(0x605):x2}/{bus.Read(0x604):x2}. Estado {bus.Read(0xCF8):X2}, pedido {bus.Read(0xA01):X2}"); } finally { bus.Leave(); }
                var w = Stopwatch.StartNew(); for (var i = 0; i < 20; i++) c.Read();
                Say($"Uma leitura completa: {w.Elapsed.TotalMilliseconds / 20:0.00} ms");
                for (var i = 0; i < 5; i++) { Say(Show(c.Read())); Thread.Sleep(1000); }
                return 0;
            });
            using (var cpu = new AmdCpu()) { var (t, ccd) = cpu.Read(); Say($"Processador Tctl {t:0.00}  blocos {string.Join(' ', ccd.Select(x => x.ToString("0.0")))}"); Check(t is > 15 and < 96, "Temperatura do processador plausível"); }
            GpuLine("Antes");
            Slow();
            if (readOnly) return;

            NoRival();
            Thread.Sleep(7000);
            var rest = Chip((c, _) => c.Read()); Say("Placa no comando: " + Show(rest));
            Check(rest.Manual == 0, "Todos os canais com a placa");
            GpuLine("Placa no comando,");

            StartComponent();
            using (var link = Link())
            {
                var inv = link.Discover();
                Say($"{link.Engine}; bloqueio: {link.WhyNoWrite ?? "nenhum"}; {inv.Sensors.Count} sensores");
                foreach (var c in inv.Controls) Say($"  {c.Key}  {c.Name}  {c.MinPct:0}-{c.MaxPct:0}%  crítico {c.Critical}  {c.Blocked}");
                foreach (var key in inv.Controls.Where(c => !c.Critical).Concat(inv.Controls.Where(c => c.Critical)).Select(c => c.Key)) Exercise(link, inv.Controls.First(c => c.Key == key));
                var bad = link.Set(inv.Controls.First(c => c.Critical).Key, 5, 5000);
                Check(bad == WriteOutcome.Rejected, "Processador a 5 % é recusado");
            }

            var cases = Fans();
            // 1. Quem pede some: o empréstimo vence
            Scenario("O serviço para de renovar", cases, hold: false, 9000, () => { });
            // 2. O componente morre de repente
            Scenario("O componente é encerrado à força", cases, hold: true, 9000, () => _component!.Kill());
            StartComponent();
            // 3. O componente congela
            Scenario("O componente congela", cases, hold: false, 14_000, () => { NtSuspendProcess(_component!.Handle); });
            Check(_component!.WaitForExit(3000), "O vigia encerrou o componente congelado");
            StartComponent();
            // 4. O vigia morre
            Scenario("O vigia é encerrado à força", cases, hold: true, 9000, () => { foreach (var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName)) if (p.Id != Environment.ProcessId && p.Id != _component!.Id) p.Kill(); });
            _component!.Kill(); _component.WaitForExit(3000);
            // 5. Saída normal, no prazo, com ventoinha emprestada
            StartComponent(25);
            Scenario("Saída normal do componente, marcada para 25 s", cases, hold: true, 40_000, () => { });
            Check(_component!.WaitForExit(5000) && _component.ExitCode == 0, "O componente saiu sozinho e sem erro");
        }

        /// <summary>Memória e discos SATA: quatro voltas da memória e uma dos discos, sem comandar nada.</summary>
        private void Slow()
        {
            void Show(string what, IReadOnlyList<SensorDescriptor> d, SensorReading[] r)
            {
                foreach (var x in r) Say($"  {what} {d.First(s => s.Key == x.Key).Hardware} {d.First(s => s.Key == x.Key).Name}: {(x.Value is { } v ? $"{v / 1000.0:0.00} °C" : x.Why.ToString())}");
                Check(r.Any(x => x.Value is > 10_000 and < 90_000), what + " com temperatura plausível");
            }
            try { using var m = new Dimms("", () => Environment.TickCount64); for (var i = 0; i < 4; i++) { Thread.Sleep(i == 0 ? 1000 : 5000); Show("Memória", [.. m.Sensors], m.Last); } } catch (Exception e) { Check(false, "Memória: " + e.Message); }
            try { using var d = new AtaDisks("", () => Environment.TickCount64); Thread.Sleep(4000); Show("Disco SATA", [.. d.Sensors], d.Last); } catch (Exception e) { Check(false, "Discos SATA: " + e.Message); }
        }

        private static BrokerClient Link() => new(Pipe, [new(WellKnownSidType.BuiltinAdministratorsSid, null)]) { Fast = true };
        private string[] Fans() { using var l = Link(); return [.. l.Discover().Controls.Where(c => !c.Critical).Select(c => c.Key)]; }

        private void StartComponent(int seconds = 0)
        {
            _component = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--componente", inner, seconds.ToString()]) { UseShellExecute = false, CreateNoWindow = true })!;
            for (var i = 0; i < 40; i++)
            {
                Thread.Sleep(250);
                try { using var l = Link(); if (l.Discover().Controls.Count > 0) return; } catch (Exception e) when (e is IOException or ServiceError or InvalidDataException or UnauthorizedAccessException) { }
            }
            throw new InvalidOperationException("O componente não abriu");
        }

        private (double? Duty, double? Rpm, ControlOwner Owner) Look(BrokerClient link, ControlDescriptor d)
        {
            var (s, c) = link.Read(0);
            var r = c.FirstOrDefault(x => x.Key == d.Key); double? rpm = s.FirstOrDefault(x => x.Key == d.Rpm)?.Value;
            var hot = s.Where(x => x.Key.Contains("amdcpu", StringComparison.Ordinal)).Max(x => x.Value) / 1000.0;
            _blind = hot is null ? _blind + 1 : 0;
            if (_blind > 3) throw new InvalidOperationException("Sem temperatura do processador. Validação interrompida");
            if (hot > 88) throw new InvalidOperationException($"Processador a {hot:0} °C. Validação interrompida");
            if (rpm is null && d.Rpm is { } key && key.StartsWith("nvml", StringComparison.Ordinal)) rpm = GpuRpm(int.Parse(key[(key.LastIndexOf('/') + 1)..]));
            return (r?.DutyPct, rpm, r?.Owner ?? ControlOwner.Unknown);
        }

        /// <summary>Dois patamares, com a rotação lida depois de assentar, e a volta à placa.</summary>
        private void Exercise(BrokerClient link, ControlDescriptor d)
        {
            var before = Look(link, d); var seen = new List<(double Pct, double? Rpm)>();
            Say($"{d.Name} ({d.Hardware}): antes {before.Duty:0}% {before.Rpm:0} RPM, {before.Owner}");
            foreach (var pct in new[] { 70.0, 40.0 })
            {
                var w = Stopwatch.StartNew(); var r = link.Set(d.Key, pct, 5000); var ms = w.Elapsed.TotalMilliseconds;
                if (r != WriteOutcome.Done) { Check(false, $"{d.Name} a {pct:0} %: {r} em {ms:0} ms"); break; }
                (double?, double?, ControlOwner Owner) now = default;
                for (var i = 0; i < 8; i++) { Thread.Sleep(1000); link.Set(d.Key, pct, 5000); now = Look(link, d); }
                seen.Add((pct, now.Item2));
                Check(now.Owner == ControlOwner.Lastro, $"{d.Name} a {pct:0} %: saída {now.Item1:0}%, {now.Item2:0} RPM, dono {now.Owner}, comando em {ms:0} ms");
            }
            if (seen.Count == 2) Check(seen[0].Rpm > seen[1].Rpm * 1.15, $"{d.Name}: a rotação acompanhou ({seen[1].Rpm:0} para {seen[0].Rpm:0} RPM)");
            if (d.CanZero && d.Key.StartsWith("nvml", StringComparison.Ordinal)) { Check(link.Set(d.Key, 0, 5000) == WriteOutcome.Done, $"{d.Name}: repouso automático"); Thread.Sleep(1500); Say($"  {Look(link, d)}"); }
            Check(link.Release(d.Key), $"{d.Name}: devolvida");
            Thread.Sleep(1500);
            Check(Look(link, d).Owner == ControlOwner.Firmware, $"{d.Name}: a placa voltou a mandar, {Look(link, d).Duty:0}%");
        }

        /// <summary>Assume tudo a 60 %, provoca a falha e mede quanto tempo o hardware leva para voltar à placa, lido direto no chip e na NVML.</summary>
        private void Scenario(string name, string[] keys, bool hold, int limitMs, Action fail)
        {
            Say($"--- {name}");
            var link = Link();
            link.Discover();
            var took = keys.Count(k => link.Set(k, 60, 5000) == WriteOutcome.Done);
            Check(took == keys.Length, $"Assumiu {took} de {keys.Length}");
            Thread.Sleep(1200);
            foreach (var k in keys) link.Set(k, 60, 5000);
            var held = Chip((c, _) => c.Manual()); Check(held != 0, $"Chip em modo comandado: {held:b8}");
            fail();
            var w = Stopwatch.StartNew(); long? board = null, gpu = null;
            while (w.ElapsedMilliseconds < limitMs && (board is null || gpu is null))
            {
                if (hold && _component is { HasExited: false }) foreach (var k in keys) try { link.Set(k, 60, 5000); } catch (Exception) { }
                if (board is null) try { if (Chip((c, _) => c.Manual()) == 0) board = w.ElapsedMilliseconds; } catch (TimeoutException) { }
                if (gpu is null) { using var g = new GpuFans(); if (g.Fans.Select((_, i) => g.Read(i, 0).Owner).All(o => o == ControlOwner.Firmware)) gpu = w.ElapsedMilliseconds; }
                Thread.Sleep(100);
            }
            Check(board is not null, $"Placa-mãe de volta em {board?.ToString() ?? "mais de " + limitMs} ms");
            Check(gpu is not null, $"Placa de vídeo de volta em {gpu?.ToString() ?? "mais de " + limitMs} ms");
            link.Dispose();
        }

        private void NoRival()
        {
            // Nada é fechado daqui: quem fecha o outro programa é a pessoa
            foreach (var name in new[] { "FanControl", "ArgusMonitor", "speedfan" })
            {
                var open = Process.GetProcessesByName(name); foreach (var p in open) p.Dispose();
                if (open.Length > 0) throw new InvalidOperationException("Outro programa de ventoinhas está aberto. Feche e rode de novo. Nada foi comandado");
            }
            Restore();
        }
        private bool Restore()
        {
            var ok = true;
            try { ok &= Chip((c, _) => { var m = c.Manual(); return m == 0 || c.Release(m); }); } catch (Exception e) { Say("Limpar a placa: " + e.Message); ok = false; }
            try { using var g = new GpuFans(); for (var i = 0; i < g.Fans.Length; i++) if (g.Read(i, 0).Owner != ControlOwner.Firmware) ok &= g.Release(i); } catch (Exception e) { Say("Limpar a GPU: " + e.Message); ok = false; }
            return ok;
        }

        public void Finish()
        {
            try
            {
                if (_component is { HasExited: false }) { _component.Kill(); _component.WaitForExit(3000); Thread.Sleep(1500); }
                if (_component is not null) Check(Restore(), "Tudo devolvido no fim");
                Say("No fim: " + Show(Chip((c, _) => c.Read()))); GpuLine("No fim,");
                Say(Failures == 0 ? "RESULTADO: sem falhas" : $"RESULTADO: {Failures} falhas");
            }
            finally { _out.Dispose(); File.WriteAllText(Path.Combine(folder, "fim.txt"), Failures.ToString()); }
        }

        [LibraryImport("ntdll")] private static partial int NtSuspendProcess(nint h);
        [StructLayout(LayoutKind.Sequential)] private struct FanRpm { public uint Version, Fan, Rpm; }
        [LibraryImport("nvml")] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlInit_v2();
        [LibraryImport("nvml")] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetHandleByIndex_v2(uint i, out nint d);
        [LibraryImport("nvml")] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial int nvmlDeviceGetFanSpeedRPM(nint d, ref FanRpm f);
        private static double? GpuRpm(int fan) { _ = nvmlInit_v2(); if (nvmlDeviceGetHandleByIndex_v2(0, out var d) != 0) return null; var f = new FanRpm { Version = 12 | 1u << 24, Fan = (uint)fan }; return nvmlDeviceGetFanSpeedRPM(d, ref f) == 0 ? f.Rpm : null; }
    }
}
