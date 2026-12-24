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
            var stamp = LightBook.Stamp; var s = LightBook.Load().Now; LightSetup? sent = null; var tries = 0; long wait = 0, began = Environment.TickCount64; using var sound = new SoundLevel();
            while (Live(s))
            {
                if (LightArt.Is(s!.Effect)) { var from = Environment.TickCount64; Draw(s, stamp, began, sound); tries = Environment.TickCount64 - from > 10_000 ? 0 : tries + 1; for (var i = 0; i < (tries < 4 ? 2 : 60) && LightBook.Stamp == stamp; i++) Thread.Sleep(500); } // outro programa manda: insiste com calma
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
    private static void Draw(LightSetup s, DateTime stamp, long began, SoundLevel sound)
    {
        using var board = BoardLights.Painter.Start(); if (board is null) return; var book = LightBook.Load(); var (fans, leds) = (book.Spots, book.Leds); var level = double.NaN;
        while (LightBook.Stamp == stamp)
        {
            var from = Environment.TickCount64; 
            if (s.Effect == LedBoard.Temperature) { if (CpuNow() is { } c) level = double.IsNaN(level) ? c : level + (c - level) * .06; } // sem leitura, fica a última
            else if (s.Effect == LedBoard.Music) { var loud = Math.Sqrt(sound.Now()); level = double.IsNaN(level) ? 0 : level + (loud - level) * (loud > level ? .3 : .07); }
            var (one, two) = LightArt.Wires(LightArt.Frame(s, (from - began) / 1000.0, fans, leds, level), fans);
            if (LightBook.Stamp != stamp || !board.Show(one, two)) return;
            Thread.Sleep((int)Math.Clamp(25 - (Environment.TickCount64 - from), 1, 25));
        }
    }
    private static double? CpuNow() => _heat?.Sensors.Where(x => x.Kind == SensorKind.Temperature && x is { Present: true, Why: Quality.Good, Value: not null } && SensorGroup.Of(x.Key) == "cpu" && !SensorGroup.Unsure(x.Name)).Max(x => x.Value);

    /// <summary>O volume que está saindo agora, de 0 a 1. É o medidor do Windows: nenhum som é ouvido nem gravado.</summary>
    private sealed class SoundLevel : IDisposable
    {
        private IAudioMeterInformation? _m; private long _again;
        public double Now()
        {
            var now = Environment.TickCount64;
            try
            {
                if (_m is null || now >= _again)
                {
                    Dispose(); _again = now + 5000; // a saída de som pode ter mudado
                    var e = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;
                    try
                    {
                        if (e.GetDefaultAudioEndpoint(0, 1, out var d) != 0) return 0;
                        var id = typeof(IAudioMeterInformation).GUID; try { if (d.Activate(ref id, 23, 0, out var o) == 0) _m = (IAudioMeterInformation)o; } finally { Marshal.ReleaseComObject(d); }
                    }
                    finally { Marshal.ReleaseComObject(e); }
                }
                return _m is not null && _m.GetPeakValue(out var v) == 0 && float.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;
            }
            catch (Exception x) when (x is COMException or InvalidCastException) { Dispose(); return 0; }
        }
        public void Dispose() { if (_m is not null) Marshal.ReleaseComObject(_m); _m = null; }
    }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int state, out nint l); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice { [PreserveSig] int Activate(ref Guid id, int context, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float v); }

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
