using Lastro.Core;
using System.Diagnostics;
using System.Net;

var d = new DestLedger();
d.Resolved(1, "cdn.example.com", "::ffff:1.1.1.1;", 0);
var ip = Domains.Key(IPAddress.Parse("1.1.1.1"));
var n = new NetLedger();
var ps = Enumerable.Range(1, 300).Select(i => new NetProcess(i, 1, 1, "a", 0)).ToArray();
Measure("DNS", 20000, () => d.Bytes(1, ip, 0, 1, 2));
Measure("Known", 200, () => n.Known(ps, 100000));
if (d.Take(1).Single().RxB != 160000) throw new InvalidOperationException();

static void Measure(string name, int count, Action action)
{
    var times = new List<double>();
    for (int j = 0; j < 8; j++)
    {
        long start = Stopwatch.GetTimestamp(), mem = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++) action();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - mem;
        if (j > 0) times.Add(Stopwatch.GetElapsedTime(start).TotalNanoseconds / count);
        if (j == 7) Console.WriteLine($"{name} {times.Order().ElementAt(3):F1} ns/op {bytes / (double)count:F1} B/op");
    }
}
