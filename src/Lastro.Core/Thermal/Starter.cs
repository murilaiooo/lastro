namespace Lastro.Core.Thermal;

public enum StarterKind { Quiet, Balanced, Cool }

/// <summary>
/// Perfil pronto para quem está começando. A ventoinha do processador segue o processador; as de gabinete seguem a peça mais quente entre processador e placa de vídeo.
/// A placa de vídeo continua cuidando das próprias ventoinhas, e conector sem medidor de rotação fica como está, porque não haveria como confirmar a resposta.
/// </summary>
public static class Starter
{
    public static ThermalProfile? Make(Inventory inv, StarterKind kind, string id)
    {
        string? Hot(string group) => inv.Sensors.FirstOrDefault(s => s.Kind == SensorKind.Temperature && SensorGroup.Of(s.Key) == group)?.Key;
        if (Hot("cpu") is not { } cpu) return null;
        var fans = inv.Controls.Where(c => c.Blocked is null && c.Rpm is not null && SensorGroup.Of(c.Key) != "gpu").ToArray();
        if (fans.Length == 0) return null;
        var gpu = Hot("gpu");
        var (name, main, body) = kind switch
        {
            StarterKind.Quiet => ("Silencioso", P((45, 25), (62, 35), (76, 60), (88, 100)), P((45, 25), (60, 32), (75, 55), (88, 100))),
            StarterKind.Balanced => ("Equilibrado", P((40, 30), (57, 42), (72, 70), (85, 100)), P((40, 30), (55, 40), (70, 65), (85, 100))),
            _ => ("Refrigerado", P((35, 45), (50, 60), (65, 80), (80, 100)), P((35, 45), (50, 58), (65, 80), (80, 100))),
        };
        var hold = new Hold(UpC: 2, DownC: 4, UpS: 2, DownS: 6);
        var nodes = new List<Node>(); var channels = new List<Channel>();
        if (fans.Any(f => f.Critical)) nodes.Add(new GraphCurve("processador", "Processador", cpu, main, hold));
        if (fans.Any(f => !f.Critical))
        {
            if (gpu is not null) nodes.Add(new MixSensor("quente", "Mais quente do PC", [cpu, gpu], MixOp.Max));
            nodes.Add(new GraphCurve("gabinete", "Gabinete", gpu is null ? cpu : "quente", body, hold));
        }
        foreach (var f in fans) channels.Add(new(f.Key, ChannelMode.Curve, f.Critical ? "processador" : "gabinete", MinPct: Math.Max(20, f.MinPct), MaxPct: f.MaxPct));
        return new(id, name, [.. nodes], [.. channels]);

        static CurvePoint[] P(params (double C, double Y)[] p) => [.. p.Select(x => new CurvePoint(x.C, x.Y))];
    }
}
