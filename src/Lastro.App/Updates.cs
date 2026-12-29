using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Lastro.Contracts;
using Lastro.Core.Machine;

namespace Lastro.App;

internal sealed record UpdateNote(DateTime At, string Id, string Name, string? From, string To, bool Ok, string Text);
internal sealed record UpdateMemory(string[] Ignored, UpdateNote[] Done);

/// <summary>
/// Procura atualizações quando a pessoa pede ou, sozinho, no intervalo das Configurações. Instala só quando a pessoa pede. Programas pelo winget, do catálogo oficial da Microsoft. Drivers pelo Windows Update.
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
    /// <summary>O que está instalado e o catálogo conhece. Sem isto não dá para dizer "Em dia".</summary>
    public static IReadOnlyList<CatalogProgram>? Catalog { get; private set; }
    public static int Unread { get; private set; }
    /// <summary>Versão mais nova da placa NVIDIA, dita pela própria NVIDIA. Nulo quando ela não respondeu ou não há placa dela.</summary>
    public static LatestDriver? Card { get; private set; }
    public static string? CardInstalled { get; private set; }
    public static DateTime? DriversWhen { get; private set; }
    public static bool LookingDrivers { get; private set; }
    /// <summary>O Windows Update não diz quanto falta. A tela mostra quem já respondeu e há quanto tempo procura.</summary>
    public static DateTime LookStarted { get; private set; }
    public static bool CardAnswered { get; private set; }
    public static bool WindowsAnswered { get; private set; }
    public static string? ProgramsWhy { get; private set; }
    public static string? DriversWhy { get; private set; }
    public static DateTime? When { get; private set; }
    public static bool Looking { get; private set; }
    /// <summary>A Microsoft pede um aceite antes do primeiro uso do catálogo. Só a pessoa aceita.</summary>
    public static bool NeedsTerms { get; private set; }
    /// <summary>Programa em instalação. Um por vez.</summary>
    public static string? Installing { get; private set; }

    /// <summary>A captura de telas aperta os botões sozinha. Com os dados de verdade, ela nunca pode instalar nada.</summary>
    private static readonly bool Rehearsal = !Machine.Sample && Environment.GetCommandLineArgs().Contains("--captura");

    public static async Task Look(bool terms = false)
    {
        if (Looking || Installing is not null || _running || ProgramsRunning) return;
        Looking = true; _programRound.Clear(); foreach (var p in Programs ?? []) State.Remove(p.Id); Changed?.Invoke();
        try
        {
            if (Machine.Sample) { await Task.Delay(1200); (Programs, Catalog, When) = (Samples.Programs, Samples.Catalog, DateTime.Now); return; }
            await LookPrograms(terms);
            When = DateTime.Now; Keep(l => l with { Terms = NeedsTerms, Programs = Programs is { } p ? new(DateTime.UtcNow, [.. p], Catalog is { } c ? [.. c] : null, Unread) : l.Programs });
        }
        finally { Looking = false; Changed?.Invoke(); }
    }

    public static async Task LookForDrivers()
    {
        if (LookingDrivers || Installing is not null || _running || ProgramsRunning) return;
        (LookingDrivers, LookStarted, CardAnswered, WindowsAnswered) = (true, DateTime.Now, false, false); _round.Clear(); Restart = false;
        foreach (var k in (Drivers ?? []).Select(d => d.Offer.UpdateId).Append(CardKey)) State.Remove(k);
        Changed?.Invoke();
        try
        {
            if (Machine.Sample) { await Task.Delay(2500); (Drivers, Card, CardInstalled) = ([.. Samples.Offers.Select((o, i) => new DriverOffer(o, Samples.Installed[i + 1]))], new("600.10", new(2026, 9, 14), null), "600.10"); }
            else
            {
                async Task Say(Task t, Action done) { await t; done(); Moved?.Invoke(); }
                await Task.WhenAll(Say(LookDrivers(), () => WindowsAnswered = true), Say(LookCard(), () => CardAnswered = true));
            }
            DriversWhen = DateTime.Now; Keep(l => l with { Drivers = Drivers is { } d ? new(DateTime.UtcNow, [.. d], Card, CardInstalled) : l.Drivers });
        }
        finally { LookingDrivers = false; Changed?.Invoke(); }
    }

    private static void Keep(Func<Lookup, Lookup> change) { if (!Machine.Sample && !Rehearsal) Lookup.Save(change); }

    /// <summary>A procura sozinha: sem janela, sem aceitar termos e sem instalar. O ícone da bandeja lê o resultado e avisa.</summary>
    public static async Task Alone()
    {
        Lookup.Save(l => l with { TriedUtc = DateTime.UtcNow });
        await LookForDrivers(); await Look();
    }

    private static bool _recalled;
    /// <summary>Traz o que a última procura achou, para a tela não começar vazia. O que mudou de versão desde então sai da lista.</summary>
    public static async Task Recall()
    {
        if (_recalled || Machine.Sample) return; _recalled = true;
        var (l, programs, drivers) = await Task.Run(() => { var l = Lookup.Load(); return (l, l.Programs is null ? [] : InstalledPrograms.List(), l.Drivers is null ? [] : PresentDrivers.List()); });
        static bool Recent(DateTime utc) => utc <= DateTime.UtcNow && DateTime.UtcNow - utc < TimeSpan.FromDays(31);
        if (l.Programs is { } p && When is null && !Looking && Recent(p.Utc))
        {
            var done = Memory.Done.Where(d => d.Ok && d.At.ToUniversalTime() > p.Utc).Select(d => d.Id).ToHashSet();
            // Com o mesmo nome e outra versão, já foi atualizado por fora
            bool Still(ProgramUpdate u) => !done.Contains(u.Id) && (programs.Where(x => x.Name.Trim().Equals(u.Name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray() is not { Length: > 0 } same || u.Installed is null || same.Any(x => x.Version is null || x.Version == u.Installed));
            (Programs, Catalog, Unread, When) = ([.. p.Items.Where(Still)], p.Catalog, p.Unread, p.Utc.ToLocalTime());
        }
        if (l.Drivers is { } f && DriversWhen is null && !LookingDrivers && Recent(f.Utc))
        {
            var now = drivers.Where(d => d.Class.Equals("Display", StringComparison.OrdinalIgnoreCase) && d.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)).Select(d => Nvidia.FromWindows(d.Version)).FirstOrDefault(v => v is not null);
            (Drivers, Card, CardInstalled, DriversWhen) = ([.. f.Items.Where(o => drivers.Any(d => d.Device == o.For.Device && d.Version == o.For.Version))], now is null ? null : f.Card, now, f.Utc.ToLocalTime());
        }
        Changed?.Invoke();
    }
    /// <summary>A hora da procura, com o dia quando não foi hoje.</summary>
    public static string At(DateTime t) => t.Date == DateTime.Today ? $"Procurei às {t:HH:mm}" : $"Procurei em {t.ToString(Time.F("d MMM, HH:mm"), Time.Pt)}";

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

    // Fila de drivers ------------------------------------------------------------------------
    private static readonly List<DriverOffer> _wait = []; private static bool _cardWaits, _running;
    private static readonly List<string> _round = [];
    /// <summary>Só o andamento mudou: a tela troca o texto e a barra, sem montar tudo de novo.</summary>
    public static event Action? Moved;
    /// <summary>Quanto cada instalação andou, de 0 a 100. Nulo é "trabalhando, sem porcentagem".</summary>
    public static readonly Dictionary<string, int?> Percent = [];
    private static double _share;
    public static bool Restart { get; private set; }
    public static bool Running => _running;
    private static bool Over(string k) => k != Installing && State.TryGetValue(k, out var s) && s.Ink != "Ink2";
    /// <summary>Desta leva: quantos são, quantos terminaram, quantos deram certo, e o todo de 0 a 100.</summary>
    public static (int Total, int Over, int Good, int Percent) Round =>
        (_round.Count, _round.Count(Over), _round.Count(k => State.TryGetValue(k, out var s) && s.Ink == "Acc"), _round.Count == 0 ? 0 : (int)((_round.Count(Over) + (Installing is not null ? _share : 0)) * 100 / _round.Count));
    public static bool Waiting(string key) => _running && (_wait.Exists(o => o.Offer.UpdateId == key) || key == CardKey && _cardWaits || _round.Contains(key) && !Over(key));

    /// <summary>Põe na fila e começa. Clicar em outro driver durante a instalação só o deixa para depois.</summary>
    public static void Enqueue(IEnumerable<DriverOffer> offers, bool card)
    {
        if (ProgramsRunning || Rehearsal) return;
        if (!_running) { _round.Clear(); Restart = false; }
        void Add(string k) { _round.Remove(k); _round.Add(k); State[k] = ("Na fila", "Ink2"); }
        foreach (var o in offers)
        {
            var k = o.Offer.UpdateId; if (Waiting(k) || State.TryGetValue(k, out var was) && was.Ink == "Acc") continue;
            if (Winget.Refused("", o.Offer.Title) is { } no || !Machine.Sample && !Guid.TryParse(k, out _) && (no = "O Windows Update não identificou este driver") is not null) { State[k] = (no, "Warn"); continue; }
            Add(k); _wait.Add(o);
        }
        if (card && !Waiting(CardKey)) { Add(CardKey); _cardWaits = true; }
        Changed?.Invoke(); if (!_running && (_wait.Count > 0 || _cardWaits)) _ = Work();
    }
    private static async Task Work()
    {
        _running = true;
        try
        {
            while (true)
            {
                _share = 0;
                if (_wait.Count > 0) { DriverOffer[] lot = [.. _wait]; _wait.Clear(); if (!await Install(lot)) { foreach (var o in _wait) State[o.Offer.UpdateId] = (Gone, "Warn"); _wait.Clear(); if (_cardWaits) (_cardWaits, State[CardKey]) = (false, (Gone, "Warn")); } }
                else if (_cardWaits) { _cardWaits = false; if (!await InstallCard() && State[CardKey].Ink == "Ink2") State[CardKey] = ("Procure de novo antes de instalar", "Warn"); }
                else break;
            }
        }
        finally { _running = false; Installing = null; Percent.Clear(); Changed?.Invoke(); }
    }
    private const string Gone = "Cancelado. Nada mudou";

    /// <summary>
    /// Instala drivers do Windows Update, e só aqueles, com um único pedido de administrador. Quem roda como administrador é o PowerShell do Windows,
    /// com um roteiro fixo: assim nenhum arquivo que outro programa possa trocar ganha esse poder. A volta é o ponto de restauração e o "Reverter driver" do Windows.
    /// </summary>
    /// <returns>Falso quando a pessoa disse Não ao pedido do Windows.</returns>
    private static async Task<bool> Install(DriverOffer[] lot)
    {
        string K(int i) => lot[i].Offer.UpdateId;
        var ended = new bool[lot.Length]; Installing = K(0); State[K(0)] = ("Esperando o seu Sim na janela do Windows", "Ink2"); Percent[K(0)] = null; Changed?.Invoke();
        void End(int i, bool ok, string text)
        {
            if (ended[i]) return; ended[i] = true; var d = lot[i]; State[K(i)] = (text, ok ? "Acc" : "Warn"); Percent.Remove(K(i)); _share = 0;
            if (Installing == K(i)) Installing = i + 1 < lot.Length ? K(i + 1) : null;
            if (Installing is { } next) (State[next], Percent[next]) = (("Preparando", "Ink2"), null);
            if (!Machine.Sample) Save(Memory with { Done = [new(DateTime.Now, K(i), d.For.Device, d.For.Version, d.Offer.Date?.ToString(Time.F("dd/MM/yyyy"), Time.Pt) ?? "nova", ok, text), .. Memory.Done.Take(199)] });
            Changed?.Invoke();
        }
        void Rest(string text) { for (var i = 0; i < lot.Length; i++) End(i, false, text); }
        void Take(string line)
        {
            if (DriverInstall.Read(line, lot.Length) is not { } s || ended[s.Index]) return;
            if (s.Final) { Restart |= s.Restart; End(s.Index, s.Ok, s.Text); return; }
            Installing = K(s.Index); _share = s.Share; State[K(s.Index)] = (s.Text, "Ink2"); Percent[K(s.Index)] = s.Percent; Moved?.Invoke();
        }
        if (Machine.Sample)
        {
            for (var i = 0; i < lot.Length; i++)
                foreach (var l in new[] { "P" }.Concat(Enumerable.Range(0, 11).Select(x => $"B {x * 10}")).Concat(Enumerable.Range(0, 11).Select(x => $"I {x * 10}")).Append(i == 1 ? "F 10" : "F 0")) { await Task.Delay(120); Take($"{i} {l}"); }
            return true;
        }
        try
        {
            var id = Guid.NewGuid();
            using var pipe = new System.IO.Pipes.NamedPipeServerStream(DriverInstall.Name(id), System.IO.Pipes.PipeDirection.In, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
            var script = DriverInstall.Script([.. lot.Select(d => Guid.Parse(d.Offer.UpdateId))], id, RestoreOn);
            using var p = await Task.Run(() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }));
            State[K(0)] = ("Preparando", "Ink2"); Moved?.Invoke();
            using var stop = new CancellationTokenSource();
            async Task Listen()
            {
                try { await pipe.WaitForConnectionAsync(stop.Token); using var r = new StreamReader(pipe); while (await r.ReadLineAsync(stop.Token) is { } line) Take(line); }
                catch (Exception e) when (e is IOException or OperationCanceledException) { }
            }
            var heard = Listen();
            try { await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(30 * lot.Length)); stop.CancelAfter(3000); await heard; Rest("O Windows não disse como terminou. Procure de novo para conferir"); }
            catch (TimeoutException) { stop.Cancel(); await heard; Rest("Demorou demais. A instalação pode continuar por conta própria"); }
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { Rest(Gone); return false; }
        catch (IOException) { Rest("Não deu para começar. Nada mudou"); return true; }
    }

    public const string CardKey = "nvidia";
    /// <summary>
    /// Baixa da NVIDIA e abre o instalador dela, sem janelas. Só roda com a assinatura da NVIDIA conferida, e o arquivo fica preso contra troca
    /// da conferência até o fim. O Windows mostra o nome da NVIDIA no pedido de administrador. O que vale como certo é a versão instalada, lida depois.
    /// </summary>
    private static async Task<bool> InstallCard()
    {
        if (Installing is not null || Card is not { } c || c.File is null || Nvidia.FileOf(c.File) is not { } url || CardInstalled is not { } from || !Nvidia.Newer(c.Version, from)) return false;
        Installing = CardKey; void Tell(string s, int? pct = null, double share = 0) { (State[CardKey], Percent[CardKey], _share) = ((s, "Ink2"), pct, share); Moved?.Invoke(); }
        Tell("Baixando da NVIDIA"); Changed?.Invoke(); var (ok, text) = (false, ""); DirectoryInfo? own = null;
        try
        {
            if (Machine.Sample) { for (var i = 0; i <= 100; i += 5) { Tell($"Baixando da NVIDIA, {i} %", i, i / 200.0); await Task.Delay(100); } (ok, text, CardInstalled) = (true, "Atualizado", c.Version); return true; }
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
                while ((n = await i.ReadAsync(b, limit.Token)) > 0) { await o.WriteAsync(b.AsMemory(0, n), limit.Token); got += n; var pct = (int)(got * 100 / total); if (pct != shown) Tell($"Baixando da NVIDIA, {shown = pct} %", pct, pct / 200.0); }
                if (got != total) { text = "A internet caiu no meio. Nada mudou"; return false; }
            }
            using (var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Tell("Conferindo a assinatura da NVIDIA", null, .5);
                if (!await Task.Run(() => Signature.By(hold, file, "NVIDIA Corporation"))) { text = "O arquivo não tem a assinatura da NVIDIA. Foi apagado, e nada mudou"; return false; }
                Tell("Instalando. A tela pode piscar por alguns minutos", null, .6);
                using var p = Process.Start(new ProcessStartInfo(file, "-s -noreboot") { UseShellExecute = true, Verb = "runas" });
                await p!.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(30));
                var now = await Task.Run(() => PresentDrivers.List().Where(d => d.Class.Equals("Display", StringComparison.OrdinalIgnoreCase) && d.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)).Select(d => Nvidia.FromWindows(d.Version)).FirstOrDefault(v => v is not null));
                if (now is not null) CardInstalled = now;
                Restart |= now == c.Version && p.ExitCode != 0; (ok, text) = now == c.Version ? (true, p.ExitCode == 0 ? "Atualizado" : "Atualizado. Reinicie o PC para terminar") : (false, $"O instalador terminou com o código {p.ExitCode}, e a versão continua {now ?? "sem leitura"}. Reinicie o PC e confira");
            }
        }
        catch (System.ComponentModel.Win32Exception) { text = "Cancelado. Nada mudou"; }
        catch (TimeoutException) { text = "Passou de 30 minutos. A instalação pode continuar por conta própria"; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { text = "Não deu para baixar. Nada mudou"; }
        finally
        {
            try { own?.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Installing = null; Percent.Remove(CardKey); State[CardKey] = (text, ok ? "Acc" : "Warn");
            if (!Machine.Sample) Save(Memory with { Done = [new(DateTime.Now, CardKey, "Driver da placa de vídeo", from, c.Version, ok, text), .. Memory.Done.Take(199)] });
            Changed?.Invoke();
        }
        return ok;
    }

    private static async Task LookPrograms(bool terms)
    {
        (NeedsTerms, ProgramsWhy, Catalog) = (false, null, null);
        try
        {
            string[] a = ["upgrade", "--source", "winget", "--include-unknown", "--disable-interactivity"];
            string[] b = ["list", "--source", "winget", "--disable-interactivity"];
            // Um depois do outro: o primeiro pode baixar o catálogo novo, e os dois respondem sobre o mesmo
            var (code, text) = await Run(terms ? [.. a, "--accept-source-agreements"] : a, 180);
            if (code == Winget.SourceTerms) { (NeedsTerms, Programs) = (true, null); return; }
            var r = Winget.Read(text);
            // Sem nada para atualizar, o winget não desenha tabela: uma frase curta ou um código próprio. Texto que não deu para entender nunca vira "em dia"
            if (r is null && (code is unchecked((int)0x8A15002B) or unchecked((int)0x8A150014) || code == 0 && text.Split('\n').Count(l => l.Trim().Length > 0) <= 2)) r = new([], 0);
            if (r is null) { (Programs, ProgramsWhy) = (null, code == 0 ? "Não deu para entender a resposta do Windows" : $"O Windows não respondeu à procura. Código {unchecked((uint)code):X}"); return; }
            var (known, table) = await Run(b, 120); Catalog = known == 0 ? Winget.ReadCatalog(table) : null;
            (Programs, Unread) = ([.. r.Items.Where(x => Winget.Refused(x.Id, x.Name) is null)], r.Unread);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { (Programs, ProgramsWhy) = (null, "Falta o Instalador de Aplicativo do Windows. Ele é grátis na Microsoft Store"); }
        catch (TimeoutException) { (Programs, ProgramsWhy) = (null, "Demorou demais. Tente de novo"); }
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

    // Fila de programas ----------------------------------------------------------------------
    private static readonly List<(ProgramUpdate Program, bool Terms)> _programs = []; private static readonly List<string> _programRound = [];
    public static bool ProgramsRunning { get; private set; }
    public static bool Queued(string id) => _programs.Exists(x => x.Program.Id == id);
    /// <summary>Desta leva: quantos são, quantos terminaram e quantos deram certo.</summary>
    public static (int Total, int Over, int Good) ProgramRound => (_programRound.Count, _programRound.Count(k => !Queued(k) && Over(k)), _programRound.Count(k => State.TryGetValue(k, out var s) && s.Ink == "Acc"));

    /// <summary>Põe na fila e começa. Um por vez, porque o Windows só aceita um instalador por vez.</summary>
    /// <param name="terms">A pessoa leu e aceitou os termos deste programa.</param>
    public static void Enqueue(IEnumerable<ProgramUpdate> programs, bool terms = false)
    {
        if (Rehearsal || _running || Looking || LookingDrivers || Installing is not null && !ProgramsRunning) return;
        if (!ProgramsRunning) _programRound.Clear();
        foreach (var p in programs)
        {
            if (Queued(p.Id) || Installing == p.Id || !Winget.ValidId(p.Id) || Winget.Refused(p.Id, p.Name) is not null || State.TryGetValue(p.Id, out var was) && was.Ink == "Acc") continue;
            _programRound.Remove(p.Id); _programRound.Add(p.Id); _programs.Add((p, terms)); State[p.Id] = ("Na fila", "Ink2");
        }
        Changed?.Invoke(); if (!ProgramsRunning && _programs.Count > 0) _ = WorkPrograms();
    }
    /// <summary>Tira da fila. O que já está instalando termina: parar um instalador no meio pode estragar o programa.</summary>
    public static void Unqueue(string? id = null)
    {
        foreach (var (p, _) in _programs.Where(x => id is null || x.Program.Id == id).ToArray()) { _programs.RemoveAll(x => x.Program.Id == p.Id); _programRound.Remove(p.Id); State.Remove(p.Id); }
        Changed?.Invoke();
    }
    private static async Task WorkPrograms()
    {
        ProgramsRunning = true;
        try { while (_programs.Count > 0) { var (p, terms) = _programs[0]; _programs.RemoveAt(0); await Install(p, terms); } }
        finally { ProgramsRunning = false; Changed?.Invoke(); }
    }

    /// <summary>Atualiza um programa. O Windows pede o Sim de administrador quando o instalador precisa.</summary>
    private static async Task Install(ProgramUpdate p, bool terms)
    {
        void Tell(string text, int? pct) { State[p.Id] = (text, "Ink2"); Percent[p.Id] = pct; Moved?.Invoke(); }
        Installing = p.Id; Tell("Preparando", null); Changed?.Invoke();
        var (ok, text) = (false, "");
        try
        {
            if (Machine.Sample) { for (var i = 0; i <= 100; i += 10) { Tell($"Baixando, {i} %", i); await Task.Delay(120); } Tell(Putting, null); await Task.Delay(900); (ok, text) = (true, "Atualizado"); }
            else
            {
                string[] a = ["upgrade", "--id", p.Id, "--exact", "--source", "winget", "--version", p.Available, "--silent", "--disable-interactivity"];
                if (p.Installed is null) a = [.. a, "--include-unknown"];
                var last = -1; var ui = SynchronizationContext.Current;
                // O winget conta os megabytes baixados. Da instalação ele não diz quanto falta, então a barra só mostra que está trabalhando
                void Line(string l) { if (Winget.Downloaded(l) is { } n && n != last) { last = n; ui?.Post(_ => { if (Installing == p.Id) if (n < 100) Tell($"Baixando, {n} %", n); else Tell(Putting, null); }, null); } }
                var (code, _) = await Run(terms ? [.. a, "--accept-package-agreements"] : a, 1800, Line);
                (ok, text) = code == Winget.PackageTerms ? (false, Terms) : Winget.Outcome(code);
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { text = "Falta o Instalador de Aplicativo do Windows"; }
        catch (TimeoutException) { text = "Passou de 30 minutos. A instalação pode continuar por conta própria"; }
        Installing = null; Percent.Remove(p.Id); State[p.Id] = (text, ok ? "Acc" : "Warn");
        if (!Machine.Sample) Save(Memory with { Done = [new(DateTime.Now, p.Id, p.Name, p.Installed, p.Available, ok, text), .. Memory.Done.Take(199)] });
        Changed?.Invoke();
    }
    private const string Putting = "Instalando. O Windows pode pedir o seu Sim";
    public const string Terms = "Este programa pede que você aceite os termos dele";

    public static void Ignore(string id, bool on) { Save(Memory with { Ignored = on ? [.. Memory.Ignored.Append(id).Distinct()] : [.. Memory.Ignored.Where(x => x != id)] }); Changed?.Invoke(); }

    private static UpdateMemory Load()
    {
        try { if (!Machine.Sample && File.Exists(FileName) && JsonSerializer.Deserialize<UpdateMemory>(File.ReadAllText(FileName)) is { Ignored: not null, Done: not null } m) return new([.. m.Ignored.Where(x => x is not null)], [.. m.Done.Where(d => d is { Id: not null, Name: not null, To: not null, Text: not null })]); }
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

    private static async Task<(int Code, string Text)> Run(string[] args, int seconds, Action<string>? line = null)
    {
        var s = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args) s.ArgumentList.Add(a);
        using var p = Process.Start(s) ?? throw new FileNotFoundException("winget");
        p.StandardInput.Close();
        var o = line is null ? p.StandardOutput.ReadToEndAsync() : Follow(p.StandardOutput, line); var e = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds));
        await e;
        return (p.ExitCode, await o);
    }
    /// <summary>O winget reescreve a mesma linha com \r para mostrar o andamento.</summary>
    private static async Task<string> Follow(StreamReader r, Action<string> line)
    {
        var (all, now, buf) = (new StringBuilder(), new StringBuilder(), new char[512]);
        while (await r.ReadAsync(buf.AsMemory()).ConfigureAwait(false) is > 0 and var n)
        {
            if (all.Length < 1 << 20) all.Append(buf, 0, n);
            for (var i = 0; i < n; i++) if (buf[i] is '\r' or '\n') { line(now.ToString()); now.Clear(); } else if (now.Length < 4096) now.Append(buf[i]);
        }
        return all.ToString();
    }
}
