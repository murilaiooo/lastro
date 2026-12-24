using Lastro.Core;
using Lastro.Sources;
using System.Diagnostics;
using System.Runtime.InteropServices;

var ledger = new NetLedger();
var origin = DateTime.UtcNow.ToFileTimeUtc() - 100000000;
var processes = Enumerable.Range(1, 300).Select(i => new ProcessReading(i, origin + i, 1, "test", 0, 0, 0, 0)).ToList();
void Baseline() => ledger.Known([.. processes.Select(p => new NetProcess(p.Pid, p.CreateTime, p.Session, p.Image, NetworkTrace.StartMs(p.CreateTime)))], 100000);
void Candidate() => ledger.KnownSnapshot(processes, Clock.Now().InterruptMs, DateTime.UtcNow.ToFileTimeUtc());
Measure("Original", Baseline);
Measure("Atual", Candidate);
if (ledger.Process(300)?.CreateTime != origin + 300) throw new InvalidOperationException();

static void Measure(string name, Action run)
{
    var times = new List<double>();
    var cycles = new List<double>();
    const int count = 100;
    for (int j = 0; j < 8; j++)
    {
        ulong initial = Cycles();
        long start = Stopwatch.GetTimestamp(), mem = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++) run();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - mem;
        if (j > 0)
        {
            times.Add(Stopwatch.GetElapsedTime(start).TotalMicroseconds / count);
            cycles.Add((Cycles() - initial) / (double)count);
        }
        if (j != 7) continue;
        Console.WriteLine($"{name} {times.Order().ElementAt(3):F2} us {bytes/count} B {cycles.Order().ElementAt(3):F0} ciclos");
        if (name == "Atual" && bytes/count > 128) Environment.ExitCode = 1;
    }
}

static ulong Cycles() => QueryThreadCycleTime(GetCurrentThread(), out ulong value)
    ? value : throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

[DllImport("kernel32.dll")] static extern nint GetCurrentThread();
[DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
