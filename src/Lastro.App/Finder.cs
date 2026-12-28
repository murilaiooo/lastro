using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

using Lastro.Contracts;

namespace Lastro.App;

/// <summary>Busca do topo: a pessoa escreve o que sente ou quer ("barulho", "disco cheio") e chega à tela certa. Nada do que ela digita é guardado.</summary>
internal static class Finder
{
    /// <param name="Words">Como as pessoas chamam isto, sem acento.</param>
    internal sealed record Place(string Name, string Note, string Words, string Page, string? Tab = null, bool Deep = false);
    internal static readonly Place[] All =
    [
        new("Deixar o PC mais silencioso", "Modos das ventoinhas", "barulho ruido silencio silencioso alto ventoinha fan cooler quieto", "Ventoinhas"),
        new("Deixar o PC mais frio", "Modos das ventoinhas", "calor quente esquentando frio refrigerar gelado ventoinha fan cooler", "Ventoinhas"),
        new("Ver temperaturas", "Processador, placa de vídeo e discos", "temperatura calor quente graus celsius sensor esquentando", "Temperaturas"),
        new("Mudar as luzes", "Desenhos, cor, velocidade e brilho", "luz luzes led rgb cor colorido efeito brilho apagar argb", "Luzes"),
        new("O que está deixando o PC lento", "Programas que mais exigem", "lento travando pesado devagar programa processador cpu uso memoria ram", "Aplicativos"),
        new("Espaço nos discos", "Quanto resta e quem mais grava", "disco cheio espaco armazenamento hd ssd guardar lotado", "Armazenamento", Deep: true),
        new("Saúde dos discos", "Se algum está para falhar", "disco saude defeito hd ssd smart estragando peca", "Peças"),
        new("Peças do PC", "Modelo do processador, placa, memória e placa-mãe", "peca modelo configuracao processador placa memoria ram qual hardware bios", "Peças"),
        new("Potência da placa de vídeo", "Menos calor, com um pouco menos de desempenho", "potencia limite watts placa video gpu undervolt velocidade", "Peças"),
        new("Atualizar drivers", "Vídeo, rede, som e chipset", "driver atualizar nvidia amd video som rede bluetooth versao", "Drivers"),
        new("Programas instalados", "A versão de cada um e atualizar", "atualizar programa programas instalado instalados versao nova update winget lista", "Programas instalados"),
        new("Quem usou a internet", "Total por programa e velocidade de agora", "internet rede wifi velocidade download consumo dados lenta", "Rede"),
        new("Bloquear a internet de um programa", "Pelo Firewall do Windows", "bloquear internet firewall programa impedir", "Bloquear internet"),
        new("Regras por programa", "Energia, prioridade e núcleos ao abrir", "regra prioridade nucleo plano energia desempenho programa jogo", "Energia por programa"),
        new("Conta de luz", "Quanto o processador e a placa de vídeo gastaram", "luz energia conta custo gasto watts kwh dinheiro preco", "Energia", Deep: true),
        new("Meus jogos", "Partidas, quadros por segundo e temperaturas", "jogo fps quadros partida desempenho game", "Partidas", Deep: true),
        new("Painel de jogos", "O que falta acertar, ajustes, números por cima do jogo e controle", "jogo jogar game gamer fps hz monitor otimizar", "Painel de jogos"),
        new("Testar o controle de videogame", "Botões, alavancas, gatilhos, folga e vibração", "controle joystick gamepad xbox playstation dualsense analogico drift folga botao vibracao", "Controle de videogame"),
        new("Números por cima do jogo", "Ligar, desligar e escolher o que aparece", "overlay jogo fps numeros tela contador", "Configurações", "Números no jogo", true),
        new("Quanto tempo usei o PC", "Hora a hora", "tempo uso horas quanto usei atividade", "Atividade", Deep: true),
        new("Travamentos e avisos", "O que o Windows registrou", "travou travamento erro tela azul desligou reiniciou sozinho problema aviso", "Saúde do sistema", Deep: true),
        new("Histórico", "Resumo do período", "historico passado resumo relatorio dia semana mes", "Relatórios"),
        new("Curvas das ventoinhas", "Velocidade por temperatura, em detalhe", "curva ventoinha avancado manual velocidade fixa calibrar", "Ventoinhas", null, true),
        new("Tema claro ou escuro", "E o tamanho das letras", "tema claro escuro letra tamanho aparencia fonte pequena grande", "Configurações"),
        new("Fundo do Início", "Maré ou Aurora, e desligar o movimento", "fundo onda mare aurora animacao movimento parar inicio", "Configurações"),
        new("Números na barra de tarefas", "Temperaturas e bateria dos aparelhos sem fio, ao lado do relógio", "barra tarefas relogio bateria mouse teclado fone controle sem fio bluetooth temperatura", "Configurações", "Avisos", true),
        new("Avisos", "Quando o Lastro deve chamar você", "aviso alerta notificacao avisar", "Configurações"),
        new("Cópia de segurança", "Do histórico do Lastro", "copia backup seguranca dados historico", "Configurações", "Dados e cópias", true),
        new("Otimizar o PC", "Tirar propaganda, coleta de dados e trabalho à toa do Windows", "otimizar otimizacao rapido acelerar propaganda anuncio privacidade telemetria tweak ajuste windows debloat", "Otimizações"),
        new("Remover aplicativos do Windows", "Os que vieram junto e você não usa", "remover desinstalar bloatware aplicativo sobra lixo cortana copilot teams", "Aplicativos do Windows"),
        new("Programas que abrem com o Windows", "Desligar os que você não precisa", "inicializacao iniciar ligar abrir sozinho lento demora startup", "Abrir com o Windows"),
        new("Limpar arquivos temporários", "E esvaziar a Lixeira", "limpar limpeza temporario lixeira espaco lixo", "Abrir com o Windows"),
        new("Configuração inicial", "Os passos da primeira vez", "configuracao inicial primeira vez comecar assistente setup", SetupHome.Name_),
        new("Atualizar o Lastro", "Versão instalada e versão nova", "atualizar lastro versao sobre", "Configurações", "Sobre", true),
    ];

    internal static string Flat(string s) => new([.. s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Select(char.ToLowerInvariant)]);
    /// <summary>Cada palavra escrita precisa começar alguma palavra do lugar. As de ligação não contam. O nome vale mais que os sinônimos.</summary>
    internal static Place[] Find(string typed)
    {
        var words = Flat(typed).Split([' ', ',', '.', '?', '!'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1 && w is not ("de" or "do" or "da" or "os" or "as" or "meu" or "minha" or "pc" or "ver" or "esta" or "ta" or "muito" or "que" or "um" or "uma" or "no" or "na" or "em" or "com" or "para" or "the" or "my" or "to" or "of" or "in" or "on" or "is" or "how" or "what" or "computador" or "como" or "mais")).ToArray();
        if (words.Length == 0) return [.. All.Take(8)];
        return [.. All.Select((p, i) => (p, i, Hits: words.Count(w => Flat(Lang.Show(p.Words)).Split(' ').Any(x => x.StartsWith(w, StringComparison.Ordinal) || x.Length > 3 && w.StartsWith(x, StringComparison.Ordinal))), Name: words.Count(w => Flat(Lang.Show(p.Name)).Split(' ').Any(x => x.StartsWith(w, StringComparison.Ordinal)))))
            .Where(x => x.Hits + x.Name > 0).OrderByDescending(x => x.Hits + x.Name * .5).ThenBy(x => x.i).Take(8).Select(x => x.p)];
    }

    /// <param name="show">Falso só monta a caixa, para a conferência sem abrir nada na tela.</param>
    public static FrameworkElement Open(MainWindow w, UIElement at, string start = "", bool show = true)
    {
        var typed = new TextBox { Text = start, Width = 420, Height = 38, FontSize = 15, MaxLength = 60 }; AutomationProperties.SetName(typed, "O que você procura?");
        var list = new StackPanel { Margin = new(0, 8, 0, 0) }; var hint = Ui.Text("Escreva com as suas palavras: barulho, disco cheio, conta de luz", 12.5, ink: "Ink2", margin: new(2, 8, 0, 0));
        var box = new Border { Padding = new(14), CornerRadius = new(8), BorderThickness = new(1), Child = Ui.Stack(typed, list, hint) };
        box.SetResourceReference(Border.BackgroundProperty, "Plot"); box.SetResourceReference(Border.BorderBrushProperty, "Ctl"); box.SetResourceReference(FrameworkElement.LayoutTransformProperty, "Zoom");
        var pop = new Popup { PlacementTarget = at, Placement = PlacementMode.Bottom, VerticalOffset = 4, StaysOpen = false, AllowsTransparency = true, Child = box };
        Place[] found = []; var on = 0;
        void Go(Place p) { pop.IsOpen = false; w.Go(p.Page, p.Tab, p.Deep); }
        void Mark()
        {
            for (var i = 0; i < list.Children.Count; i++) if (list.Children[i] is Button b) b.SetResourceReference(Control.BackgroundProperty, i == on ? "Sel" : "Plot");
            AutomationProperties.SetItemStatus(typed, found.Length == 0 ? "Nada encontrado" : $"{found[on].Name}, {on + 1} de {found.Length}");
        }
        void Draw()
        {
            found = Find(typed.Text); on = 0; list.Children.Clear();
            foreach (var p in found)
            {
                var b = Ui.Button(Ui.Stack(Ui.Text(p.Name, 14.5), Ui.Text(p.Note, 12.5, ink: "Ink2")), () => Go(p), $"{p.Name}. {p.Note}", "Bare"); (b.Height, b.Padding, b.HorizontalContentAlignment, b.Focusable, b.ToolTip) = (48, new(10, 0, 10, 0), HorizontalAlignment.Left, false, null); list.Children.Add(b);
            }
            if (found.Length == 0) list.Children.Add(Ui.Text("Nada com esse nome. Tente uma palavra só, como calor ou internet.", 13.5, ink: "Ink2", margin: new(2, 8, 0, 8)));
            Mark();
        }
        typed.TextChanged += (_, _) => Draw();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { pop.IsOpen = false; at.Focus(); }
            else if (e.Key == Key.Enter) { if (found.Length > 0) Go(found[on]); }
            else if (e.Key is Key.Down or Key.Up && found.Length > 0) { on = (on + (e.Key == Key.Down ? 1 : found.Length - 1)) % found.Length; Mark(); }
            else return;
            e.Handled = true;
        };
        pop.PopupAnimation = Moving.On ? PopupAnimation.Fade : PopupAnimation.None;
        pop.Opened += (_, _) => { typed.Focus(); typed.SelectAll(); }; Draw();
        if (show) pop.IsOpen = true; else { pop.Child = null; box.Measure(new(900, 900)); box.Arrange(new(box.DesiredSize)); box.UpdateLayout(); }
        return box;
    }
}
