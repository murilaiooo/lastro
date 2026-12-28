# Otimizações do Windows

O que o Lastro muda no Windows, o que fica fora e como cada mudança volta atrás.

## Regras

1. **O estado vem do Windows.** Cada item é lido na hora. Nada conta como feito sem reler e confirmar.
2. **Tudo que muda volta.** Antes de mudar, o Lastro guarda o valor que estava lá, inclusive quando não havia nenhum. Desfazer devolve exatamente aquele valor. Se outra pessoa ou programa mudou o item depois, essa mudança fica.
3. **O botão de um clique só leva o que é seguro, reversível e não tira nada que a pessoa usa.** O resto fica no painel, um a um.
4. **O que já está certo não é tocado** e não entra na conta do que foi feito.
5. **Um pedido de administrador só**, e apenas se houver item que precise dele. Quem recusar fica com os outros itens.
6. **Sem promessa.** A tela diz o que cada item faz. Ganho de velocidade só aparece se o próprio Lastro mediu.
7. **Primeiro o interruptor do próprio Windows.** Política de empresa só quando não há outro caminho, e o texto avisa que o Windows passa a dizer que a opção é gerenciada.
8. Nenhum código de outros otimizadores. Só a documentação do Windows.

## O clique único

| Item | Por que entra | Administrador |
|---|---|---|
| Modo de Jogo ligado | O Windows dá prioridade ao jogo aberto | não |
| Gravação de jogo em segundo plano desligada | Gravar o tempo todo gasta placa de vídeo e disco | não |
| Não enviar atualizações para outros PCs | O Windows deixa de usar a sua internet para isso | sim |
| Sem sugestões no menu Iniciar | Propaganda | não |
| Sem dicas e sugestões em notificações | Propaganda | não |
| Sem sugestões dentro de Configurações | Propaganda | não |
| Sem tela de novidades depois de atualizar | Interrupção | não |
| Sem "termine de configurar o PC" | Interrupção | não |
| Sem propaganda no Explorador de Arquivos | Propaganda | não |
| Sem aplicativos sugeridos instalados sozinhos | Ocupam espaço sem pedir | não |
| Sem dicas na tela de bloqueio | Propaganda | não |
| Sem identificação para anúncios | Privacidade | não |
| Sem ofertas a partir dos dados de diagnóstico | Privacidade | não |
| Sites não leem a lista de idiomas | Privacidade | não |
| Sem pedidos de opinião | Interrupção | não |
| Só os dados de diagnóstico obrigatórios | Privacidade | sim |

## Só no painel

Mudam o jeito de usar o PC ou têm um custo. Cada um diz o que se perde.

- **Aplicativos que vêm com o Windows:** lista do que está instalado, a pessoa marca o que quer tirar. A volta é instalar de novo pela Microsoft Store, sem os dados do aplicativo.
- **Programas que abrem com o Windows:** desligar e ligar, como no Gerenciador de Tarefas.
- **Busca da internet no menu Iniciar, Widgets, Recall, histórico de atividades, fala pela internet, personalização da digitação.**
- **Aparência:** transparência, extensões de arquivo, menu Iniciar à esquerda, Visão de Tarefas.
- **Limpeza:** arquivos temporários e Lixeira, mostrando o tamanho antes.
- **Jogos:** mouse sem aceleração, jogos em janela mais rápidos, taxa de atualização variável e o atalho das teclas de aderência. Ficam também no Painel de jogos.

## O que o Lastro não faz

Antivírus, firewall, SmartScreen, Controle de Conta de Usuário, isolamento de núcleo, Windows Update, certificados, arquivo de paginação e pontos de restauração ficam como estão. Também ficam de fora: desligar serviços em lote, "limpar" o registro, mudar temporizadores do sistema e remover a Microsoft Store, o Edge ou o WebView. São mudanças que tiram proteção, quebram programas ou não têm ganho comprovado.

Barra de tarefas: em versões recentes o Windows protege alguns interruptores contra programas. O Lastro não contorna essa proteção. Para os widgets, usa a regra documentada do Windows.

## Como é provado

`tools/bancada/ajustes.ps1` abre um Windows descartável, liga todos os ajustes, lê os interruptores nas Configurações do Windows, desfaz e compara valor por valor. Também prova a remoção com um aplicativo de mentira, a escolha do que abre com o Windows e a limpeza.

## Fontes

- [Conexões do Windows com serviços da Microsoft](https://learn.microsoft.com/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services)
- [Desempenho em jogos no Windows 11](https://support.microsoft.com/topic/a255f612-2949-4373-a566-ff6f3f474613)
