using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

internal sealed record UpdateNote(DateTime At, string Id, string Name, string? From, string To, bool Ok, string Text);
internal sealed record UpdateMemory(string[] Ignored, UpdateNote[] Done);
internal sealed record DriverOffer(OfferedDriver Offer, InstalledDriver For);

/// <summary>
/// Procura e instala atualizações, só quando a pessoa pede. Programas pelo winget, do catálogo oficial da Microsoft. Drivers pelo Windows Update.
/// Continua de pé quando a pessoa troca de tela: uma instalação não para no meio.
/// </summary>
internal static class Updates
{
    private static readonly string FileName = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(UserPrefs.File))!, "atualizacoes.json");
    public static readonly Dictionary<string, (string Text, string Ink)> State = [];
    public static event Action? Changed;
    public static UpdateMemory Memory { get; private set; } = Load();
    public static IReadOnlyList<ProgramUpdate>? Programs { get; private set; }
    public static IReadOnlyList<DriverOffer>? Drivers { get; private set; }
    public static int Unread { get; private set; }
    /// <summary>Versão mais nova da placa NVIDIA, dita pela própria NVIDIA. Nulo quando ela não respondeu ou não há placa dela.</summary>
    public static LatestDriver? Card { get; private set; }
    public static string? CardInstalled { get; private set; }
    public static DateTime? DriversWhen { get; private set; }
    public static bool LookingDrivers { get; private set; }
    public static string? ProgramsWhy { get; private set; }
    public static string? DriversWhy { get; private set; }
    public static DateTime? When { get; private set; }
    public static bool Looking { get; private set; }
    /// <summary>A Microsoft pede um aceite antes do primeiro uso do catálogo. Só a pessoa aceita.</summary>
    public static bool NeedsTerms { get; private set; }
    /// <summary>Programa em instalação. Um por vez.</summary>
    public static string? Installing { get; private set; }

    public static async Task Look(bool terms = false)
    {
        if (Looking || Installing is not null) return;
        Looking = true; State.Clear(); Changed?.Invoke();
        try
        {
            if (Machine.Sample) { (Programs, When) = (Samples.Programs, DateTime.Now); return; }
            await LookPrograms(terms);
            When = DateTime.Now;
        }
        finally { Looking = false; Changed?.Invoke(); }
    }

    public static async Task LookForDrivers()
    {
        if (LookingDrivers || Installing is not null) return;
        LookingDrivers = true; Changed?.Invoke();
        try
        {
            if (Machine.Sample) (Drivers, Card, CardInstalled) = ([.. Samples.Offers.Select(o => new DriverOffer(o, Samples.Installed[1]))], new("600.10", new(2026, 9, 14), null), "600.10");
            else await Task.WhenAll(LookDrivers(), LookCard());
            DriversWhen = DateTime.Now;
        }
        finally { LookingDrivers = false; Changed?.Invoke(); }
    }

    /// <summary>Pergunta à NVIDIA pelo modelo da placa. Vai só o modelo e a versão do Windows.</summary>
    private static async Task LookCard()
    {
        (Card, CardInstalled) = (null, null);
        if (await Task.Run(() => Machine.Read().Gpus.FirstOrDefault(g => g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))) is not { Driver: { } have } g) return;
        CardInstalled = have;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 4 << 20 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
            if (Nvidia.Product(await http.GetStringAsync("https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3"), g.Name) is not var (series, product)) return;
            var os = Environment.OSVersion.Version.Build >= 22000 ? 135 : 57;
            Card = Nvidia.Latest(await http.GetStringAsync($"https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={series}&pfid={product}&osID={os}&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1"));
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { }
    }

    /// <summary>Cópia de segurança do Windows antes de trocar um driver.</summary>
    public static bool RestoreOn => Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval", null) is 1;

    /// <summary>
    /// Instala um driver do Windows Update, e só aquele. Quem roda como administrador é o PowerShell do Windows, com um roteiro fixo:
    /// assim nenhum arquivo que outro programa possa trocar ganha esse poder. A volta é o ponto de restauração e o "Reverter driver" do Windows.
    /// </summary>
    public static async Task<bool> Install(DriverOffer d)
    {
        if (Installing is not null || !Guid.TryParse(d.Offer.UpdateId, out var id) && !Machine.Sample || Winget.Refused("", d.Offer.Title) is not null) return false;
        var key = d.Offer.UpdateId; Installing = key; State[key] = ("Esperando o seu Sim. Depois, baixa e instala", "Ink2"); Changed?.Invoke();
        var (ok, text) = (false, "");
        try
        {
            if (Machine.Sample) { await Task.Delay(1500); (ok, text) = (true, "Atualizado"); }
            else
            {
                var script = $$"""
                    $ErrorActionPreference='Stop'
                    try { Checkpoint-Computer -Description 'Lastro: antes de atualizar um driver' -RestorePointType DEVICE_DRIVER_INSTALL -WarningAction SilentlyContinue } catch { }
                    try {
                      $s=New-Object -ComObject Microsoft.Update.Session; $s.ClientApplicationID='Lastro'
                      $f=$s.CreateUpdateSearcher().Search("UpdateID='{{id}}' and Type='Driver' and IsInstalled=0").Updates
                      if ($f.Count -ne 1) { exit 11 }
                      $u=$f.Item(0); if (-not $u.EulaAccepted) { $u.AcceptEula() }
                      $c=New-Object -ComObject Microsoft.Update.UpdateColl; [void]$c.Add($u)
                      $b=$s.CreateUpdateDownloader(); $b.Updates=$c; if ($b.Download().ResultCode -ne 2) { exit 12 }
                      $i=$s.CreateUpdateInstaller(); $i.Updates=$c; $r=$i.Install()
                      if ($r.ResultCode -ne 2) { exit 13 }; if ($r.RebootRequired) { exit 10 }; exit 0
                    } catch { exit 14 }
                    """;
                using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
                await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(30));
                (ok, text) = p.ExitCode switch
                {
                    0 => (true, "Atualizado"), 10 => (true, "Atualizado. Reinicie o PC para terminar"), 11 => (false, "O Windows Update não oferece mais este driver"), 12 => (false, "Não deu para baixar. Nada mudou"),
                    13 => (false, "O Windows não conseguiu instalar e manteve o driver anterior"), _ => (false, $"Não atualizou. Código {p.ExitCode}"),
                };
            }
        }
        catch (System.ComponentModel.Win32Exception) { text = "Cancelado. Nada mudou"; }
        catch (TimeoutException) { text = "Passou de 30 minutos. A instalação pode continuar por conta própria"; }
        Installing = null; State[key] = (text, ok ? "Acc" : "Warn");
        if (!Machine.Sample) Save(Memory with { Done = [new(DateTime.Now, key, d.For.Device, d.For.Version, d.Offer.Date?.ToString(Time.F("dd/MM/yyyy"), Time.Pt) ?? "nova", ok, text), .. Memory.Done.Take(199)] });
        Changed?.Invoke();
        return ok;
    }

    public const string CardKey = "nvidia";
    /// <summary>
    /// Baixa da NVIDIA e abre o instalador dela, sem janelas. Só roda com a assinatura da NVIDIA conferida, e o arquivo fica preso contra troca
    /// da conferência até o fim. O Windows mostra o nome da NVIDIA no pedido de administrador. O que vale como certo é a versão instalada, lida depois.
    /// </summary>
    public static async Task<bool> InstallCard()
    {
        if (Installing is not null || Card is not { } c || c.File is null || Nvidia.FileOf(c.File) is not { } url || CardInstalled is not { } from || !Nvidia.Newer(c.Version, from)) return false;
        Installing = CardKey; void Tell(string s) { State[CardKey] = (s, "Ink2"); Changed?.Invoke(); }
        Tell("Baixando da NVIDIA"); var (ok, text) = (false, ""); DirectoryInfo? own = null;
        try
        {
            if (Machine.Sample) { await Task.Delay(1500); (ok, text, CardInstalled) = (true, "Atualizado", c.Version); return true; }
            // Pasta só dele, criada agora: o instalador não encontra ali arquivo de mais ninguém
            own = Directory.CreateTempSubdirectory("Lastro-"); var file = Path.Combine(own.FullName, "driver-nvidia.exe");
            using (var http = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"); using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(60));
                using var r = await http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, limit.Token); r.EnsureSuccessStatusCode();
                if (r.Content.Headers.ContentLength is not (> 50_000_000 and < 4_000_000_000 and var total)) { text = "A NVIDIA respondeu com um arquivo estranho. Nada mudou"; return false; }
                if (new DriveInfo(Path.GetPathRoot(file)!).AvailableFreeSpace < total * 4) { text = $"Falta espaço no disco do Windows. São precisos {total * 4 / 1e9:0} GB livres"; return false; }
                await using var i = await r.Content.ReadAsStreamAsync(limit.Token); await using var o = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
                var b = new byte[1 << 20]; long got = 0; var shown = -1; int n;
                while ((n = await i.ReadAsync(b, limit.Token)) > 0) { await o.WriteAsync(b.AsMemory(0, n), limit.Token); got += n; var pct = (int)(got * 100 / total); if (pct != shown) Tell($"Baixando da NVIDIA, {shown = pct} %"); }
                if (got != total) { text = "A internet caiu no meio. Nada mudou"; return false; }
            }
            using (var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Tell("Conferindo a assinatura da NVIDIA");
                if (!await Task.Run(() => Signature.By(hold, file, "NVIDIA Corporation"))) { text = "O arquivo não tem a assinatura da NVIDIA. Foi apagado, e nada mudou"; return false; }
                Tell("Instalando. A tela pode piscar por alguns minutos");
                using var p = Process.Start(new ProcessStartInfo(file, "-s -noreboot") { UseShellExecute = true, Verb = "runas" });
                await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(30));
                var now = await Task.Run(() => PresentDrivers.List().Where(d => d.Class.Equals("Display", StringComparison.OrdinalIgnoreCase) && d.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)).Select(d => Nvidia.FromWindows(d.Version)).FirstOrDefault(v => v is not null));
                if (now is not null) CardInstalled = now;
                (ok, text) = now == c.Version ? (true, p.ExitCode == 0 ? "Atualizado" : "Atualizado. Reinicie o PC para terminar") : (false, $"O instalador terminou com o código {p.ExitCode}, e a versão continua {now ?? "sem leitura"}. Reinicie o PC e confira");
            }
        }
        catch (System.ComponentModel.Win32Exception) { text = "Cancelado. Nada mudou"; }
        catch (TimeoutException) { text = "Passou de 30 minutos. A instalação pode continuar por conta própria"; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { text = "Não deu para baixar. Nada mudou"; }
        finally
        {
            try { own?.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Installing = null; State[CardKey] = (text, ok ? "Acc" : "Warn");
            if (!Machine.Sample) Save(Memory with { Done = [new(DateTime.Now, CardKey, "Driver da placa de vídeo", from, c.Version, ok, text), .. Memory.Done.Take(199)] });
            Changed?.Invoke();
        }
        return ok;
    }

    private static async Task LookPrograms(bool terms)
    {
        (NeedsTerms, ProgramsWhy) = (false, null);
        try
        {
            string[] a = ["upgrade", "--source", "winget", "--include-unknown", "--disable-interactivity"];
            var (code, text) = await Run(terms ? [.. a, "--accept-source-agreements"] : a, 180);
            if (code == Winget.SourceTerms) { (NeedsTerms, Programs) = (true, null); return; }
            var r = Winget.Read(text);
            // Sem nada para atualizar, o winget não desenha tabela: uma frase curta ou um código próprio. Texto que não deu para entender nunca vira "em dia"
            if (r is null && (code is unchecked((int)0x8A15002B) or unchecked((int)0x8A150014) || code == 0 && text.Split('\n').Count(l => l.Trim().Length > 0) <= 2)) r = new([], 0);
            if (r is null) { (Programs, ProgramsWhy) = (null, code == 0 ? "Não deu para entender a resposta do winget" : $"O winget não respondeu. Código {unchecked((uint)code):X}"); return; }
            (Programs, Unread) = ([.. r.Items.Where(x => Winget.Refused(x.Id, x.Name) is null)], r.Unread);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { (Programs, ProgramsWhy) = (null, "O winget não está neste PC. Ele vem no Instalador de Aplicativo, da Microsoft Store"); }
        catch (TimeoutException) { (Programs, ProgramsWhy) = (null, "O winget demorou demais. Tente de novo"); }
    }

    private static async Task LookDrivers()
    {
        DriversWhy = null;
        try
        {
            var find = Task.Run(() =>
            {
                var offers = new List<OfferedDriver>();
                dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)!)!;
                session.ClientApplicationID = "Lastro";
                dynamic found = session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0 and Type='Driver'").Updates;
                for (var i = 0; i < (int)found.Count; i++)
                {
                    dynamic u = found.Item(i);
                    DateOnly? date = u.DriverVerDate is DateTime { Year: > 1990 } d ? DateOnly.FromDateTime(d) : null;
                    offers.Add(new((string)u.Identity.UpdateID, (string)u.Title, (string)(u.DriverManufacturer ?? ""), (string)(u.DriverModel ?? ""), date, (string)(u.DriverHardwareID ?? "")));
                }
                return (IReadOnlyList<DriverOffer>)[.. Core.Machine.Drivers.Useful(offers, PresentDrivers.List()).Select(x => new DriverOffer(x.Offer, x.For))];
            });
            Drivers = await find.WaitAsync(TimeSpan.FromMinutes(4));
        }
        catch (TimeoutException) { (Drivers, DriversWhy) = (null, "O Windows Update demorou demais. Tente de novo"); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { (Drivers, DriversWhy) = (null, $"O Windows Update não respondeu. Código {e.HResult:X}"); }
    }

    /// <summary>Atualiza um programa. O Windows pede o Sim de administrador quando o instalador precisa.</summary>
    /// <param name="terms">A pessoa leu e aceitou os termos deste programa.</param>
    public static async Task<bool> Install(ProgramUpdate p, bool terms = false)
    {
        if (Installing is not null || !Winget.ValidId(p.Id) || Winget.Refused(p.Id, p.Name) is not null) return false;
        Installing = p.Id; State[p.Id] = ("Baixando e instalando. O Windows pode pedir o seu Sim", "Ink2"); Changed?.Invoke();
        var (ok, text) = (false, "");
        try
        {
            if (Machine.Sample) { await Task.Delay(1500); (ok, text) = (true, "Atualizado"); }
            else
            {
                string[] a = ["upgrade", "--id", p.Id, "--exact", "--source", "winget", "--version", p.Available, "--silent", "--disable-interactivity"];
                if (p.Installed is null) a = [.. a, "--include-unknown"];
                var (code, _) = await Run(terms ? [.. a, "--accept-package-agreements"] : a, 1800);
                (ok, text) = code == Winget.PackageTerms ? (false, Terms) : Winget.Outcome(code);
            }
        }
        catch (System.ComponentModel.Win32Exception) { text = "O winget não está neste PC"; }
        catch (TimeoutException) { text = "Passou de 30 minutos. A instalação pode continuar por conta própria"; }
        Installing = null; State[p.Id] = (text, ok ? "Acc" : "Warn");
        if (!Machine.Sample) Save(Memory with { Done = [new(DateTime.Now, p.Id, p.Name, p.Installed, p.Available, ok, text), .. Memory.Done.Take(199)] });
        Changed?.Invoke();
        return ok;
    }
    public const string Terms = "Este programa pede que você aceite os termos dele";

    public static void Ignore(string id, bool on) { Save(Memory with { Ignored = on ? [.. Memory.Ignored.Append(id).Distinct()] : [.. Memory.Ignored.Where(x => x != id)] }); Changed?.Invoke(); }

    private static UpdateMemory Load()
    {
        try { if (!Machine.Sample && File.Exists(FileName) && JsonSerializer.Deserialize<UpdateMemory>(File.ReadAllText(FileName)) is { Ignored: not null, Done: not null } m) return m; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new([], []);
    }
    private static void Save(UpdateMemory m)
    {
        Memory = m;
        if (Machine.Sample) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(FileName)!); File.WriteAllText(FileName + ".novo", JsonSerializer.Serialize(m)); File.Move(FileName + ".novo", FileName, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static async Task<(int Code, string Text)> Run(string[] args, int seconds)
    {
        var s = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args) s.ArgumentList.Add(a);
        using var p = Process.Start(s) ?? throw new FileNotFoundException("winget");
        p.StandardInput.Close();
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds));
        await e;
        return (p.ExitCode, await o);
    }
}
