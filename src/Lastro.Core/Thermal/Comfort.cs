namespace Lastro.Core.Thermal;

public enum Part { Cpu, Gpu, Disk, Memory, Board }
public enum Comfort { Normal, Hot, VeryHot }

/// <summary>A palavra ao lado da temperatura (C6, versão 1). Faixas de referência por tipo de peça, não o limite do fabricante de cada uma.</summary>
public static class ComfortScale
{
    /// <returns>A partir de quantos °C a peça é dita quente e muito quente.</returns>
    public static (double Hot, double VeryHot) Of(Part p) => p switch { Part.Cpu => (80, 90), Part.Gpu => (80, 87), Part.Disk => (65, 75), Part.Memory => (65, 80), _ => (65, 80) };
    /// <returns>Nulo quando não há leitura: ausência não é normalidade.</returns>
    public static Comfort? Of(Part p, double? c) => c is not { } x || !double.IsFinite(x) ? null : x >= Of(p).VeryHot ? Comfort.VeryHot : x >= Of(p).Hot ? Comfort.Hot : Comfort.Normal;
}
