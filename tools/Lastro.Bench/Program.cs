using System.Diagnostics;
using System.Globalization;
using Lastro.Bench;
using Lastro.Storage;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;
switch (args.FirstOrDefault())
{
    case "escrita": Writes(args[1], args.Length > 2 ? int.Parse(args[2]) : 120, args.Length > 3 ? int.Parse(args[3]) : 8, args.Length > 4 ? int.Parse(args[4]) : 0); break;
#if !ANTES
    case "canal": Channel(); break;
    case "termica": ThermalBench.Run(args[1], int.Parse(args[2]), args.Length > 3 ? int.Parse(args[3]) : 3); break;
#endif
    default: Console.WriteLine("escrita <pasta vazia> [minutos] [dias já gravados] [sensores]\ntermica <pasta vazia> <sensores> [dias]"); break;
}

// Quanto o gravador escreve por dia, e em que tabela. Banco descartável, dados falsos
static void Writes(string dir, int minutes, int days, int sensors)
{
    if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) throw new InvalidOperationException("A pasta precisa estar vazia.");
    var db = Path.Combine(dir, "lastro.db");
    var end = new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 14))).ToUnixTimeMilliseconds();
    var s = new Store(db);
#if ANTES
    var pc = new FakePc(s, end - days * 86_400_000L - 60_000);
#else
    var pc = new FakePc(s, end - days * 86_400_000L - 60_000) { Sensors = sensors };
#endif
    // Enche em blocos: só serve para a limpeza e os resumos terem o peso de um banco com uma semana de uso
    while (pc.Utc < end) s.Transaction(() => { for (var i = 0; i < 1800 && pc.Utc < end; i++) pc.Tick(); });

    // Consolida antes de medir: o WAL do enchimento não é do dia medido
    s.Dispose(); s = new Store(db); pc.Reopen(s);
    var wal = new WalMeter(db);
    s.Transaction(() => s.SetSetting("bench", "1"));
    wal.Read(); wal.Frames.Clear(); var zero = wal.Total;
    var kinds = new Dictionary<string, (long N, long Pages)>();
    var commits = new List<long>();
    using var process = Process.GetCurrentProcess();
    var (from, cpu) = (SelfWritten(), process.TotalProcessorTime);
    var allocated = GC.GetTotalAllocatedBytes(precise: true);
    var collections = Enumerable.Range(0, GC.MaxGeneration + 1).Select(GC.CollectionCount).ToArray();
    var last = from;
    for (var i = 0; i < minutes * 30; i++)
    {
        commits.Add(s.Transaction(pc.Tick));
        var n = wal.Read();
        if (Environment.GetEnvironmentVariable("BYTES") is not null && SelfWritten() is var now && now - last != n * 4120) Console.WriteLine($"volta {i}: {n} páginas, {now - last} bytes");
        last = SelfWritten();
        var k = pc.Ms / 2000 is var x && x % 300 == 0 ? "10 min" : x % 30 == 0 ? "minuto" : x % 15 == 0 ? "30 s" : x % 5 == 0 ? "10 s" : "2 s";
        if (Environment.GetEnvironmentVariable("PAGINAS") is not null && n > 8 && i > 400 && i < 520)
        {
            var copy = Path.Combine(dir, "copia"); Directory.CreateDirectory(copy);
            foreach (var f in new[] { "", "-wal" }) { using var a = new FileStream(db + f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var b = File.Create(Path.Combine(copy, "c.db" + f)); a.CopyTo(b); }
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={copy}/c.db;Pooling=False")) { c.Open(); using var q = c.CreateCommand(); q.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)"; q.ExecuteNonQuery(); }
            var o = WalMeter.Owners(Path.Combine(copy, "c.db"));
            Console.WriteLine($"volta {i} ({k}): " + string.Join(", ", wal.Last.Select(x => o.GetValueOrDefault(x, "livre") + "#" + x)));
        }
        var v = kinds.GetValueOrDefault(k); kinds[k] = (v.N + 1, v.Pages + n);
    }
    s.Dispose(); // a consolidação final entra na conta
    var bytes = SelfWritten() - from;
    process.Refresh();
    var spent = process.TotalProcessorTime - cpu;
    var perDay = 1440.0 / minutes;
    commits.Sort();
    Console.WriteLine($"Banco {new FileInfo(db).Length / 1e6:0.0} MB com {days} dias. Medidos {minutes} min simulados.");
    Console.WriteLine($"Escrita pelo processo: {bytes * perDay / 1e6:0.0} MB/dia   WAL: {(wal.Total - zero) * 4120 * perDay / 1e6:0.0} MB/dia em {(wal.Total - zero) / (double)commits.Count:0.00} páginas por commit");
    Console.WriteLine($"Commit µs: mediana {commits[commits.Count / 2]}, p99 {commits[commits.Count * 99 / 100]}, máximo {commits[^1]}   CPU: {spent.TotalMilliseconds / commits.Count:0.000} ms por volta");
    Console.WriteLine($"Processo ao fim: privada {process.PrivateMemorySize64 / 1e6:0.0} MB, working set {process.WorkingSet64 / 1e6:0.0} MB, pico do working set {process.PeakWorkingSet64 / 1e6:0.0} MB");
    Console.WriteLine($"Alocação: {(GC.GetTotalAllocatedBytes(precise: true) - allocated) / (double)commits.Count:0} bytes por volta; GC por geração: {string.Join(", ", collections.Select((n, g) => GC.CollectionCount(g) - n))}");
    foreach (var (k, v) in kinds) Console.WriteLine($"  volta de {k,-7} {v.N,6} vezes  {v.Pages / (double)v.N,6:0.0} páginas");
    var owner = WalMeter.Owners(db);
    Console.WriteLine($"  páginas diferentes: {wal.Frames.Count}: " + string.Join(", ", wal.Frames.Keys.GroupBy(f => owner.GetValueOrDefault(f, "livre")).OrderByDescending(g => g.Count()).Take(6).Select(g => $"{g.Key} {g.Count()}")));
    foreach (var g in wal.Frames.GroupBy(f => owner.GetValueOrDefault(f.Key, "livre")).Select(g => (g.Key, N: g.Sum(x => x.Value))).OrderByDescending(g => g.N))
        Console.WriteLine($"  {g.Key,-18} {g.N * 4120 * perDay / 1e6,7:0.0} MB/dia");
}

#if !ANTES
// Canal do componente de sensores, com Lastro.Sensores --simulado aberto: comando, recusa, devolução e empréstimo vencido
static void Channel()
{
    using var b = new Lastro.Contracts.BrokerClient(Lastro.Contracts.BrokerClient.Development, [System.Security.Principal.WindowsIdentity.GetCurrent().User!]);
    var inv = b.Discover(); var cpu = inv.Controls.First(c => c.Critical); var fan = inv.Controls.First(c => !c.Critical && c.Rpm is not null);
    double? Duty(Lastro.Core.Thermal.ControlDescriptor c) => b.Read(0).Controls.First(x => x.Key == c.Key).DutyPct;
    Lastro.Core.Thermal.ControlOwner Owner(Lastro.Core.Thermal.ControlDescriptor c) => b.Read(0).Controls.First(x => x.Key == c.Key).Owner;
    void Say(string what, object? got) => Console.WriteLine($"{what}: {got}");
    Say("sensores e controles", $"{inv.Sensors.Count} e {inv.Controls.Count}");
    Say("comando de 55 %", b.Set(fan.Key, 55, 3000)); Thread.Sleep(1500); Say("  lido", $"{Duty(fan)} % {Owner(fan)}");
    Say("processador a 5 %, abaixo do piso", b.Set(cpu.Key, 5, 3000)); Say("controle que não existe", b.Set("nada", 50, 3000)); Say("300 %", b.Set(fan.Key, 300, 3000)); Say("NaN", b.Set(fan.Key, double.NaN, 3000));
    Say("devolver", b.Release(fan.Key)); Thread.Sleep(1500); Say("  dono", Owner(fan));
    Say("comando sem renovar", b.Set(fan.Key, 70, 3000)); Thread.Sleep(6000); Say("  dono depois de 6 s", Owner(fan));
    var t = new List<double>(); for (var i = 0; i < 200; i++) { var w = Stopwatch.GetTimestamp(); b.Read(0); t.Add(Stopwatch.GetElapsedTime(w).TotalMilliseconds); } t.Sort(); Say("leitura pelo canal, ms", $"mediana {t[100]:0.00}, p99 {t[198]:0.00}");
}
#endif
static long SelfWritten() { Native.GetProcessIoCounters(-1, out var c); return c.WriteB; }

internal static class Native
{
    public struct Io { public long ReadN, WriteN, OtherN, ReadB, WriteB, OtherB; }
    [System.Runtime.InteropServices.DllImport("kernel32")] public static extern bool GetProcessIoCounters(nint h, out Io c);
}
