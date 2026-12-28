namespace Lastro.Core.Machine;

public enum Hive { User, Machine }

/// <summary>Um valor do registro que o ajuste muda.</summary>
/// <param name="On">O valor com o ajuste ligado.</param>
/// <param name="Usual">O que o Windows faz quando o valor não existe.</param>
/// <param name="Also">Outros valores que já têm o mesmo efeito, ou um mais forte. Ficam como estão.</param>
/// <param name="Part">O nome dentro do texto, quando o valor guarda vários ajustes juntos.</param>
/// <param name="Text">Guardado como texto. Os outros são números.</param>
/// <param name="Off">O valor com o ajuste desligado, quando o jeito normal do Windows já é ligado.</param>
public sealed record TweakValue(Hive Hive, string Key, string Name, string On, string Usual, string[]? Also = null, bool Text = false, string? Part = null, string? Off = null)
{
    /// <summary>As chaves de política só aceitam o administrador, mesmo na parte da pessoa.</summary>
    public bool Policy => Key.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase);
    public bool Admin => Hive == Hive.Machine || Policy;
    public bool Good(string? now) => (now ?? Usual) is var v && (v == On || Also?.Contains(v) == true);
}

/// <param name="Text">O que acontece com o ajuste ligado.</param>
/// <param name="Off">O que acontece com ele desligado.</param>
/// <param name="Cost">O que a pessoa perde. Nulo quando não perde nada.</param>
/// <param name="Easy">Entra no botão de um clique: seguro, reversível e não tira nada que a pessoa usa.</param>
/// <param name="Later">Só vale depois de entrar de novo no Windows.</param>
public sealed record Tweak(string Id, string Group, string Name, string Text, string Off, TweakValue[] Values, bool Easy = true, string? Cost = null, bool Later = false)
{
    public bool Admin => Values.Any(v => v.Admin);
    /// <summary>Como o Windows vem de fábrica.</summary>
    public bool Usual => Values.All(v => v.Good(null));
}

/// <summary>O que havia antes de o Lastro mudar. Nulo em <paramref name="Was"/> é "não existia".</summary>
public sealed record TweakPast(DateTime At, string?[] Was);
/// <param name="To">Nulo apaga o valor.</param>
public sealed record TweakWrite(TweakValue Value, string? To);

/// <summary>Os ajustes do Windows que o Lastro conhece, e as contas de ligar e desfazer. Não toca no Windows: quem lê e grava é a tela.</summary>
public static class Tweaks
{
    public const string Games = "Jogos", Quiet = "Propaganda e interrupções", Private = "Privacidade", Look = "Do seu jeito";
    public static readonly string[] Groups = [Games, Quiet, Private, Look];
    private const string Now = @"SOFTWARE\Microsoft\Windows\CurrentVersion\", Explorer = Now + @"Explorer\Advanced", Offers = Now + "ContentDeliveryManager", Policies = @"SOFTWARE\Policies\Microsoft\";
    private static TweakValue U(string key, string name, string on, string usual, string[]? also = null, bool text = false, string? off = null) => new(Hive.User, key, name, on, usual, also, text, Off: off);
    private static TweakValue M(string key, string name, string on, string usual, string[]? also = null) => new(Hive.Machine, key, name, on, usual, also);
    private static TweakValue Offer(string name) => U(Offers, name, "0", "1");

    public static readonly Tweak[] All =
    [
        new("modo-jogo", Games, "Prioridade para o jogo", "O PC dá mais atenção ao jogo aberto", "O jogo divide a força do PC com o resto", [U(@"SOFTWARE\Microsoft\GameBar", "AutoGameModeEnabled", "1", "1", off: "0")]),
        new("gravacao", Games, "Bloquear a gravação automática dos jogos", "O Windows não grava suas partidas sozinho, e sobra mais força para o jogo", "O Windows pode gravar suas partidas o tempo todo", [U(Now + "GameDVR", "HistoricalCaptureEnabled", "0", "0", off: "1")]),
        new("ponteiro", Games, "Mira mais firme no mouse", "A seta anda sempre o mesmo tanto que a sua mão", "A seta corre mais quando você mexe rápido", [U(@"Control Panel\Mouse", "MouseSpeed", "0", "1", text: true), U(@"Control Panel\Mouse", "MouseThreshold1", "0", "6", text: true), U(@"Control Panel\Mouse", "MouseThreshold2", "0", "10", text: true)], false, "No começo o mouse parece diferente"),
        new("em-janela", Games, "Jogos em janela mais rápidos", "Jogos antigos que não ocupam a tela toda respondem melhor", "Esses jogos funcionam do jeito antigo", [new(Hive.User, @"SOFTWARE\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "1", "0", null, true, "SwapEffectUpgradeEnable")], false, "Se a imagem de um jogo ficar estranha, desligue"),
        new("taxa-variavel", Games, "Imagem do jogo sem cortes", "O monitor acompanha a velocidade do jogo, se ele aceitar", "O monitor segue a velocidade dele", [new(Hive.User, @"SOFTWARE\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "1", "0", null, true, "VRROptimizeEnable")], false, "Em alguns monitores o brilho pode oscilar"),
        new("aderencia", Games, "Bloquear a janela do Shift", "Apertar Shift várias vezes não abre nada no meio do jogo", "Apertar Shift 5 vezes abre uma janela do Windows", [U(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510", text: true)], false, "Se você usa as teclas de aderência, deixe desligado", true),

        new("iniciar", Quiet, "Tirar a propaganda do menu Iniciar", "O menu Iniciar não sugere dicas nem aplicativos", "O menu Iniciar sugere dicas e aplicativos", [U(Explorer, "Start_IrisRecommendations", "0", "1")]),
        new("dicas", Quiet, "Bloquear avisos de dicas e ofertas", "O Windows não manda sugestões nas notificações", "O Windows manda sugestões nas notificações", [Offer("SubscribedContent-338389Enabled"), Offer("SoftLandingEnabled")]),
        new("em-configuracoes", Quiet, "Tirar a propaganda das Configurações do Windows", "As ofertas somem dali", "O Windows mostra ofertas ali dentro", [Offer("SubscribedContent-338393Enabled"), Offer("SubscribedContent-353694Enabled"), Offer("SubscribedContent-353696Enabled")]),
        new("novidades", Quiet, "Pular a tela de novidades", "Depois de uma atualização, o Windows abre direto", "Depois de uma atualização, aparece uma tela de novidades", [Offer("SubscribedContent-310093Enabled")]),
        new("termine", Quiet, "Pular o pedido para terminar de configurar o PC", "Aquela tela azul ao ligar o PC não aparece mais", "De vez em quando uma tela azul aparece ao ligar o PC", [U(Now + "UserProfileEngagement", "ScoobeSystemSettingEnabled", "0", "1")]),
        new("explorador", Quiet, "Tirar a propaganda das pastas", "As janelas de arquivos não mostram ofertas", "As janelas de arquivos podem mostrar ofertas", [U(Explorer, "ShowSyncProviderNotifications", "0", "1")]),
        new("sozinhos", Quiet, "Impedir instalações sem você pedir", "O Windows não instala jogos e aplicativos por conta própria", "O Windows pode instalar jogos e aplicativos por conta própria", [Offer("SilentInstalledAppsEnabled")]),
        new("bloqueio", Quiet, "Deixar só a foto na tela de bloqueio", "Nada escrito por cima da foto", "O Windows escreve dicas por cima da foto", [Offer("RotatingLockScreenOverlayEnabled"), Offer("SubscribedContent-338387Enabled")]),
        new("opiniao", Quiet, "Bloquear perguntas sobre o que você achou", "O Windows não pede a sua opinião", "O Windows pede a sua opinião de vez em quando", [U(@"SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", "0", "1")]),
        new("envio", Quiet, "Usar a sua internet só para você", "O Windows não manda atualizações a outros PCs. As suas continuam chegando", "O Windows usa a sua internet para mandar atualizações a outros PCs", [M(Policies + @"Windows\DeliveryOptimization", "DODownloadMode", "0", "1", ["99", "100"])]),
        new("busca", Quiet, "Buscar no Iniciar só o que está no seu PC", "Mostra seus programas e arquivos, sem resultados da internet", "A busca também traz resultados da internet", [U(Policies + @"Windows\Explorer", "DisableSearchBoxSuggestions", "1", "0")], false, "A busca do Iniciar não responde mais com a internet", true),
        new("widgets", Quiet, "Tirar as notícias da barra de tarefas", "O painel de notícias e clima some", "O painel de notícias e clima aparece ali", [M(Policies + "Dsh", "AllowNewsAndInterests", "0", "1")], false, "O clima também deixa de aparecer ali", true),

        new("anuncios", Private, "Impedir anúncios de seguir você", "Os aplicativos não recebem o código que identifica você", "Os aplicativos usam um código que identifica você", [U(Now + "AdvertisingInfo", "Enabled", "0", "1")]),
        new("ofertas", Private, "Proteger seus dados das ofertas", "A Microsoft não usa o jeito como você usa o PC para oferecer produtos", "A Microsoft pode usar o jeito como você usa o PC para oferecer produtos", [U(Now + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", "0", "1", ["2"])]),
        new("idiomas", Private, "Esconder os seus idiomas dos sites", "É uma pista a menos para reconhecer você na internet", "Os sites veem os idiomas que você usa", [U(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", "1", "0")]),
        new("diagnostico", Private, "Mandar só o mínimo para a Microsoft", "O Windows envia só os dados obrigatórios sobre o seu PC", "O Windows pode enviar mais dados sobre o seu PC", [M(Policies + @"Windows\DataCollection", "AllowTelemetry", "1", "3", ["0"])]),
        new("atividades", Private, "Bloquear a lista do que você abriu", "O Windows não anota nem envia o que você fez no PC", "O Windows pode anotar e enviar o que você fez no PC", [M(Policies + @"Windows\System", "EnableActivityFeed", "0", "1"), M(Policies + @"Windows\System", "PublishUserActivities", "0", "1"), M(Policies + @"Windows\System", "UploadUserActivities", "0", "1")], false, "Não dá para continuar em outro aparelho o que começou neste"),
        new("fala", Private, "Impedir a sua voz de ir para a internet", "O Windows não manda o que você fala para a Microsoft", "O Windows manda a sua voz para a Microsoft quando você dita um texto", [U(@"SOFTWARE\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", "0", "0", off: "1")], false, "O ditado do Windows para de funcionar"),
        new("digitacao", Private, "Impedir o Windows de aprender o que você digita", "O Windows não guarda as palavras que você escreve", "O Windows guarda palavras para dar sugestões melhores", [U(@"SOFTWARE\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", "1", "0"), U(@"SOFTWARE\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", "1", "0"), U(@"SOFTWARE\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", "0", "1"), U(@"SOFTWARE\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", "0", "1")], false, "As sugestões de palavras ficam piores"),
        new("recall", Private, "Bloquear fotos automáticas da sua tela", "O Recall fica desligado. Ele só existe em alguns PCs", "O Recall pode funcionar nos PCs que têm", [M(Policies + @"Windows\WindowsAI", "DisableAIDataAnalysis", "1", "0")], false, "As fotos que ele já guardou são apagadas e não voltam", true),

        new("extensoes", Look, "Mostrar o tipo de cada arquivo", "O nome mostra o final, como .pdf e .exe. Ajuda a reconhecer um arquivo falso", "O final do nome fica escondido", [U(Explorer, "HideFileExt", "0", "1")], false),
        new("este-pc", Look, "Abrir as pastas nos discos do PC", "A janela de arquivos começa pelos discos", "A janela de arquivos começa pelos arquivos recentes", [U(Explorer, "LaunchTo", "1", "2")], false),
        new("esquerda", Look, "Menu Iniciar à esquerda", "O menu fica no canto, como era antes do Windows 11", "O menu fica no meio da barra de tarefas", [U(Explorer, "TaskbarAl", "0", "1")], false),
        new("visao", Look, "Esconder o botão Visão de Tarefas", "O botão some. O atalho Windows + Tab continua funcionando", "O botão aparece na barra de tarefas", [U(Explorer, "ShowTaskViewButton", "0", "1")], false),
        new("encerrar", Look, "Fechar programa travado pela barra de tarefas", "A opção aparece ao clicar com o botão direito no programa", "A opção não aparece ali", [U(Explorer + @"\TaskbarDeveloperSettings", "TaskbarEndTask", "1", "0")], false),
        new("transparencia", Look, "Tirar a transparência das janelas", "As janelas ficam lisas. Pode ajudar PCs mais simples", "As janelas deixam ver um pouco do fundo", [U(Now + @"Themes\Personalize", "EnableTransparency", "0", "1")], false),
    ];
    public static Tweak? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    public static bool On(Tweak t, Func<TweakValue, string?> read) => t.Values.All(v => v.Good(read(v)));
    /// <summary>O que o botão de um clique ainda tem para fazer. O que já está certo fica de fora.</summary>
    public static Tweak[] Left(Func<TweakValue, string?> read) => [.. All.Where(t => t.Easy && !On(t, read))];

    /// <summary>O que gravar para ligar. O valor que já serve não é regravado.</summary>
    public static TweakWrite[] TurnOn(Tweak t, Func<TweakValue, string?> read) => [.. t.Values.Where(v => !v.Good(read(v))).Select(v => new TweakWrite(v, v.On))];
    public static TweakPast Remember(Tweak t, Func<TweakValue, string?> read, DateTime at) => new(at, [.. t.Values.Select(read)]);

    /// <summary>
    /// O que gravar para desligar. Com a lembrança, volta exatamente ao que era, e só no que ainda está como o Lastro deixou.
    /// Sem ela, ou quando o de antes já era o ajuste ligado, vale o jeito normal do Windows.
    /// </summary>
    public static TweakWrite[] TurnOff(Tweak t, TweakPast? past, Func<TweakValue, string?> read)
    {
        var kept = past is { } p && p.Was.Length == t.Values.Length && !Was(t, p) ? p.Was : null;
        var l = new List<TweakWrite>();
        for (var i = 0; i < t.Values.Length; i++)
        {
            var v = t.Values[i]; var now = read(v);
            if (!v.Good(now)) continue; // alguém já mudou este depois
            var to = kept is not null ? kept[i] : v.Policy ? null : v.Off ?? v.Usual;
            if (to != now) l.Add(new(v, to));
        }
        return [.. l];
    }

    /// <summary>Se o ajuste já estava ligado quando o Lastro guardou a lembrança.</summary>
    public static bool Was(Tweak t, TweakPast p) => p.Was.Length == t.Values.Length && t.Values.Select((v, i) => v.Good(p.Was[i])).All(x => x);
    /// <summary>O que gravar para religar o que o Lastro desligou: o valor exato de antes.</summary>
    public static TweakWrite[] TurnBack(Tweak t, TweakPast past, Func<TweakValue, string?> read) =>
        [.. t.Values.Select((v, i) => new TweakWrite(v, past.Was[i])).Where(w => !w.Value.Good(read(w.Value)))];

    // O pedido que vai para a parte com administrador: só nomes desta lista e números. Nenhuma chave nem texto livre passa por aqui
    public static string Ask(IEnumerable<(Tweak T, TweakWrite[] W)> work) => string.Join(' ', work.SelectMany(x => x.W.Select(w => $"{x.T.Id}:{Array.IndexOf(x.T.Values, w.Value)}:{w.To ?? "x"}")));
    /// <returns>Nulo se qualquer parte do pedido não for conhecida. Nada é feito pela metade.</returns>
    public static TweakWrite[]? Hear(IEnumerable<string> words)
    {
        var l = new List<TweakWrite>();
        foreach (var s in words)
        {
            if (s.Split(':') is not [var id, var at, var to] || Find(id) is not { } t || !int.TryParse(at, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i) || i >= t.Values.Length || !t.Values[i].Admin) return null;
            if (to != "x" && (to.Length is 0 or > 9 || !to.All(char.IsAsciiDigit))) return null;
            l.Add(new(t.Values[i], to == "x" ? null : to));
        }
        return l.Count == 0 ? null : [.. l];
    }
}
