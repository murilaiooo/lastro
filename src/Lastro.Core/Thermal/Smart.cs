namespace Lastro.Core.Thermal;

/// <summary>Página de saúde de disco SATA (SMART READ DATA): 512 bytes, trinta atributos de 12 bytes a partir do byte 2 e a soma de tudo igual a zero.</summary>
public static class Smart
{
    public const int Page = 512;
    /// <returns>°C, ou nulo quando a página não confere ou o disco não informa.</returns>
    public static int? Temperature(ReadOnlySpan<byte> page)
    {
        if (page.Length != Page) return null;
        byte sum = 0; var any = false;
        foreach (var b in page) { sum += b; any |= b != 0; }
        if (sum != 0 || !any) return null;
        int? air = null;
        for (var i = 0; i < 30; i++)
        {
            var a = page.Slice(2 + 12 * i, 12);
            // O byte baixo do valor bruto é o de agora. Os outros guardam mínima e máxima em alguns discos
            if (a[0] == 194 && a[5] is > 0 and < 100) return a[5];
            if (a[0] == 190 && a[5] is > 0 and < 100) air = a[5];
        }
        return air;
    }
}
