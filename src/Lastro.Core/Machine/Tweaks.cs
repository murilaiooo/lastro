namespace Lastro.Core.Machine;

public enum Hive { User, Machine }

/// <summary>Um valor do registro que o ajuste muda.</summary>
/// <param name="On">O valor com o ajuste ligado.</param>
/// <param name="Usual">O que o Windows faz quando o valor não existe.</param>
/// <param name="Also">Outros valores que já têm o mesmo efeito, ou um mais forte. Ficam como estão.</param>
/// <param name="Part">O nome dentro do texto, quando o valor guarda vários ajustes juntos.</param>
/// <param name="Text">Guardado como texto. Os outros são números.</param>
public sealed record TweakValue(Hive Hive, string Key, string Name, string On, string Usual, string[]? Also = null, bool Text = false, string? Part = null)
{
    /// <summary>As chaves de política só aceitam o administrador, mesmo na parte da pessoa.</summary>
    public bool Policy => Key.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase);
    public bool Admin => Hive == Hive.Machine || Policy;
    public bool Good(string? now) => (now ?? Usual) is var v && (v == On || Also?.Contains(v) == true);
}

/// <param name="Cost">O que a pessoa perde. Nulo quando não perde nada.</param>
/// <param name="Easy">Entra no botão de um clique: seguro, reversível e não tira nada que a pessoa usa.</param>
/// <param name="Later">Só vale depois de entrar de novo no Windows.</param>
public sealed record Tweak(string Id, string Group, string Name, string Text, TweakValue[] Values, bool Easy = true, string? Cost = null, bool Later = false)
{
    public bool Admin => Values.Any(v => v.Admin);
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
    private static TweakValue U(string key, string name, string on, string usual, string[]? also = null, bool text = false) => new(Hive.User, key, name, on, usual, also, text);
    private static TweakValue M(string key, string name, string on, string usual, string[]? also = null) => new(Hive.Machine, key, name, on, usual, also);
    private static TweakValue Offer(string name) => U(Offers, name, "0", "1");

    public static readonly Tweak[] All =
    [
        new("modo-jogo", Games, "Modo de Jogo", "O Windows dá prioridade ao jogo que está aberto", [U(@"SOFTWARE\Microsoft\GameBar", "AutoGameModeEnabled", "1", "1")]),
        new("gravacao", Games, "Não gravar jogos em segundo plano", "Gravar o tempo todo ocupa a placa de vídeo e o disco", [U(Now + "GameDVR", "HistoricalCaptureEnabled", "0", "0")]),
        new("ponteiro", Games, "Mouse sem aceleração", "O ponteiro anda sempre a mesma distância que a sua mão", [U(@"Control Panel\Mouse", "MouseSpeed", "0", "1", text: true), U(@"Control Panel\Mouse", "MouseThreshold1", "0", "6", text: true), U(@"Control Panel\Mouse", "MouseThreshold2", "0", "10", text: true)], false, "O mouse muda de jeito, e pode levar uns dias para acostumar"),
        new("em-janela", Games, "Jogos em janela mais rápidos", "Jogos antigos em janela ou sem borda respondem mais rápido", [new(Hive.User, @"SOFTWARE\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "1", "0", null, true, "SwapEffectUpgradeEnable")], false, "Se um jogo antigo piscar ou ficar com a imagem estranha, desligue"),
        new("taxa-variavel", Games, "Taxa de atualização variável", "O monitor acompanha os quadros do jogo. Só vale em monitor que aceita", [new(Hive.User, @"SOFTWARE\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "1", "0", null, true, "VRROptimizeEnable")], false, "Em alguns monitores o brilho pode oscilar"),
        new("aderencia", Games, "Shift cinco vezes não abre nada", "Desliga o atalho das teclas de aderência, que tira você do jogo", [U(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510", text: true)], false, "Quem usa as teclas de aderência perde o atalho para ligar", true),

        new("iniciar", Quiet, "Sem sugestões no menu Iniciar", "Tira dicas, atalhos e propaganda de aplicativos", [U(Explorer, "Start_IrisRecommendations", "0", "1")]),
        new("dicas", Quiet, "Sem dicas e sugestões em notificações", "O Windows para de avisar sobre recursos e ofertas", [Offer("SubscribedContent-338389Enabled"), Offer("SoftLandingEnabled")]),
        new("em-configuracoes", Quiet, "Sem sugestões em Configurações", "Tira ofertas de dentro das Configurações do Windows", [Offer("SubscribedContent-338393Enabled"), Offer("SubscribedContent-353694Enabled"), Offer("SubscribedContent-353696Enabled")]),
        new("novidades", Quiet, "Sem tela de novidades depois de atualizar", "O Windows abre direto na área de trabalho", [Offer("SubscribedContent-310093Enabled")]),
        new("termine", Quiet, "Sem o aviso para terminar de configurar o PC", "Aquela tela azul que volta de tempos em tempos", [U(Now + "UserProfileEngagement", "ScoobeSystemSettingEnabled", "0", "1")]),
        new("explorador", Quiet, "Sem propaganda no Explorador de Arquivos", "Tira avisos de armazenamento na nuvem", [U(Explorer, "ShowSyncProviderNotifications", "0", "1")]),
        new("sozinhos", Quiet, "Sem aplicativos sugeridos instalados sozinhos", "O Windows não baixa jogos e programas que você não pediu", [Offer("SilentInstalledAppsEnabled")]),
        new("bloqueio", Quiet, "Sem dicas na tela de bloqueio", "A foto continua, sem os textos por cima", [Offer("RotatingLockScreenOverlayEnabled"), Offer("SubscribedContent-338387Enabled")]),
        new("opiniao", Quiet, "Sem pedidos de opinião", "O Windows para de perguntar o que você achou", [U(@"SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", "0", "1")]),
        new("envio", Quiet, "Não enviar atualizações para outros PCs", "O Windows deixa de usar a sua internet para isso. As suas atualizações continuam chegando", [M(Policies + @"Windows\DeliveryOptimization", "DODownloadMode", "0", "1", ["99", "100"])]),
        new("busca", Quiet, "Só o seu PC na busca do Iniciar", "A busca mostra programas e arquivos, sem resultados da internet", [U(Policies + @"Windows\Explorer", "DisableSearchBoxSuggestions", "1", "0")], false, "A busca do Iniciar deixa de responder com a internet", true),
        new("widgets", Quiet, "Sem o painel de widgets", "Tira notícias e clima da barra de tarefas", [M(Policies + "Dsh", "AllowNewsAndInterests", "0", "1")], false, "O painel de notícias e clima deixa de abrir", true),

        new("anuncios", Private, "Sem identificação para anúncios", "Os aplicativos não juntam o que você faz para mostrar anúncios", [U(Now + "AdvertisingInfo", "Enabled", "0", "1")]),
        new("ofertas", Private, "Sem ofertas a partir dos dados de diagnóstico", "A Microsoft não usa esses dados para sugerir produtos", [U(Now + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", "0", "1", ["2"])]),
        new("idiomas", Private, "Sites não leem a sua lista de idiomas", "É mais um dado que serve para reconhecer você", [U(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", "1", "0")]),
        new("diagnostico", Private, "Só os dados de diagnóstico obrigatórios", "O Windows envia à Microsoft o mínimo que esta edição permite", [M(Policies + @"Windows\DataCollection", "AllowTelemetry", "1", "3", ["0"])]),
        new("atividades", Private, "Sem histórico de atividades", "O Windows não guarda nem envia o que você abriu", [M(Policies + @"Windows\System", "EnableActivityFeed", "0", "1"), M(Policies + @"Windows\System", "PublishUserActivities", "0", "1"), M(Policies + @"Windows\System", "UploadUserActivities", "0", "1")], false, "Não dá para continuar em outro aparelho o que abriu neste"),
        new("fala", Private, "Sem reconhecimento de fala pela internet", "A sua voz não vai para os serviços da Microsoft", [U(@"SOFTWARE\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", "0", "0")], false, "O ditado do Windows para de funcionar"),
        new("digitacao", Private, "Sem aprender com o que você digita", "O Windows não guarda palavras e escrita para as sugestões", [U(@"SOFTWARE\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", "1", "0"), U(@"SOFTWARE\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", "1", "0"), U(@"SOFTWARE\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", "0", "1"), U(@"SOFTWARE\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", "0", "1")], false, "As sugestões de palavras ficam piores"),
        new("recall", Private, "Sem o Recall", "O Windows não guarda fotos da sua tela. Só alguns PCs têm esse recurso", [M(Policies + @"Windows\WindowsAI", "DisableAIDataAnalysis", "1", "0")], false, "O Windows apaga o que o Recall já guardou, e isso não volta", true),

        new("extensoes", Look, "Mostrar o final do nome dos arquivos", "Como .pdf e .exe. Ajuda a reconhecer um arquivo falso", [U(Explorer, "HideFileExt", "0", "1")], false),
        new("este-pc", Look, "Explorador abre em Este Computador", "Em vez da tela de início com arquivos recentes", [U(Explorer, "LaunchTo", "1", "2")], false),
        new("esquerda", Look, "Menu Iniciar à esquerda", "Como era antes do Windows 11", [U(Explorer, "TaskbarAl", "0", "1")], false),
        new("visao", Look, "Sem o botão Visão de Tarefas", "O atalho Windows + Tab continua funcionando", [U(Explorer, "ShowTaskViewButton", "0", "1")], false),
        new("encerrar", Look, "Encerrar programa pela barra de tarefas", "Clique com o botão direito num programa travado", [U(Explorer + @"\TaskbarDeveloperSettings", "TaskbarEndTask", "1", "0")], false),
        new("transparencia", Look, "Sem transparência", "Alivia um pouco a placa de vídeo em PCs mais simples", [U(Now + @"Themes\Personalize", "EnableTransparency", "0", "1")], false),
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
        var kept = past is { } p && p.Was.Length == t.Values.Length && !t.Values.Select((v, i) => v.Good(p.Was[i])).All(x => x) ? p.Was : null;
        var l = new List<TweakWrite>();
        for (var i = 0; i < t.Values.Length; i++)
        {
            var v = t.Values[i]; var now = read(v);
            if (!v.Good(now)) continue; // alguém já mudou este depois
            var to = kept is not null ? kept[i] : v.Policy ? null : v.Usual;
            if (to != now) l.Add(new(v, to));
        }
        return [.. l];
    }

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
