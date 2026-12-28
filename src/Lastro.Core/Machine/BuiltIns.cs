namespace Lastro.Core.Machine;

/// <param name="Package">Nome do pacote, sem versão nem autor.</param>
/// <param name="Cost">Aviso próprio deste aplicativo. Nulo quando não há.</param>
public sealed record BuiltIn(string Package, string Name, string Text, string? Cost = null);

/// <summary>
/// Os aplicativos que vêm com o Windows e podem sair sem quebrar nada. Só o que está aqui pode ser removido.
/// Loja, segurança, fotos, calculadora, bloco de notas, codecs, barra de jogos e partes do sistema ficam de fora de propósito.
/// </summary>
public static class BuiltIns
{
    public static readonly BuiltIn[] All =
    [
        new("Clipchamp.Clipchamp", "Clipchamp", "Editor de vídeo"),
        new("Microsoft.549981C3F5F10", "Cortana", "Assistente antiga, já desativada pela Microsoft"),
        new("Microsoft.BingNews", "Notícias", "Notícias da internet"),
        new("Microsoft.BingWeather", "Clima", "Previsão do tempo"),
        new("Microsoft.Copilot", "Copilot", "Assistente de inteligência artificial"),
        new("Microsoft.Getstarted", "Dicas", "Apresentação do Windows"),
        new("Microsoft.GetHelp", "Obter Ajuda", "Ajuda da Microsoft", "Os solucionadores de problemas do Windows precisam dele"),
        new("Microsoft.Microsoft3DViewer", "Visualizador 3D", "Abre modelos em 3D"),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365", "Atalho para o Office. Não remove o Word nem o Excel"),
        new("Microsoft.MicrosoftSolitaireCollection", "Paciência", "Jogos de cartas, com anúncios"),
        new("Microsoft.MicrosoftStickyNotes", "Notas Autoadesivas", "Recados na área de trabalho", "Os recados que não estão na sua conta da Microsoft se perdem"),
        new("Microsoft.MixedReality.Portal", "Portal de Realidade Misturada", "Para óculos de realidade virtual antigos"),
        new("Microsoft.OutlookForWindows", "Outlook", "Email e calendário", "Se você lê email por ele, fica sem o programa"),
        new("Microsoft.People", "Pessoas", "Contatos"),
        new("Microsoft.PowerAutomateDesktop", "Power Automate", "Automatiza tarefas repetidas"),
        new("Microsoft.SkypeApp", "Skype", "Encerrado pela Microsoft"),
        new("Microsoft.Todos", "Microsoft To Do", "Lista de tarefas"),
        new("Microsoft.Windows.DevHome", "Dev Home", "Painel para programadores"),
        new("Microsoft.WindowsAlarms", "Relógio", "Alarme e cronômetro", "Os seus alarmes param de tocar"),
        new("Microsoft.WindowsCamera", "Câmera", "Tira fotos com a webcam. A webcam continua funcionando nos outros programas"),
        new("microsoft.windowscommunicationsapps", "Email e Calendário", "Encerrado pela Microsoft"),
        new("Microsoft.WindowsFeedbackHub", "Hub de Comentários", "Envia opiniões à Microsoft"),
        new("Microsoft.WindowsMaps", "Mapas", "Mapas da Microsoft"),
        new("Microsoft.WindowsSoundRecorder", "Gravador de Som", "Grava pelo microfone", "Guarde antes as gravações que quiser manter"),
        new("Microsoft.YourPhone", "Vincular ao Celular", "Mensagens e fotos do celular no PC"),
        new("Microsoft.ZuneMusic", "Media Player", "Toca música e vídeo", "Tenha outro programa para abrir músicas e vídeos"),
        new("Microsoft.ZuneVideo", "Filmes e TV", "Toca vídeo", "Tenha outro programa para abrir vídeos"),
        new("Microsoft.GamingApp", "Xbox", "Loja de jogos e Game Pass", "Quem joga pelo Game Pass precisa dele"),
        new("MicrosoftCorporationII.MicrosoftFamily", "Microsoft Family", "Controle dos pais", "O controle dos pais para de funcionar neste PC"),
        new("MicrosoftCorporationII.QuickAssist", "Assistência Rápida", "Outra pessoa vê a sua tela para ajudar"),
        new("MSTeams", "Microsoft Teams", "Reuniões e conversas", "Quem usa no trabalho ou na escola fica sem o programa"),
    ];

    /// <summary>"Nome_versão_arquitetura_recurso_autor" vira a família "Nome_autor", que é como a Microsoft Store conhece o aplicativo.</summary>
    public static (string Name, string Family)? Split(string full)
    {
        var p = full.Split('_');
        return p.Length == 5 && p[0].Length > 0 && p[4].Length == 13 && p[4].All(char.IsAsciiLetterOrDigit) ? (p[0], p[0] + "_" + p[4]) : null;
    }
    public static BuiltIn? Find(string package) => All.FirstOrDefault(b => b.Package.Equals(package, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Programas que abrem com o Windows. O Gerenciador de Tarefas guarda a escolha em 12 bytes: o primeiro ímpar é desligado, e os oito últimos dizem quando.</summary>
public static class StartupMark
{
    public static bool On(byte[]? b) => b is not { Length: > 0 } || (b[0] & 1) == 0;
    public static byte[] Make(bool on, DateTime utc) { var b = new byte[12]; b[0] = (byte)(on ? 2 : 3); if (!on) BitConverter.TryWriteBytes(b.AsSpan(4), utc.ToFileTimeUtc()); return b; }
}
