using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace Lastro.Core.Machine;

/// <param name="File">Instalador no servidor de arquivos da NVIDIA. Nulo quando o endereço não é dela.</param>
public sealed record LatestDriver(string Version, DateOnly? Date, string? Page, string? File = null, string? Size = null);

/// <summary>Resposta do serviço em que o site da NVIDIA procura drivers. Só interpreta texto.</summary>
public static class Nvidia
{
    /// <returns>Série e produto, só com nome idêntico: placa de notebook tem outro driver.</returns>
    public static (string Series, string Product)? Product(string xml, string card)
    {
        static string Bare(string s) => s.Replace("NVIDIA ", "", StringComparison.OrdinalIgnoreCase).Trim();
        try
        {
            var v = XDocument.Parse(xml).Descendants("LookupValue").FirstOrDefault(x => Bare(x.Element("Name")?.Value ?? "").Equals(Bare(card), StringComparison.OrdinalIgnoreCase));
            return v?.Attribute("ParentID")?.Value is { } s && v.Element("Value")?.Value is { } p && s.All(char.IsAsciiDigit) && p.All(char.IsAsciiDigit) && s.Length > 0 && p.Length > 0 ? (s, p) : null;
        }
        catch (System.Xml.XmlException) { return null; }
    }
    public static LatestDriver? Latest(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var i = d.RootElement.GetProperty("IDS")[0].GetProperty("downloadInfo");
            string S(string k) => i.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? Uri.UnescapeDataString(v.GetString()!) : "";
            var version = S("Version");
            if (!decimal.TryParse(version, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)) return null;
            DateOnly? date = DateTime.TryParse(S("ReleaseDateTime"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? DateOnly.FromDateTime(t) : null;
            return new(version, date, Uri.TryCreate(S("DetailsURL"), UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host == "nvidia.com" || u.Host.EndsWith(".nvidia.com", StringComparison.Ordinal)) ? u.AbsoluteUri : null, FileOf(S("DownloadURL")), S("DownloadURLFileSize") is { Length: > 0 and < 20 } size ? size : null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { return null; }
    }
    /// <summary>Só https, só o servidor de arquivos da NVIDIA, só um instalador.</summary>
    public static string? FileOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u is { Scheme: "https", IsDefaultPort: true, UserInfo: "", Query: "", Fragment: "" } && u.Host.EndsWith(".download.nvidia.com", StringComparison.Ordinal) && u.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? u.AbsoluteUri : null;
    /// <summary>O Windows escreve 32.0.16.2147 o que a NVIDIA chama de 621.47: são os cinco últimos algarismos.</summary>
    public static string? FromWindows(string? v)
    {
        var d = new string((v ?? "").Where(char.IsAsciiDigit).ToArray());
        return v?.Split('.') is { Length: 4 } p && p[3].Length == 4 && d.Length >= 5 ? $"{d[^5..^2]}.{d[^2..]}" : null;
    }
    public static bool Newer(string latest, string installed) =>
        decimal.TryParse(latest, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var a) && decimal.TryParse(installed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var b) && a > b;
}
