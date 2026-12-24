# Telas e interações

Fonte de verdade sobre estrutura e comportamento. Aparência em [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md). Regras de cálculo em [ANALYTICS_ENGINE.md](ANALYTICS_ENGINE.md).

## Estrutura

Quatro destinos em texto na barra de título, sem barra lateral: **Registro**, **Sessões**, **Máquina**, **Resumo**. Configurações fica no menu `···`. O intervalo e o aplicativo selecionados acompanham a pessoa entre destinos.

Três níveis, sempre na mesma ordem: a trilha responde em um olhar, a tabela embaixo explica, o inspetor à direita detalha o que está selecionado. Nada abre janela nova.

| O que o Codex tinha como página | Onde está agora |
| --- | --- |
| Visão geral | Registro aberto em hoje |
| Rede, Energia, Atividade | Trilhas do Registro. Duplo clique no nome da trilha a expande |
| Aplicativos | Tabela do Registro. Enter abre o detalhe no inspetor |
| Hardware, Armazenamento | Máquina |
| Saúde | Eventos na régua, e Falhas recorrentes em Máquina |
| Relatórios | Resumo, e Exportar em qualquer intervalo |

## Registro

Pranchas: [01](wireframes/01-registro-claro.png), [02 escuro](wireframes/02-registro-escuro.png), [03 seleção](wireframes/03-selecao-claro.png), [04 incidente](wireframes/04-incidente-claro.png), [10 em 1280](wireframes/10-registro-1280.png), [11 primeira abertura](wireframes/11-primeira-abertura.png).

- **Visão geral**: o período maior que contém o atual. A janela azul é o que está embaixo, e pode ser arrastada.
- **Trilhas**: Eventos, Uso, Energia, Rede, Temperatura. O cabeçalho mostra o total do intervalo e, com cursor, o valor na hora dele. O da Energia troca a medida: CPU + GPU, CPU, GPU, Tomada. Um número que já está no cabeçalho **não se repete** no inspetor. Trilha sem fonte não aparece.
- **Abas da tabela**: Aplicativos, Eventos, Mudanças, Valores. Valores é a tabela equivalente ao gráfico, para leitor de tela e cópia.
- **Inspetor sem seleção**: hoje. Um número principal (potência agora), o que precisa de resposta, tempo ligado, ligado sem ninguém, custo e a comparação com um dia comum.
- **Inspetor com seleção**: médias, energia por hora contra o comum, custo, Salvar como sessão, Comparar.

**Incidente** é um estado do Registro, não uma página. Abre em 1 s por pixel, com o evento em dois terços da largura, para mostrar mais do antes. A tabela vira "Antes do evento": médias de 30 s, 2 min e 10 min, o normal em 10 min, a diferença e a posição entre os trechos de referência. O inspetor faz a pergunta "O que você viu?", uma vez. Responder fecha a pergunta. "Não sei" também fecha.

## Sessões

Prancha: [05](wireframes/05-sessoes-escuro.png). Abas por tipo, régua que começa em zero, trilhas sobrepostas, lista de sessões e diferenças. `A` e `B` marcam as duas escolhidas, e o padrão é a última e a equivalente anterior. O inspetor começa pela conclusão em uma frase, ou por "Ainda sem conclusão" com o que falta, e lista cada condição de equivalência com o valor. Sem equivalência, o título é "Sessões não equivalentes" e diz o motivo.

## Máquina

Prancha: [06](wireframes/06-maquina-claro.png). Componentes à esquerda, com um valor cada. No centro, a régua em 2 h por pixel, mudanças como marcos e as tendências do componente. Embaixo, Falhas recorrentes, Mudanças, Vida útil e espaço (com "dias até encher" quando a tendência for clara), Sensores. No inspetor, leitura atual, Gerar dossiê e Anotar. "Desde quando estava bom" é uma data arrastável na régua que filtra Mudanças.

Antes de 60 dias, o gráfico de tendência mostra os pontos sem faixa e diz quantos trechos faltam.

## Resumo

Prancha: [07](wireframes/07-resumo-claro.png). Uma página por semana, com a régua de 7 dias no topo. Ordem fixa: veredito, ocorrências e energia **na régua**, depois as listas de ocorrências, mudanças, aplicativos, rede e até 3 observações. O inspetor traz energia, tempo e o que faltou. Seção vazia some, menos Ocorrências, que diz "Nenhuma". Os botões ‹ › e PgUp PgDn trocam a semana. Ctrl+P imprime. Nenhum número do Resumo fica sem link para o intervalo no Registro.

## Bandeja

Prancha: [08](wireframes/08-gramatica-claro.png). Um clique abre uma lista curta: leituras, hoje, pendência, Abrir, Pausar por 1 h. O ícone muda só de forma e só em dois casos: coleta pausada e coleta com problema. Só duas notificações existem, nunca em tela cheia: depois de um desligamento inesperado, e quando o gravador está parado há 30 min.

## Configurações

Uma página rolável com seis grupos: Coleta (fontes, estado, cadência), Aplicativos (regras, privados), Energia (tarifa, medidor, monitores), Privacidade (o que é guardado, apagar, exportar), Backup (última cópia, fazer agora, restaurar, onde fica), Sobre (versão, custo do próprio Lastro). Ações destrutivas dizem o que some e o que não volta.

## O que entra em cada fase

As pranchas mostram o produto completo. Na fase em que um elemento ainda não existe, ele **some**, sem espaço vazio nem "em breve".

| Fase | Telas e elementos |
| --- | --- |
| 1A | Bandeja, pergunta, página HTML do incidente, janela simples: marcar privado, apagar, backup, restaurar |
| 1B | Registro (01 a 04, 10, 11), Configurações. Sem: custo, tomada, ligado sem ninguém, dia comum, Salvar como sessão, Comparar, recebido e enviado por app |
| 2 | Sessões, Máquina, Resumo e o que faltava no Registro, menos rede por app |
| 3 | Recebido e enviado por app |
| 4 | Temperatura corrigida por ambiente, padrões de falha, app diferente do normal |

## Interações

| Ação | Mouse | Teclado |
| --- | --- | --- |
| Mover o cursor | Passar o ponteiro | ← → na trilha focada. Ctrl+← → vai ao próximo evento ou lacuna |
| Selecionar intervalo | Arrastar em trilha ou régua, a partir de 4 px. Encaixa no passo, Alt solta | Shift+← → |
| Limpar | Clique fora | Esc |
| Zoom de um degrau | Botões − e + do título, ou Ctrl+roda em torno do ponteiro | `+` e `−` |
| Aproximar da seleção | Duplo clique na seleção | Enter na trilha ou régua focada |
| Expandir uma trilha | Duplo clique no nome. Com o ponteiro sobre o cabeçalho, aparece "Expandir" | F2 |
| Voltar a vista anterior | Botão lateral | Alt+← |
| Mover no tempo | ‹ ›, Shift+roda, arrastar a visão geral | PgUp PgDn |
| Fixar cursor | Clique no valor da régua | P, e Shift+P solta |
| Comparar a seleção | Botão Comparar | C. Sem seleção, compara com o período anterior |
| Hoje, ao vivo | Botões do título | H, L |
| Gráfico ou tabela | Aba Valores | T |
| Buscar uma tela pelo que se quer fazer (2.4.0) | Buscar, no topo | Ctrl+K ou Ctrl+F. ↑ ↓ escolhem, Enter abre, Esc fecha |
| Filtrar tabela, ir para data ou app, exportar | Campo e botão do título | Ctrl+F, Ctrl+G, Ctrl+E |
| Destinos, regiões, ajuda | | Ctrl+1 a 4, F6, F1 |

Detalhes:

- O cursor é uma linha em todas as trilhas. A hora aparece na régua e os valores nos cabeçalhos, sem caixa flutuante. Sobre um vazio, o cabeçalho diz "sem leitura".
- Enter e setas agem só na região com foco. Na tabela, abrem e percorrem linhas.
- A seleção apaga para 38% **só os dados** fora dela. Eixos, nomes, vazios e marcas críticas ficam inteiros. Tabela e inspetor mudam no mesmo quadro.
- Qualquer movimento congela o ao vivo. O botão do título diz "Ao vivo", com sublinhado de 2 px, quando está seguindo, e "Voltar ao vivo" quando está parado. O botão › fica apagado quando o período já inclui agora.
- Setas na tabela mostram a parcela do app na trilha sem sair da tela. Enter abre. Alt+← devolve linha, rolagem, ordem e foco.
- Letras soltas não funcionam em campo de texto.
- Todo menu de contexto repete ações que já existem em outro lugar. Nada existe só nele.

## Estados

| Estado | Comportamento |
| --- | --- |
| Primeira abertura | Abre em 1 s por pixel, já ao vivo, com as ocorrências importadas na tabela e a frase "A coleta começou às 14:20" |
| Carregando | Mantém o desenho anterior. Depois de 400 ms, texto na linha de estado |
| Falha de uma fonte | Só dentro da trilha, com causa e ação |
| Leitura antiga | Valor em tinta terciária com a idade. Depois de duas leituras perdidas o traço para |
| Serviço parado | Faixa única sob o título, com Iniciar. A história continua legível se o serviço responder, senão a tela diz que não |
| Período sem dados | A régua mostra o campo e o motivo. Nunca tela vazia |

Quando o serviço não responde, a interface **não** lê o banco por conta própria.

## Acessibilidade

- Todo gráfico tem par na aba Valores e um resumo em texto para automação: período, mínimo, máximo, média, lacunas.
- Ordem de foco: título, visão geral, régua, trilhas, tabela, inspetor. Contorno de 2 px em acento, afastado 2 em trilhas e controles, e para dentro em linha de tabela. Linha focada e linha selecionada são distintas: contorno e fundo.
- Trilha focada anuncia nome, valor e hora ao mover por setas, com no máximo um anúncio a cada 300 ms.
- Nada depende só de cor. Texto do Windows a 200% refaz o layout: o inspetor desce para baixo da tabela.
- DPI: arrastar entre o monitor a 100% e o de 150% não pode borrar nem mudar o instante sob o cursor.

## Texto

Português do Brasil, frases curtas, sem jargão quando houver palavra comum. Verbo no botão. Nunca "erro desconhecido": dizer o que falhou e o que continua. Termos fixos: com alguém usando, sem entrada, bloqueado, sem ninguém (os dois juntos), sem leitura (o PC estava ligado e o Lastro não leu), sem sinal (o PC parou de responder), sem fonte, estimado, cobertura, ocorrência, mudança. Link é sublinhado, sem cor. Os textos ficam em arquivo de recursos, prontos para inglês.

## Tela Rede (P0 de 13/12/2026)

Uma tela só: números, gráfico, tabela, sempre do mesmo intervalo. Períodos curtos (5 min, 15 min, 1 h, 24 h) andam com o relógio. **Pausar** para a tela, nunca a gravação. Escolher um trecho numa janela que anda pausa sozinho. **Ampliar** transforma o trecho no período inteiro, **Ver tudo** volta.

Teclado no gráfico: setas movem o cursor, Enter marca o começo, setas levam ao fim, Enter confirma. Esc desfaz na ordem trecho, ampliação, aplicativo escolhido.

Tabela: no máximo 25 aplicativos e a linha "Outros N aplicativos". "Parte dos apps" divide só pelo que foi atribuído e o rodapé diz o total não atribuído e o da placa. Velocidade de agora só em período que chega até agora, e só com leitura dos últimos segundos.
