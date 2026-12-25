using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Lastro.Contracts;

/// <param name="News">O que mudou, em frases curtas para a pessoa.</param>
public sealed record AppRelease(Version Version, string File, long Size, string Sha256, string[] News);

/// <summary>
/// Versão nova do próprio Lastro. O aviso é um arquivo pequeno na página de versões, assinado com uma chave que não está no GitHub.
/// Sem assinatura certa, versão maior, tamanho e conteúdo iguais aos do aviso, nada é aberto. Do PC só sai o pedido do arquivo.
/// </summary>
public static partial class AppUpdate
{
    public const string List = "atualizacao.txt";
#if PROVA // só para provar a troca inteira num Windows descartável. O pacote publicado é conferido para não ter isto
    private static readonly string Source = Environment.GetEnvironmentVariable("LASTRO_PROVA_FONTE") ?? "";
    private static readonly string[] Keys = [Environment.GetEnvironmentVariable("LASTRO_PROVA_CHAVE") ?? ""];
#else
    private const string Source = "https://github.com/murilaiooo/lastro/releases";
    /// <summary>Chaves públicas: a de uso e a reserva, para o caso de a primeira se perder.</summary>
    private static readonly string[] Keys =
    [
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEPWlYIznj5qHdbZ1iS1g6MuXypL6prmhRRGsTJTDWPT6UZcwZEfKoCOXUmtmBa+jw82g8ZQ1LAWnnWumGkeLLiA==",
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEglU6b0AxfrSb3M4zAoaeWNoSFMZlO7hBtuL1YCzaZVyuggJajcLPzNjCFUIwG/09WQPTb/vkRrbXYFye6HBm1w==",
    ];
#endif
    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lastro");
    private static string Saved => Path.Combine(Folder, List);
    private static string Downloads => Path.Combine(Folder, "versao-nova");

    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,4}$", RegexOptions.CultureInvariant)] private static partial Regex Number();
    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)] private static partial Regex Hash();

    /// <summary>As frases do aviso no idioma da tela. Versões antigas do Lastro só leem as em português.</summary>
    private static string[] News(string[] lines) => [.. (Lang.English && lines.Any(l => l.StartsWith("news: ", StringComparison.Ordinal)) ? lines.Where(l => l.StartsWith("news: ", StringComparison.Ordinal)).Select(l => l[6..]) : lines.Where(l => l.StartsWith("novidade: ", StringComparison.Ordinal)).Select(l => l[10..])).Take(8)];

    /// <summary>Lê o aviso e confere a assinatura. Qualquer coisa fora do lugar: nulo.</summary>
    public static AppRelease? Read(string text, IReadOnlyList<string> keys)
    {
        const string mark = "\nassinatura: ";
        text = text.Replace("\r\n", "\n");
        var at = text.LastIndexOf(mark, StringComparison.Ordinal);
        if (at < 0 || text.Length > 32_768) return null;
        try
        {
            var signature = Convert.FromBase64String(text[(at + mark.Length)..].Trim());
            var body = text[..at];
            if (!keys.Any(k => Signed(k, body, signature))) return null;
            var lines = body.Split('\n');
            if (lines[0] != "Lastro, versão nova") return null;
            string One(string name) => lines.Single(l => l.StartsWith(name + ": ", StringComparison.Ordinal))[(name.Length + 2)..];
            var (v, size, hash) = (One("versao"), long.Parse(One("tamanho"), System.Globalization.CultureInfo.InvariantCulture), One("sha256"));
            if (!Number().IsMatch(v) || !Hash().IsMatch(hash) || size is < 1_000_000 or > 1_000_000_000) return null;
            return new(Version.Parse(v), $"Instalar-Lastro-{v}.exe", size, hash, News(lines));
        }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidOperationException or CryptographicException) { return null; }
    }
    private static bool Signed(string key, string body, byte[] signature)
    {
        using var k = ECDsa.Create();
        k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
        return k.VerifyData(Encoding.UTF8.GetBytes(body), signature, HashAlgorithmName.SHA256);
    }

    /// <summary>A versão dos programas em Arquivos de Programas, que é a que o instalador troca.</summary>
    public static Version Installed
    {
        get
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lastro", "Lastro.Service.exe");
            if (File.Exists(f)) { var i = System.Diagnostics.FileVersionInfo.GetVersionInfo(f); return new(i.FileMajorPart, i.FileMinorPart, i.FileBuildPart); }
            var own = typeof(AppUpdate).Assembly.GetName().Version!; return new(own.Major, own.Minor, own.Build);
        }
    }

    /// <summary>O último aviso guardado, se for de uma versão maior que a instalada. A assinatura é conferida de novo: o arquivo é da conta da pessoa.</summary>
    public static AppRelease? Pending()
    {
        try { return File.Exists(Saved) && Read(File.ReadAllText(Saved), Keys) is { } r && r.Version > Installed ? r : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public static DateTime? LookedUtc => File.Exists(Saved) ? File.GetLastWriteTimeUtc(Saved) : null;
    /// <summary>De hora em hora, e só com a procura ligada. Ao abrir a janela basta ter passado dez minutos: abrir e fechar várias vezes não repete o pedido.</summary>
    public static bool Due(bool on, DateTime? looked, DateTime now, bool opening = false) => on && (looked is not { } l || now - l >= TimeSpan.FromMinutes(opening ? 10 : 58) || l > now);

    /// <returns>Falso quando não deu para perguntar. Página sem aviso de versão não é erro.</returns>
    public static async Task<bool> Look()
    {
        try
        {
            using var http = Client(TimeSpan.FromSeconds(25)); http.MaxResponseContentBufferSize = 65_536;
            using var r = await http.GetAsync($"{Source}/latest/download/{List}");
            var text = r.StatusCode == HttpStatusCode.NotFound ? "" : await r.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
            if (text.Length > 0 && Read(text, Keys) is null) return false;
            Directory.CreateDirectory(Folder);
            var part = Saved + "." + Environment.ProcessId;
            await File.WriteAllTextAsync(part, text); File.Move(part, Saved, true);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Baixa o instalador e confere tamanho e conteúdo com o aviso assinado.</summary>
    /// <returns>O arquivo ainda aberto, sem permitir escrita, troca nem exclusão: o que foi conferido é o que vai abrir.</returns>
    public static async Task<FileStream> Download(AppRelease release, Action<int> progress)
    {
        Clean();
        // Pasta nova a cada vez: o instalador não encontra ali arquivo de mais ninguém
        var folder = Path.Combine(Downloads, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        if (new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace < release.Size * 8) throw new IOException($"Falta espaço no disco do Windows. São precisos {Math.Ceiling(release.Size * 8 / 1e9):0} GB livres.");
        var file = Path.Combine(folder, release.File);
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(60));
        using (var http = Client(Timeout.InfiniteTimeSpan))
        using (var r = await http.GetAsync($"{Source}/download/v{release.Version}/{release.File}", HttpCompletionOption.ResponseHeadersRead, limit.Token))
        {
            r.EnsureSuccessStatusCode();
            await using var i = await r.Content.ReadAsStreamAsync(limit.Token); await using var o = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
            var b = new byte[1 << 18]; long got = 0; var shown = -1; int n;
            while ((n = await i.ReadAsync(b, limit.Token)) > 0)
            {
                got += n; if (got > release.Size) throw new InvalidDataException("O arquivo baixado é maior que o anunciado.");
                await o.WriteAsync(b.AsMemory(0, n), limit.Token);
                var pct = (int)(got * 100 / release.Size); if (pct != shown) progress(shown = pct);
            }
        }
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (await Same(held, release)) return held;
        held.Dispose(); Clean();
        throw new InvalidDataException("O arquivo baixado não é o que foi assinado. Ele foi apagado.");
    }
    public static async Task<bool> Same(FileStream held, AppRelease release) =>
        held.Length == release.Size && Convert.ToHexStringLower(await SHA256.HashDataAsync(held)) == release.Sha256;

    /// <summary>Instaladores já usados. O que estiver aberto fica para a próxima.</summary>
    public static void Clean() { try { if (Directory.Exists(Downloads)) Directory.Delete(Downloads, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    private static HttpClient Client(TimeSpan wait)
    {
        var h = new HttpClient { Timeout = wait };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Lastro");
        return h;
    }
}
