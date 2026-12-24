// P9, parte passiva: a leitura de rede por programa abre, e a soma dela fecha com a placa? Não gera tráfego nenhum.
// Uso, em terminal elevado: Lastro.NetProbe.exe <segundos> <arquivo de saída>
// Cria uma sessão ETW própria, "Lastro-Rede-prova", e a fecha no fim. Não mexe em nenhuma outra. Não guarda endereços.
using System.Diagnostics;
using Lastro.Core;
using Lastro.Sources;

var seconds = args.Length > 0 && int.TryParse(args[0], out var n) ? Math.Clamp(n, 20, 900) : 120;
using var file = args.Length > 1 ? new StreamWriter(args[1]) { AutoFlush = true } : null;
void Say(string s) { Console.WriteLine(s); file?.WriteLine(s); }
static (long Rx, long Tx) Card()
{
    long rx = 0, tx = 0;
    foreach (var i in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        if (i.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && i.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Ethernet or System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211)
        { var s = i.GetIPStatistics(); if (s.BytesReceived > rx) (rx, tx) = (s.BytesReceived, s.BytesSent); } // a mais movimentada: as virtuais repetem
    return (rx, tx);
}
try
{
    var ledger = new NetLedger();
    var processes = new ProcessList();
    using var trace = new NetworkTrace(ledger, "Lastro-Rede-prova");
    if (trace.Error is { } e) { Say("Reprovada: " + e); return 1; }
    Thread.Sleep(2000);
    var (rx0, tx0) = Card();
    var me = Process.GetCurrentProcess();
    var cpu0 = me.TotalProcessorTime;
    var clock = Stopwatch.StartNew();
    var names = new Dictionary<int, string>();
    var sum = new Dictionary<string, (long Rx, long Tx)>();
    long un = 0, lost = 0, cov = 0, missing = 0;
    // O livro só entrega trechos em que alguém disse que a leitura estava de pé
    var heard = Clock.Now().InterruptMs;
    void Hear()
    {
        var ms = Clock.Now().InterruptMs;
        var l = trace.Poll(true);
        ledger.Listened(heard, ms);
        if (l > 0) ledger.Lost(heard - trace.DelayMs, ms);
        (lost, heard) = (lost + l, ms);
    }
    void Take(bool all)
    {
        foreach (var s in ledger.Take(Clock.Now().InterruptMs, _ => true, all))
        {
            un += s.UnRxB + s.UnTxB; cov += s.CovMs; missing += s.LostMs;
            foreach (var u in s.Uses) { var v = sum.GetValueOrDefault(u.Process.Image); sum[u.Process.Image] = (v.Rx + u.RxB, v.Tx + u.TxB); }
        }
    }
    while (clock.Elapsed.TotalSeconds < seconds)
    {
        if (processes.Read() is { } list) ledger.Known([.. list.Select(p => new NetProcess(p.Pid, p.CreateTime, p.Session, p.Image, NetworkTrace.StartMs(p.CreateTime)))], Clock.Now().InterruptMs);
        Hear();
        Take(false);
        Thread.Sleep(2000);
    }
    var (rx1, tx1) = Card();
    var cpu = (me.TotalProcessorTime - cpu0).TotalMilliseconds / clock.ElapsedMilliseconds / Environment.ProcessorCount * 100;
    Thread.Sleep(6000); Hear(); Take(true);
    long rx = sum.Sum(x => x.Value.Rx), tx = sum.Sum(x => x.Value.Tx);
    Say($"Abriu: sim. Ouviu {cov / 1000} s, com perda em {missing / 1000} s ({lost} eventos perdidos). Erro: {trace.Error ?? "nenhum"}");
    Say($"Programas: {rx / 1e6:0.00} MB recebidos, {tx / 1e6:0.00} MB enviados. Sem dono: {un / 1e6:0.00} MB");
    Say($"Placa:     {(rx1 - rx0) / 1e6:0.00} MB recebidos, {(tx1 - tx0) / 1e6:0.00} MB enviados, com cabeçalhos");
    Say($"Custo: {cpu:0.000} % da máquina, {me.PrivateMemorySize64 / 1048576} MB");
    foreach (var (k, v) in sum.OrderByDescending(x => x.Value.Rx + x.Value.Tx).Take(12)) Say($"  {k,-32} {v.Rx / 1e6,10:0.00} MB {v.Tx / 1e6,10:0.00} MB");
    return 0;
}
catch (Exception e) { Say("Reprovada: " + e.Message); return 1; }
