using System.Text.Json;
using Lastro.Core.Machine;

namespace Lastro.Contracts;

public sealed record DriverOffer(OfferedDriver Offer, InstalledDriver For);
public sealed record FoundPrograms(DateTime Utc, ProgramUpdate[] Items, CatalogProgram[]? Catalog, int Unread);
/// <param name="Card">Versão mais nova da placa NVIDIA. Nulo sem placa dela ou sem resposta.</param>
public sealed record FoundDrivers(DateTime Utc, DriverOffer[] Items, LatestDriver? Card, string? CardInstalled);

/// <summary>O que a última procura por versões novas achou. Fica no perfil da pessoa. Quem procura é o aplicativo; o ícone só decide a hora e avisa.</summary>
/// <param name="TriedUtc">Última procura sozinha, com ou sem resposta.</param>
/// <param name="Terms">O catálogo da Microsoft ainda pede o aceite da pessoa. Só ela aceita, na tela.</param>
public sealed record Lookup(DateTime? TriedUtc = null, bool Terms = false, FoundPrograms? Programs = null, FoundDrivers? Drivers = null)
{
    /// <summary>Palavra que faz o aplicativo procurar sem abrir janela e sair. Nunca instala.</summary>
    public const string Word = "--procurar-novidades";
    public static readonly (int Days, string Text)[] Choices = [(0, "Nunca"), (1, "Todo dia"), (7, "Toda semana"), (15, "A cada 15 dias"), (30, "Todo mês")];
    private static readonly string FileName = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "procura.json");

    /// <summary>Vale a mais antiga das duas respostas. Sem resposta, tenta de novo no dia seguinte, e não a cada volta do relógio.</summary>
    public static bool Due(int days, Lookup l, DateTime now)
    {
        if (days <= 0) return false;
        bool Old(DateTime? at, double d) => at is not { } t || t > now || now - t >= TimeSpan.FromDays(d);
        return Old(l.TriedUtc, Math.Min(days, 1) * .9) && (Old(l.Drivers?.Utc, days) || (l.Terms ? Old(l.TriedUtc, days) : Old(l.Programs?.Utc, days)));
    }

    /// <summary>Quantos têm versão nova, sem os que a pessoa mandou ignorar e sem o driver de monitor, que é opcional.</summary>
    public (int Programs, int Drivers) Count(IReadOnlyCollection<string> ignored) =>
        (Programs?.Items.Count(p => !ignored.Contains(p.Id)) ?? 0,
         (Drivers?.Items.Count(d => Core.Machine.Drivers.Area(d.For.Class) != "Monitor") ?? 0) + (Drivers is { Card: { } c, CardInstalled: { } have } && Nvidia.Newer(c.Version, have) ? 1 : 0));

    /// <summary>Só o que a última procura respondeu. Sem isto, uma procura sem internet repetiria o aviso velho.</summary>
    public Lookup Latest() => this with { Programs = Programs?.Utc >= TriedUtc ? Programs : null, Drivers = Drivers?.Utc >= TriedUtc ? Drivers : null };

    /// <summary>A frase do aviso e a tela que o clique abre. Nulo quando não há nada novo.</summary>
    public static (string Text, string Place)? Notice((int Programs, int Drivers) n) => n switch
    {
        (0, 0) => null,
        (0, 1) => ("1 driver tem versão nova. Clique para ver.", "Drivers"),
        (0, var d) => ($"{d} drivers têm versão nova. Clique para ver.", "Drivers"),
        (1, 0) => ("1 programa tem versão nova. Clique para ver.", "Programas instalados"),
        (var p, 0) => ($"{p} programas têm versão nova. Clique para ver.", "Programas instalados"),
        var (p, d) => ($"Versão nova em programas ({p}) e em drivers ({d}). Clique para ver.", "Programas instalados"),
    };

    /// <summary>Sem o que veio pela metade: o arquivo pode ter sido cortado ou mexido, e a tela conta com nome e versão.</summary>
    private Lookup Sound() => this with
    {
        Programs = Programs is { Items: not null } p ? p with { Items = [.. p.Items.Where(x => x is { Name: not null, Id: not null, Available: not null })], Catalog = p.Catalog is { } c ? [.. c.Where(x => x is { Name: not null, Id: not null })] : null } : null,
        Drivers = Drivers is { Items: not null } d ? d with { Items = [.. d.Items.Where(x => x is { Offer: { UpdateId: not null, Title: not null, Maker: not null, Model: not null }, For: { Class: not null, Provider: not null, Device: not null } })], Card = d.Card is { Version: not null } k ? k : null } : null,
    };

    public static Lookup Load()
    {
        try { if (File.Exists(FileName) && JsonSerializer.Deserialize<Lookup>(File.ReadAllText(FileName)) is { } l) return l.Sound(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }
    public static void Save(Func<Lookup, Lookup> change)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(FileName)!); File.WriteAllText(FileName + ".novo", JsonSerializer.Serialize(change(Load()))); File.Move(FileName + ".novo", FileName, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
