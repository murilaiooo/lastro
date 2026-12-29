using System.Runtime.InteropServices;
using Lastro.Contracts;
using Lastro.Core.Machine;
using Lastro.Core.Thermal;

namespace Lastro.Agent;

internal static partial class Program
{
    private static DateTime _lightStamp; private static volatile bool _lightOn;

    /// <summary>Efeitos que a placa não sabe fazer sozinha. Sem um deles escolhido, só olha a data de um arquivo.</summary>
    private static void Lights()
    {
        if (_lightOn || LightBook.Stamp is var at && at == _lightStamp) return;
        _lightStamp = at; if (!Live(LightBook.Load().Now)) return;
        _lightOn = true; new Thread(RunLights) { IsBackground = true, Name = "Luzes", Priority = ThreadPriority.BelowNormal }.Start();
    }
    private static bool Live(LightSetup? s) => s is not null && LedBoard.Effect(s.Effect)?.Live == true;

    private static void RunLights()
    {
        try
        {
            var stamp = LightBook.Stamp; var s = LightBook.Load().Now; LightSetup? sent = null; var tries = 0; long wait = 0, began = Environment.TickCount64;
            while (Live(s))
            {
                if (LightArt.Is(s!.Effect)) { var from = Environment.TickCount64; Draw(s, stamp, began); tries = Environment.TickCount64 - from > 10_000 ? 0 : tries + 1; for (var i = 0; i < (tries < 4 ? 2 : 60) && LightBook.Stamp == stamp; i++) Thread.Sleep(500); } // outro programa manda: insiste com calma
                if (LightBook.Stamp is var other && other != stamp) { (stamp, sent, wait, began) = (other, null, 0, Environment.TickCount64); s = LightBook.Load().Now; continue; }
                if (LightArt.Is(s.Effect)) continue;
                var now = Environment.TickCount64; LightSetup? want = null;
                if (now >= wait)
                {
                    want = s with { Effect = LedBoard.Mixed[(now - began) / 30_000 % LedBoard.Mixed.Length] };
                }
                if (want is not null && want != sent)
                {
                    // A escolha pode ter mudado enquanto a conta era feita: a da pessoa vale
                    if (LightBook.Stamp == stamp && BoardLights.Set(want) is not null) (wait, sent) = (now + 30_000, null); // outro programa manda: insiste com calma
                    else sent = want;
                }
                Thread.Sleep(1000);
                if (LightBook.Stamp is var at && at != stamp) { (stamp, sent, wait, began) = (at, null, 0, Environment.TickCount64); s = LightBook.Load().Now; }
            }
            _lightStamp = stamp;
        }
        finally { _lightOn = false; }
    }
    /// <summary>Pinta luz por luz até a pessoa escolher outra coisa ou outro programa assumir. A escolha nova é vista a cada quadro.</summary>
    private static void Draw(LightSetup s, DateTime stamp, long began)
    {
        using var board = BoardLights.Painter.Start(); if (board is null) return; var book = LightBook.Load(); var (fans, leds) = (book.Spots, book.Leds); var level = double.NaN;
        using var ear = LightArt.Sings(s.Effect) ? new SoundListener() : null; if (ear is not null) Thread.CurrentThread.Priority = ThreadPriority.AboveNormal; // um quadro atrasado aqui se vê
        try
        {
        while (LightBook.Stamp == stamp)
        {
            var from = Environment.TickCount64; SoundFrame? heard = null; if (ear is not null) heard = ear.Wait(5); // a placa leva 14 ms para aceitar um quadro: são uns 70 por segundo
            if (s.Effect == LedBoard.Temperature) { if (CpuNow() is { } c) level = double.IsNaN(level) ? c : level + (c - level) * .06; } // sem leitura, fica a última
            var (one, two) = LightArt.Wires(LightArt.Frame(s, (from - began) / 1000.0, fans, leds, level, heard), fans);
            if (LightBook.Stamp != stamp || !board.Show(one, two)) return;
            if (ear is null) Thread.Sleep((int)Math.Clamp(25 - (Environment.TickCount64 - from), 1, 25));
        }
        }
        finally { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; }
    }
    private static double? CpuNow() => _heat?.Sensors.Where(x => x.Kind == SensorKind.Temperature && x is { Present: true, Why: Quality.Good, Value: not null } && SensorGroup.Of(x.Key) == "cpu" && !SensorGroup.Unsure(x.Name)).Max(x => x.Value);

    // Saúde dos discos ---------------------------------------------------------------------
    private static long _lastHealth = Environment.TickCount64 - 28 * 60_000;
    /// <summary>A cada 30 min, sem acordar disco parado. Um aviso por piora, mesmo que o ícone reinicie.</summary>
    private static async Task DiskNotice(long now)
    {
        if (now - _lastHealth < 30 * 60_000) return;
        _lastHealth = now; var to = DateTimeOffset.UtcNow;
        var rows = (await _pipe.AskAsync<DisksReply>(Op.Disks, new RangeRequest(to.AddDays(-1).ToUnixTimeMilliseconds(), to.ToUnixTimeMilliseconds()))).Disks;
        var bad = DiskProbe.Worse(DiskProbe.Read().Select(d => (d.Name, d.Sata ? DiskHealth.Of(d.Health) : rows.FirstOrDefault(r => r.Nvme && r.Name == d.Name) is { } r ? DiskHealth.Of(r.WearPct, r.MediaErrors) : new(Health.Unknown, ""))));
        if (bad.Length == 0) return;
        _go = "Peças"; var (name, v) = bad.MaxBy(b => b.Now.Level);
        Tray(1, v.Level == Health.Bad ? "Um disco pode falhar" : "Um disco pede atenção", $"{name}: {v.Why}.{(bad.Length > 1 ? $" E mais {bad.Length - 1}." : "")}");
    }
}
