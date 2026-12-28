using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Ventoinhas pelo terminal e por atalho. Um perfil só entra por aqui depois de ter sido ativado uma vez na tela, onde a pessoa viu o que ele faz.</summary>
internal static class Command
{
    private static readonly string[] Words = ["--perfil", "--perfil-revisao", "--firmware", "--ventoinha", "--listar", "--sensores", "--estado", "--atualizar", "--compatibilidade", "--versao-nova", "--instalar-versao", "--fechar", "--ajuda", "--consulta", "--mcp", Lookup.Word, Tweaker.Word, TweakBench.Word];
    // As de baixo são para as provas das telas
    private static readonly string[] Window = ["--abrir", "--minimizar", "--fechar-ui", "--tela", "--ocorrencia", "--sem-bandeja", "--dev",
        "--captura", "--tamanho", "--claro", "--escuro", "--largo", "--grande", "--estreito", "--minimo", "--principais", "--rede", "--novas", "--termica", "--auditar", "--so", "--parte", "--fim", "--filme", "--roteiro", "--parado", "--procurar", "--importar", "--simples", "--completo"];
    /// <summary>Palavra desconhecida também cai aqui: responde que não entendeu, em vez de abrir a janela.</summary>
    public static bool Wanted(string[] a) => a.Any(x => Words.Contains(x) || x.StartsWith("--", StringComparison.Ordinal) && !Window.Contains(x));

    /// <returns>0 deu certo, 1 o serviço recusou, 2 comando errado, 3 o gravador não respondeu.</returns>
    public static int Run(string[] args)
    {
        // É um programa de janela: a saída precisa ser ligada ao terminal de quem chamou
        if (GetStdHandle(-11) is 0 or -1) AttachConsole(-1);
        var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        try { return Do(args, o).GetAwaiter().GetResult(); }
        catch (ServiceError e) { o.WriteLine(e.Message); return 1; }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or InvalidDataException) { o.WriteLine("O gravador do Lastro não respondeu."); return 3; }
    }

    private static async Task<int> Do(string[] a, TextWriter o)
    {
        if (a.Length == 2 && a[0] == TweakBench.Word) return await TweakBench.Run(a[1], o);
        if (a.Length > 0 && a[0] == Tweaker.Word) return Tweaker.Serve(a[1..]);
        if (a.Length > 0 && a[0] == Lookup.Word) { await Updates.Alone(); return 0; }
        if (a.Contains("--mcp")) return await Mcp.Serve(a, Console.OpenStandardInput(), o);
        if (a.Contains("--consulta")) return await Consulta.Run(a, o);
        var parts = a.Where(x => x != "--dev").ToArray();
        using var p = PipeClient.FromArgs(a);
        static bool Like(string x, string y) => string.Compare(x, y, Time.Pt, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;
        int Wrong(string s) { o.WriteLine(s); return 2; }
        if (parts.Length == 0 || parts.Skip(1).Any(s => s.StartsWith("--", StringComparison.Ordinal)) || a.Count(s => s == "--dev") > 1)
            return Wrong("Use um comando por vez. Consulte --ajuda.");
        var rest = parts[1..];
        switch (parts[0])
        {
            case "--perfil" when rest.Length == 1:
                var rows = (await p.AskAsync<ProfileRow[]>(Op.ProfileList)).Where(r => Like(r.Name, rest[0])).ToArray();
                if (rows.Length == 0) return Wrong($"Não há perfil chamado {rest[0]}. Use --listar.");
                if (rows.Select(r => r.Profile).Distinct().Skip(1).Any()) return Wrong("Há mais de um perfil com esse nome. Use --perfil-revisao.");
                if (rows.Where(r => r.ApprovedUtcMs is not null).MaxBy(r => r.Revision) is not { } pick) return Wrong($"{rows[0].Name} ainda não foi aprovado pela tela.");
                await p.AskAsync<bool>(Op.ProfileSelect, new RevisionRequest(pick.Revision));
                o.WriteLine($"{pick.Name}, versão {pick.Revision}, ativado.");
                return 0;
            case "--perfil-revisao" when rest.Length == 1 && int.TryParse(rest[0], NumberStyles.None, CultureInfo.InvariantCulture, out var revision) && revision > 0:
                await p.AskAsync<bool>(Op.ProfileSelect, new RevisionRequest(revision));
                o.WriteLine($"Revisão {revision} selecionada.");
                return 0;
            case "--firmware" when rest.Length == 0:
                await p.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(null)); o.WriteLine("Solicitação de devolução concluída.");
                return 0;
            case "--ventoinha" when rest.Length == 2:
                var live = await p.AskAsync<ThermalLive>(Op.ThermalLive);
                var fans = live.Controls.Where(c => Like(c.Alias ?? c.Name, rest[0]) || c.Key == rest[0]).ToArray();
                if (fans.Length != 1) return Wrong(fans.Length == 0 ? $"Não há ventoinha chamada {rest[0]}. Use --listar." : $"{rest[0]} é o nome de {fans.Length} ventoinhas. Dê um nome a cada uma na tela.");
                if (Like(rest[1], "firmware")) { await p.AskAsync<bool>(Op.ControlRelease, new ReleaseRequest(fans[0].Key)); o.WriteLine($"Solicitação de devolução de {rest[0]} concluída."); return 0; }
                if (!double.TryParse(rest[1].TrimEnd('%').Replace('.', ','), NumberStyles.Float, Time.Pt, out var pct) || pct is not (>= 0 and <= 100)) return Wrong("A velocidade vai de 0 a 100, ou use firmware.");
                await p.AskAsync<bool>(Op.ControlManual, new ManualRequest(fans[0].Key, pct)); o.WriteLine($"Solicitação de {pct:0} % aceita para {rest[0]}.");
                return 0;
            case "--listar" when rest.Length == 0:
                var h = await p.AskAsync<ThermalLive>(Op.ThermalLive); var all = await p.AskAsync<ProfileRow[]>(Op.ProfileList);
                if (h.Simulated) o.WriteLine("Placa simulada.");
                foreach (var c in h.Controls) o.WriteLine($"ventoinha\t{c.Alias ?? c.Name}\t{Say.Pct(c.DutyPct)}\t{(c.RpmNow is { } r ? $"{r:0} RPM" : "sem rotação")}\t{Say.Mode(c.Mode)}");
                foreach (var r in all.GroupBy(x => x.Profile).Select(g => g.MaxBy(x => x.Revision)!)) o.WriteLine($"perfil\t{r.Name}\tversão {r.Revision}\t{(r.Active ? "em uso" : r.ApprovedUtcMs is null ? "nunca ativado" : "pronto")}");
                return 0;
            case "--sensores" when rest.Length == 0:
                var readings = await p.AskAsync<ThermalLive>(Op.ThermalLive);
                foreach (var s in readings.Sensors)
                    o.WriteLine($"{s.Id}\t{s.Hardware}\t{s.Title}\t{(s.Value is { } value ? value.ToString("0.##", Time.Pt) + " " + Unit(s.Kind) : $"sem leitura ({s.Why})")}");
                return 0;
            case "--estado" when rest.Length == 0:
                var status = await p.AskAsync<ThermalLive>(Op.ThermalLive);
                if (status.Simulated) o.WriteLine("Placa simulada.");
                o.WriteLine(status.Control ?? "Controle disponível.");
                foreach (var s in status.Sources) o.WriteLine($"{s.Name}\t{s.Detail}");
                return 0;
            case "--atualizar" when rest.Length == 0:
                var ok = await p.AskAsync<bool>(Op.ThermalRefresh);
                o.WriteLine(ok ? "Ciclo de descoberta concluído. Consulte --estado para verificar as fontes." : "O ciclo de descoberta ainda não terminou.");
                return ok ? 0 : 3;
            case "--compatibilidade" when rest.Length == 0:
                ThermalLive? heat = null; try { heat = await p.AskAsync<ThermalLive>(Op.ThermalLive); } catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException) { }
                o.Write(Compat.Text(heat)); return 0;
            case "--versao-nova" when rest.Length == 0:
                if (!await AppUpdate.Look()) { o.WriteLine("Não deu para perguntar pela versão nova."); return 3; }
                o.WriteLine(AppUpdate.Pending() is { } v ? $"Versão {v.Version} disponível. A instalada é a {AppUpdate.Installed}." : $"A {AppUpdate.Installed} é a mais nova.");
                return 0;
            case "--instalar-versao" when rest.Length == 0:
                if (AppUpdate.Pending() is not { } fresh) return Wrong("Não há versão nova. Use --versao-nova.");
                try
                {
                    using var held = await AppUpdate.Download(fresh, _ => { });
                    using var i = SelfUpdate.Open(held);
                    // A instalação fecha tudo o que é do Lastro, inclusive este comando: ele sai antes, com a janela já aberta
                    if (await SelfUpdate.Opened(i)) { o.WriteLine($"Conferida. A janela aberta instala a {fresh.Version}."); return 0; }
                    o.WriteLine("A instalação não abriu. Nada mudou."); return 1;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or System.Net.Http.HttpRequestException or OperationCanceledException or System.ComponentModel.Win32Exception) { o.WriteLine(e.Message); return 1; }
            case "--fechar" when rest.Length == 0:
                if (!await Leave.Service(p)) { o.WriteLine("O gravador não confirmou que parou."); return 3; }
                o.WriteLine("O Lastro parou de gravar, e as ventoinhas ficaram com a placa. O ícone fecha pelo menu dele."); return 0;
            case "--ajuda" when rest.Length == 0:
                o.WriteLine("""
                    Lastro.exe --listar                          ventoinhas e perfis
                    Lastro.exe --estado                          estado das fontes e do controle
                    Lastro.exe --sensores                        leituras e disponibilidade
                    Lastro.exe --compatibilidade                 relatório sem dados pessoais, para o GitHub
                    Lastro.exe --atualizar                       solicita nova descoberta
                    Lastro.exe --perfil "Nome"                   ativa um perfil já aprovado na tela
                    Lastro.exe --perfil-revisao 7                ativa uma revisão já aprovada
                    Lastro.exe --ventoinha "Nome" 60             velocidade fixa, em %
                    Lastro.exe --ventoinha "Nome" firmware       devolve uma
                    Lastro.exe --firmware                        devolve todas
                    Lastro.exe --versao-nova                     procura versão nova do Lastro
                    Lastro.exe --instalar-versao                 baixa, confere e instala a versão nova
                    Lastro.exe --fechar                          para tudo e devolve as ventoinhas
                    Lastro.exe --abrir | --minimizar | --fechar-ui  controla a janela

                    """ + Consulta.Help);
                return 0;
            default:
                return Wrong("Comando ou argumentos inválidos. Consulte --ajuda.");
        }
    }
    private static string Unit(Lastro.Core.Thermal.SensorKind kind) => kind switch
    {
        Lastro.Core.Thermal.SensorKind.Temperature => "°C",
        Lastro.Core.Thermal.SensorKind.Rpm => "RPM",
        Lastro.Core.Thermal.SensorKind.Voltage => "V",
        _ => "%",
    };
    [DllImport("kernel32")] private static extern bool AttachConsole(int pid);
    [DllImport("kernel32")] private static extern nint GetStdHandle(int h);
}
