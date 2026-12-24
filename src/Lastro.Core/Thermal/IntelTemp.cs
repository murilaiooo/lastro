namespace Lastro.Core.Thermal;

/// <summary>Temperatura do processador Intel. O chip informa quantos graus faltam para o limite dele, e o limite vem de outro registro.</summary>
public static class IntelTemp
{
    public const long Target = 0x1A2, Package = 0x1B1;
    /// <returns>O limite em °C, ou nulo quando o registro não faz sentido.</returns>
    public static int? Limit(ulong target) => (int)(target >> 16 & 0xFF) is >= 60 and <= 125 and var t ? t : null;
    /// <returns>°C do processador inteiro. NaN quando o chip diz que a leitura não vale.</returns>
    public static double Read(int limit, ulong status) => (status >> 31 & 1) == 0 ? double.NaN : limit - (int)(status >> 16 & 0x7F);
}
