namespace Lastro.Core.Machine;

/// <param name="Problem">Código do Windows. Zero é sem problema.</param>
public sealed record InstalledDriver(string Device, string Class, string Provider, string? Version, DateOnly? Date, int Problem, IReadOnlyList<string> HardwareIds);
/// <param name="HardwareId">Peça a que o Windows Update diz que ele serve.</param>
public sealed record OfferedDriver(string UpdateId, string Title, string Maker, string Model, DateOnly? Date, string HardwareId);

public static class Drivers
{
    /// <summary>Nome de área que qualquer pessoa entende. Nulo fica só na lista completa.</summary>
    public static string? Area(string cls) => cls.ToUpperInvariant() switch
    {
        "DISPLAY" => "Vídeo", "NET" => "Rede", "MEDIA" or "AUDIOENDPOINT" => "Som", "BLUETOOTH" => "Bluetooth", "USB" or "USBDEVICE" => "USB", "HDC" or "SCSIADAPTER" => "Discos",
        "SYSTEM" => "Placa-mãe", "MONITOR" => "Monitor", "PRINTER" => "Impressora", "CAMERA" or "IMAGE" => "Câmera", "PROCESSOR" => "Processador", "SECURITYDEVICES" => "Segurança", _ => null,
    };
    public static string? Trouble(int problem) => problem switch
    {
        0 => null, 22 => "Desligado no Windows", 28 => "Sem driver instalado", 45 => null, 14 => "Reinicie o PC para terminar", _ => $"Com erro no Windows (código {problem})",
    };
    /// <summary>
    /// O Windows Update também oferece driver de peça que não está ligada e driver mais velho que o instalado.
    /// Fica só o que serve a uma peça presente e tem data mais nova. Data não prova qual é melhor: a tela diz isso.
    /// </summary>
    public static IReadOnlyList<(OfferedDriver Offer, InstalledDriver For)> Useful(IEnumerable<OfferedDriver> offers, IReadOnlyList<InstalledDriver> have) =>
    [
        .. from o in offers
           where Winget.Refused("", o.Title) is null
           let d = have.FirstOrDefault(x => x.HardwareIds.Contains(o.HardwareId, StringComparer.OrdinalIgnoreCase))
           where d is not null && (d.Problem == 28 || o.Date is { } n && (d.Date is not { } was || n > was || d.Provider == "Microsoft" && n.Year >= 2010 && n > was))
           select (o, d),
    ];
    /// <summary>Página de drivers do fabricante. Só endereços oficiais, escritos aqui.</summary>
    public static string? Site(string maker)
    {
        (string Has, string Url)[] l =
        [
            ("NVIDIA", "https://www.nvidia.com/drivers"), ("AMD", "https://www.amd.com/support"), ("Advanced Micro", "https://www.amd.com/support"), ("Intel", "https://www.intel.com/content/www/us/en/download-center/home.html"),
            ("Micro-Star", "https://www.msi.com/support"), ("MSI", "https://www.msi.com/support"), ("ASUS", "https://www.asus.com/support/"), ("Gigabyte", "https://www.gigabyte.com/Support"), ("ASRock", "https://www.asrock.com/support/index.asp"),
            ("Dell", "https://www.dell.com/support"), ("Lenovo", "https://support.lenovo.com"), ("HP", "https://support.hp.com/drivers"), ("Hewlett", "https://support.hp.com/drivers"), ("Acer", "https://www.acer.com/support"),
        ];
        return l.FirstOrDefault(x => maker.StartsWith(x.Has, StringComparison.OrdinalIgnoreCase)).Url;
    }
}
