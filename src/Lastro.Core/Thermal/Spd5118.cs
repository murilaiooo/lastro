namespace Lastro.Core.Thermal;

/// <summary>Sensor de temperatura dentro do pente de memória DDR5 (SPD5118). Os números vêm em palavras de 16 bits, byte baixo primeiro.</summary>
public static class Spd5118
{
    public const int First = 0x50, Count = 8;
    public const byte Type = 0x00, Capability = 0x05, Temperature = 0x31;
    /// <summary>MR0 = 51h e MR1 = 18h.</summary>
    public static bool Is(int word) => (word & 0xFFFF) == 0x1851;
    public static bool HasSensor(int capability) => (capability & 2) != 0;
    /// <summary>Bits 12 a 2, com sinal, em passos de 0,25 °C.</summary>
    public static double Celsius(int word) => ((word >> 2 & 0x7FF) ^ 0x400) * .25 - 256;
}
