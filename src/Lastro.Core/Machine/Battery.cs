using System.Buffers.Binary;

namespace Lastro.Core.Machine;

/// <summary>Uma bateria, como o Windows a descreve. O que ela não informa fica nulo.</summary>
/// <param name="Ups">Nobreak ligado por USB. Não faz do PC um notebook.</param>
/// <param name="Relative">Conta em unidade própria, e não em mWh: serve para porcentagem, não para watts.</param>
public sealed record BatteryCell(bool Ups, bool Relative, uint? Design, uint? Full, uint? Cycles, bool Plugged, bool Charging, bool Discharging, uint? Left, int? RateMw);

/// <summary>Todas as baterias do notebook juntas. Alguns modelos têm duas.</summary>
/// <param name="HealthPct">Quanto cabe hoje em relação a quando era nova.</param>
/// <param name="MinutesLeft">Estimativa do próprio Windows. Só existe fora da tomada.</param>
public sealed record BatteryState(double? Pct, bool Plugged, bool Charging, double? RateW, double? HealthPct, int? Cycles, double? FullWh, double? DesignWh, int? MinutesLeft);

/// <summary>Só interpreta bytes de BATTERY_INFORMATION e BATTERY_STATUS. Quem fala com o Windows é a fonte.</summary>
public static class Battery
{
    private const uint Unknown = uint.MaxValue;
    public static BatteryCell? Read(ReadOnlySpan<byte> information, ReadOnlySpan<byte> status)
    {
        if (information.Length < 36 || status.Length < 16) return null;
        var caps = BinaryPrimitives.ReadUInt32LittleEndian(information);
        // Sem este sinal a bateria não alimenta o PC: é de um acessório
        if ((caps & 0x8000_0000) == 0) return null;
        static uint? U(ReadOnlySpan<byte> b, int at, bool zero = false) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]) is var v && v != Unknown && (zero || v != 0) ? v : null;
        var power = BinaryPrimitives.ReadUInt32LittleEndian(status);
        var rate = BinaryPrimitives.ReadInt32LittleEndian(status[12..]);
        var relative = (caps & 0x4000_0000) != 0;
        return new((caps & 0x2000_0000) != 0, relative, U(information, 12), U(information, 16), U(information, 32), (power & 1) != 0, (power & 4) != 0, (power & 2) != 0,
            U(status, 4, true), relative || rate == int.MinValue ? null : rate);
    }

    /// <summary>Nulo quando o PC não tem bateria própria.</summary>
    public static BatteryState? Sum(IReadOnlyList<BatteryCell> all, int? minutesLeft)
    {
        var l = all.Where(b => !b.Ups).ToArray();
        if (l.Length == 0) return null;
        // Uma soma só existe quando todas as parcelas existem e estão na mesma unidade
        bool Same = l.All(b => b.Relative == l[0].Relative), known = Same && l.All(b => b.Full is not null);
        double? Total(Func<BatteryCell, uint?> f) => Same && l.All(b => f(b) is not null) ? l.Sum(b => (double)f(b)!.Value) : null;
        var full = Total(b => b.Full); var design = Total(b => b.Design); var left = Total(b => b.Left);
        double? pct = known && left is { } x && full is > 0 and var y ? Math.Clamp(100 * x / y, 0, 100) : null;
        double? health = full is { } f1 && design is > 0 and var d1 ? Math.Min(100, 100 * f1 / d1) : null;
        // Fabricante que não mede repete o valor de fábrica ou manda um absurdo
        if (health is < 5) health = null;
        double? rate = l.All(b => b.RateMw is not null) ? l.Sum(b => (double)b.RateMw!.Value) / 1000 : null;
        var wh = !l[0].Relative && Same;
        var plugged = l.Any(b => b.Plugged);
        return new(pct, plugged, l.Any(b => b.Charging), rate, health, l.Length == 1 && l[0].Cycles is { } c ? (int)Math.Min(c, 100_000) : null,
            wh ? full / 1000 : null, wh ? design / 1000 : null, plugged || minutesLeft is not (> 0 and < 6000) ? null : minutesLeft);
    }
}
