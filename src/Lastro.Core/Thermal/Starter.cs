namespace Lastro.Core.Thermal;

public enum StarterKind { Quiet, Balanced, Cool, Standard }

/// <summary>
/// Perfil pronto para quem está começando. A ventoinha do processador segue o processador; as de gabinete seguem a peça mais quente entre processador e placa de vídeo.
/// As temperaturas de cada curva acompanham o limite do processador deste PC.
/// A placa de vídeo continua cuidando das próprias ventoinhas, e conector sem medidor de rotação fica como está, porque não haveria como confirmar a resposta.
/// </summary>
public static class Starter
{
    /// <summary>Acima disto, num conector sem nome conhecido, é bem provável ser uma bomba, que não deve seguir curva de ventoinha.</summary>
    public const double PumpDuty = 90, PumpRpm = 2400;

    /// <param name="now">Velocidade em % e rotação de um controle enquanto a placa manda nele. Serve para não tocar no que parece bomba.</param>
    public static ThermalProfile? Make(Inventory inv, StarterKind kind, string id, Func<string, (double? Duty, double? Rpm)>? now = null)
    {
        SensorDescriptor? Hot(string group) => inv.Sensors.FirstOrDefault(s => s.Kind == SensorKind.Temperature && SensorGroup.Of(s.Key) == group);
        if (Hot("cpu") is not { Key: var cpu } chip) return null;
        bool Pump(ControlDescriptor c) => !c.Proven && !SensorGroup.Laptop(c.Key) && // ventoinha de notebook gira rápido por ser pequena
            now?.Invoke(c.Key) is { } n && (n.Duty >= PumpDuty || n.Rpm >= PumpRpm);
        var fans = inv.Controls.Where(c => c.Blocked is null && c.Rpm is not null && SensorGroup.Of(c.Key) != "gpu" && !Pump(c)).ToArray();
        if (fans.Length == 0) return null;
        var card = Hot("gpu"); var gpu = card?.Key;
        if (kind == StarterKind.Standard) return Standard(id, chip, card, fans);
        // Desenhadas para um processador que trabalha até 95 °C. Nos outros a curva anda junto com o limite
        var shift = chip.LimitC is { } own ? own - 95 : 0; var both = gpu is null ? shift : Math.Min(0, shift);
        double? alarm = shift is > 0 or < -5 ? Math.Clamp(95 + shift, 65, 105) : null;
        var (name, main, body) = kind switch
        {
            StarterKind.Quiet => ("Silencioso", P((45, 25), (62, 35), (76, 60), (88, 100)), P((45, 25), (60, 32), (75, 55), (88, 100))),
            StarterKind.Balanced => ("Equilibrado", P((40, 30), (57, 42), (72, 70), (85, 100)), P((40, 30), (55, 40), (70, 65), (85, 100))),
            _ => ("Refrigerado", P((35, 45), (50, 60), (65, 80), (80, 100)), P((35, 45), (50, 58), (65, 80), (80, 100))),
        };
        var hold = new Hold(UpC: 2, DownC: 4, UpS: 2, DownS: 6);
        var nodes = new List<Node>(); var channels = new List<Channel>();
        static bool Cpu(ControlDescriptor f) => f is { Critical: true, Proven: true }; // sem nome conhecido, segue o que estiver mais quente
        if (fans.Any(Cpu)) nodes.Add(new GraphCurve("processador", "Processador", cpu, Move(main, shift), hold));
        if (!fans.All(Cpu))
        {
            if (gpu is not null) nodes.Add(new MixSensor("quente", "Mais quente do PC", [cpu, gpu], MixOp.Max));
            nodes.Add(new GraphCurve("gabinete", "Gabinete", gpu is null ? cpu : "quente", Move(body, both), hold));
        }
        foreach (var f in fans) channels.Add(new(f.Key, ChannelMode.Curve, Cpu(f) ? "processador" : "gabinete", MinPct: Math.Max(20, f.MinPct), MaxPct: f.MaxPct, EmergencyC: alarm));
        return new(id, name, [.. nodes], [.. channels]);

        static CurvePoint[] Move(CurvePoint[] p, double by) => by == 0 ? p : [.. p.Select(x => x with { C = x.C + by })];
        static CurvePoint[] P(params (double C, double Y)[] p) => [.. p.Select(x => new CurvePoint(x.C, x.Y))];
    }

    /// <summary>
    /// O modo que já vem ligado. Cada peça tem a própria curva, contada a partir do limite que o fabricante dá a ela, e a ventoinha atende a que pedir mais.
    /// Chega a 100 % alguns graus antes do limite, para o processador não precisar se segurar por calor.
    /// </summary>
    private static ThermalProfile Standard(string id, SensorDescriptor cpu, SensorDescriptor? gpu, ControlDescriptor[] fans)
    {
        var top = Math.Clamp(cpu.LimitC ?? CpuLimit.Unknown, 70, 105); var card = Math.Clamp(gpu?.LimitC ?? 88, 80, 95);
        var hold = new Hold(UpC: 2, DownC: 4, UpS: 2, DownS: 6);
        // Notebook trabalha mais quente por projeto, e todas as ventoinhas dividem o mesmo dissipador
        if (fans.All(f => SensorGroup.Laptop(f.Key)))
        {
            var low = fans.Max(f => f.MinPct);
            List<Node> book = [new GraphCurve("processador", "Processador", cpu.Key, [new(top - 45, low), new(top - 30, 38), new(top - 17, 65), new(top - 5, 100)], hold)];
            if (gpu is not null) { book.Add(new GraphCurve("video", "Placa de vídeo", gpu.Key, [new(card - 45, low), new(card - 28, 38), new(card - 14, 65), new(card - 4, 100)], hold)); book.Add(new MixCurve("gabinete", "Quem pedir mais", ["processador", "video"], MixOp.Max)); }
            return new(id, "Padrão", [.. book], [.. fans.Select(f => new Channel(f.Key, ChannelMode.Curve, gpu is null ? "processador" : "gabinete", MinPct: f.MinPct, MaxPct: f.MaxPct, EmergencyC: Math.Min(top + 3, 105)))]);
        }
        List<Node> nodes = [new GraphCurve("processador", "Processador", cpu.Key, [new(top - 55, 30), new(top - 35, 40), new(top - 20, 65), new(top - 7, 100)], hold)];
        if (gpu is not null && fans.Any(f => !f.Critical || !f.Proven))
        {
            nodes.Add(new GraphCurve("video", "Placa de vídeo", gpu.Key, [new(card - 50, 30), new(card - 30, 40), new(card - 17, 60), new(card - 4, 100)], hold));
            nodes.Add(new MixCurve("gabinete", "Quem pedir mais", ["processador", "video"], MixOp.Max));
        }
        return new(id, "Padrão", [.. nodes], [.. fans.Select(f => new Channel(f.Key, ChannelMode.Curve, nodes.Count == 1 || f is { Critical: true, Proven: true } ? "processador" : "gabinete", MinPct: Math.Max(30, f.MinPct), MaxPct: f.MaxPct, EmergencyC: top))]);
    }
}
