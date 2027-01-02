# Registro de decisões

Cada linha diz o que o Codex propôs, o problema, o que ficou no lugar e o preço. Original intacto em ../original-codex/. Para mudar uma decisão, acrescente uma linha com data. Não apague a antiga.

**[V]** verificado em documentação ou neste PC · **[H]** hipótese com prova marcada no [roteiro](IMPLEMENTATION_ROADMAP.md).

## Mantido do Codex

.NET 10, WPF, SQLite WAL com um escritor, três processos, interface que lê só pelo pipe, nenhum driver novo, nulo diferente de zero, cobertura visível, domínios de energia separados, tempo monotônico, sem títulos de janela, correlação sem diagnóstico, LocalService como hipótese, FPS opt-in sem injeção, restauração testada. A aritmética de armazenamento dele foi refeita e está certa.

## Substituído

| # | Codex propôs | Problema | Decisão | Por que é melhor | Preço |
| --- | --- | --- | --- | --- | --- |
| D01 | Potência da CPU "sem leitura confirmada" | O Windows já a informa sem admin e sem driver [V] | Energia do pacote por EMI | A parte da CPU deixa de ser desconhecida | Exatidão em Zen 5 não publicada |
| D02 | Integrar watts da GPU | Existe contador acumulado em mJ [V] | Delta do contador NVML | Não perde energia entre leituras | Zera com o driver. Repouso a provar [H] |
| D03 | Gravar a cada 15 a 30 s | Uma queda perderia os segundos que importam | Linha a cada 2 s, uma transação `FULL` cada | Perda normal de até 4 s | Cerca de 275 MB por dia, com tudo |
| D04 | Sem mecanismo de gravador | | Sem arquivo circular na v1. Plano B escrito | SQLite já recupera o WAL | Depende da latência do disco [H] |
| D05 | Modo com e sem serviço | Dobra ACL, dono do banco, testes | Só com serviço | Um caminho para testar | Instalação pede admin uma vez |
| D06 | Minuto do PC apagado em 30 dias | A noite do ano passado vira uma média por hora | Minuto do PC para sempre | História recalculável | 3,3 GB em 10 anos com o PC sempre ligado, 4,1 GB no limite aceito |
| D07 | Esquema em aberto | Índice (app, ts) por minuto gera 147 MB por dia | Linhas largas em inteiros, chaves por tabela | Cerca de 3 vezes menor que a mesma linha em números reais, no teste sintético | Métrica nova pede migração |
| D08 | Duas cópias completas por dia | Dominariam a escrita | Uma por semana, verificada, no HDD já acordado | Cópia que se sabe que abre | Até 7 dias entre cópias |
| D09 | ScottPlot ou LiveCharts2 | Nenhum traz lacuna com motivo, proveniência e automação | Controle próprio com 4 tipos de marca | A gramática é o produto | O maior pedaço de interface |
| D10 | MSI e assinatura | Peso para um PC só | Inno Setup, sem assinatura | Simples | Smart App Control pode barrar se ligado |
| D11 | "ETW TCP/UDP" | Provedor, privilégio e buffers indefinidos | `Kernel-Network`, PID do payload, perda marcada | Testável | LocalService a provar [H] |
| D12 | Tolerância "após ajuste de camada" | Não dá para testar | Equação de resíduo com contagem de pacotes | Aprova ou reprova | |
| D13 | VPN em "visão separada" | Uma VPN contaria duas vezes | Endereço local define a placa | Soma única | Alcance atrás de VPN é aproximado |
| D14 | Um handle por processo | Caro, e PID é reusado | `NtQuerySystemInformation` com plano B documentado | 8 ms para tudo [V] | API pode mudar |
| D15 | Incidentes na fase 3 | É o problema central | Primeiro | Valor na primeira versão | Rede por app espera |
| D16 | 11 rotas com barra lateral | Excesso, ícones repetidos | 4 destinos em texto | Tudo a um clique | Trilhas menos usadas ficam dentro do Registro |
| D17 | Quatro indicadores iguais, uma cor em seis papéis | Clichê, e dados das pranchas se contradizem | "A Régua" | Mostra causa e efeito na vertical | Precisa vencer o teste P6 |
| D18 | Custo total só com medidor | Rigor demais deixa a pergunta sem resposta | Faixa estimada, recalculável e calibrável | Resposta honesta já no primeiro dia | Faixa larga |
| D19 | E3 e PowerSnap por app | Precisam de bateria e erram GPU dedicada [V] | Parcela de E1 e E3, na Fase 5 | Sempre fecha com o total | Confiança baixa, escrita |
| D20 | Trapézio sobre potência já média, corte em toda amostra atrasada | Conta errada e energia válida descartada | Delta vale no segmento inteiro | Total certo, distribuição marcada | |
| D21 | Mediana de 5 pares prova "sem impacto" | Mediana abaixo do limite não é prova | Equivalência com intervalo inteiro na margem | Pode dizer "inconclusivo" | Horas por jogo |
| D22 | SDK do Ryzen Master como opção | Driver com histórico de falhas, e a energia já existe [V] | Fora | Menos superfície | Sem temperatura da CPU por padrão |
| D23 | ACL "do serviço" | Usuário comum pode criar a pasta antes [V]. `GENERIC_WRITE` deixa fingir ser o servidor [V] | SDDL exata e conferência de dono | Fecha dois caminhos conhecidos | Uma conta dona |
| D24 | Cobertura única de 80% | 98% pode esconder a lacuna que importa | Cobertura por regime, sobre tempo ligado | | |

## Acrescentado pela segunda revisão, 13/12/2026

| # | Plano v2 dizia | Problema achado | Decisão | Preço |
| --- | --- | --- | --- | --- |
| D25 | Chave do minuto em hora civil | Duas partidas no mesmo minuto falham, e acerto de relógio colide | Chave no tempo do PC, hora civil derivada | Consulta por hora usa índice |
| D26 | Energia de lacuna "entra no período maior" | Some quando o bruto expira, ou dobra a potência média | Tabela `bulk_delta`, fora das médias | Uma regra a mais na soma |
| D27 | Apps só por minuto | Os últimos 60 s antes da queda não tinham apps | `app_tick` a cada 10 s, 7 dias | Cerca de 57 MB fixos, com `disk_tick` |
| D28 | `app_hour` para tudo | Ranking de 10 anos passaria do prazo | `app_day` | 38 B por app por dia |
| D29 | Junção automática do banco corrompido | Trocaria o dono dos dados em silêncio | Restaurar e seguir. Resgate manual | Até 7 dias ligados perdidos |
| D30 | Serviço identifica apps sozinho | Com permissão mínima ele não abre processos do usuário [V] | O agente manda a identidade | Sem agente, o programa fica "Não identificado" |
| D31 | Assinatura com chave offline | Contradiz "sem assinatura" e não protege em um PC só | Pasta de preparo só de administradores, e o risco escrito | Risco residual declarado |
| D32 | Instalador elevado copia e migra o banco | Vira caminho de escalada | Manutenção é um trabalho do próprio serviço | |
| D33 | Ventoinha como controle na deriva | Esconde o desgaste que se quer ver | Fora da regressão, mostrada ao lado | Mais ruído |
| D34 | "5 vezes detectado em 80% com 10 eventos" | Matematicamente impossível | Curva de poder publicada, "poucos casos" até lá | Pode nunca haver conclusão |
| D35 | Destaque fora dos percentis 5 e 95 | Acenderia em quase toda queda | Mínimo e máximo alargados, no máximo 2 | Menos destaques verdadeiros |
| D38 | Mudança de driver comparada por temperatura bruta | 10% a mais de potência vale cerca de 3 °C | Temperatura corrigida por potência, sem conclusão até haver ambiente confiável | Conclusão térmica só na Fase 4 |
| D39 | Minuto sem leitura não gerava linha | Suspensão caía em um minuto só e a cobertura fingia 100% | Uma linha por minuto civil que faltou, cobertura 0 | Mais linhas em suspensão |
| D40 | Restauração imediata e retenção ajustável na hora | Qualquer programa do dono apagaria história | Espera de 24 h cancelável, cópia atual guardada 30 dias | Um dia de espera |
| D36 | Fase 1 única | O gravador seria instalado por último | 1A grava, 1B mostra | Algumas semanas sem gráfico |
| D37 | p99 como portão do jogo | Não vê até 86 quadros ruins por minuto | p99,9, quadros acima de 2× e coincidência com ações | Captura pede elevação |
| D41 | Redesenhar as trilhas a cada passo do arrasto | 38,7% dos quadros no ritmo ideal, medido em P5 | Desenhar com margem, deslocar e guardar como imagem | Mais memória de vídeo |

## Conflitos entre revisores, resolvidos

| Tema | Lados | Decisão |
| --- | --- | --- |
| Energia do PC inteiro | Produto: cortar. Medições: defensável | Fica como faixa rotulada. Nunca número único sem calibração |
| Energia por app | Produto: cortar. Medições: só parcela | Fase 5, desligável, com "não atribuído" |
| Tarifa por horário | Produto: cortar. Medições: existe em algumas cidades | Preço único por padrão. Faixas editáveis, sem preço embutido |
| Rede por app | Produto: outros programas já fazem. Pedido: central | Fase 3, depois do gravador |
| Detalhe por app | Segurança: 30 dias. Arquitetura: 90 | 90 por padrão, 30 em Configurações |
| Cadência em jogo | Segurança: 5 a 10 s. Produto: quedas podem ocorrer em jogo [H] | CPU a 2 s sempre. GPU a 5 s, com recuo |
| Destinos | Design: 6. Produto: 4 | 4. Energia, Rede e Uso são trilhas |
| Acento do "agora" | Regra dizia só seleção | O agora é o cursor do tempo e usa acento |

## Ideia própria da consolidação

**Épocas.** Hardware, driver e versão de método formam um contexto numerado. Cada minuto aponta para o seu. Trocar a GPU ou a fórmula não mistura histórias, e a comparação sabe quando cruzou uma fronteira.

## Rejeitado nesta auditoria

EAV e blobs compactados, DuckDB como banco, histogramas por hora (percentis vêm do bruto e ficam no resumo da sessão), dois bancos separados, gRPC, AOT na v1, atualizador automático, chatbot de perguntas, nota única.

## Revisão adversarial

Resultados e correções em AUDIT_REPORT.md, seção "Segunda revisão".

## Depois da auditoria

**13/12/2026, aparência.** O dono viu a tela única "Registro" funcionando, não gostou e escolheu o layout original do Codex: menu lateral, Visão geral, uma tela por assunto. `DESIGN.md` e `wireframes/` da raiz substituem `DESIGN_SYSTEM.md`, `UX_SPECIFICATION.md` (telas) e `plan-v2/wireframes/`. As regras de dados não mudaram. Custo estimado voltou, com tarifa editável e sempre dito como só CPU + GPU.

**13/12/2026, mais dados e mais ajustes.** Esquema v2 só acrescenta: `app_mem`, `ram_mib_max` por aplicativo. O serviço copia o banco antes de migrar (`lastro-antes-da-v2.db`). Horas e dias passam a ser refeitos a cada 10 min, e não a cada minuto: quem lê usa os minutos no trecho recente, então a tela não muda e o disco recebe menos.

**13/12/2026, S3 versão 2.** Parada (16 W, uso 0), a RTX 5060 também acusa "limite de potência". Agora esse motivo só conta com uso da GPU de 50 % ou mais. O que a versão 1 mediu fica ausente depois da migração, não vira zero. Térmica e tensão não mudam.

**13/12/2026, PC inteiro estimado.** Forma simples do E6, desligada até a pessoa informar o consumo do resto do PC: (E5 + resto em W × tempo ligado) ÷ eficiência da fonte. Sem faixa nem calibração. Aparece sempre com a palavra "estimado".

**13/12/2026, ajustes do gravador.** Espera sem mouse, GPU por programa, prazos e cópias ficam no banco, validados pelo serviço. Mudar a espera grava uma linha em "Mudanças no sistema", porque muda o sentido de T2 dali em diante.

**13/12/2026, rede por aplicativo (P0).** O dono pediu a P0 de `docs/superpowers` e antecipou a Fase 3 sem esperar os portões de tempo. A fonte nasce desligada, e quem liga é a pessoa. Uma sessão ETW em vez de duas: o mesmo relógio para processo e bytes. N3 passa a ser o que foi visto sem dono, e não o resíduo contra a placa, porque a diferença para a placa inclui cabeçalhos e retransmissões e não aponta para ninguém.

**13/12/2026, esquema v3.** Só acrescenta `net_tick`, `net_min`, `net_hour`, `net_day`. Os bytes por programa usam `rx_b` e `tx_b`, que já existiam vazias. O que é anterior fica `NULL`. O serviço guarda `lastro-antes-da-v3.db` antes. A v1.1 não abre um banco v3: para voltar, use a cópia.

**13/12/2026, gravação da rede.** Com a tela Rede fechada, os trechos vão ao banco de 30 em 30 s. Uma queda de energia pode levar até cerca de 50 s da rede por aplicativo. O resto continua com a promessa de 4 s.

**14/12/2026, escrita em disco.** O detalhe de 10 s vai na mesma linha `raw`, na coluna `detail`, e não em cinco tabelas. Minutos fechados vão de 10 em 10, e a partida seguinte os refaz se o PC cair. `temp_store=MEMORY`. Banco falso com 8 dias: de 658,6 para 256,8 MB por dia. `FULL` e o commit a cada 2 s não mudaram.

**14/12/2026, histórico térmico em blocos.** "Blobs compactados" tinha sido rejeitado nesta auditoria. Vale só para sensores: uma linha por leitura custaria dezenas de vezes mais. Um bloco por hora e por grupo, com versão e soma de conferência, dentro do mesmo SQLite. Cada quadro continua na linha bruta até o bloco fechar, então a durabilidade é a mesma. Cota própria de 250 MB, e diminuir espera 24 h.

**14/12/2026, ventoinhas.** O degrau L2 da escada virou código: `Lastro.Sensores`, processo elevado e separado, sobre o PawnIO da pessoa. Nasce só leitura. O comando pede autorização para a placa, a BIOS e o chip exatos. Na dúvida, devolve ao firmware; se a devolução não for confirmada, 100 %. **Escrito e testado só com placa simulada. Instalar e comandar dependem de aprovação própria do dono.**

**14/12/2026, sem plugins e sem parada em 0 % nas peças reais.** Outros programas têm os dois. DLL de terceiros num processo de administrador fere o modelo de segurança. Parar uma ventoinha real só depois de prova em cada canal.

**14/12/2026, candidata 1.4.0-rc.1.** A auditoria encontrou caminhos em que a devolução depende do processo ou do driver que falhou. A candidata bloqueia comandos físicos no serviço e no broker, inclusive diante da autorização anterior. A política da GPU permanece em vigor. A economia de I/O preserva o commit durável e a revisão de retenção exige resumo válido do mesmo grupo e intervalo. O schema continua v4. As calibrações novas ficam no formato 2 e registram o tacômetro e as faixas de RPM instável. Segurança · Paridade

**16/12/2026, visão de produto e roteiro.** O dono quer que o Lastro substitua os programas separados de placa de vídeo, sobreposição, ventoinhas, sensores, rede, quadros e saúde dos discos, o Monitor de Confiabilidade e o Gerenciador de Tarefas. Roteiro em nove fases (0 base, 1 quadros, 2 overlay, 3 benchmark, 4 incidentes, 5 insights, 6 sensores e rede, 7 telas, 8 acesso por IA), aprovado em 17/12/2026 (UTC). "Fácil e intuitivo" é critério de aceite de toda fase.

**17/12/2026, overlay sem injeção.** Medir quadros pelo ETW (biblioteca do PresentMon, versão fixada) no serviço, só com jogo na frente. Desenhar numa janela própria do Lastro, por cima, sem clique e sem foco, em processo separado. Para tela cheia exclusiva, ponte opcional e desligada por padrão com um programa de sobreposição, pela memória compartilhada de texto. Ele é camada de compatibilidade, nunca requisito; a meta é dispensar outros programas. Prioridades: tipografia, personalização, leitura, posição, ritmo de quadros e custo mínimo.

**17/12/2026, domínio de destino.** Exceção à regra 8 autorizada pelo dono: guardar o domínio de destino por aplicativo, opcional e desligado por padrão, configurável na tela, só local. Com prazo de guarda, limite de espaço, exclusão por aplicativo e botão de apagar o histórico. Nunca URL completa, conteúdo, credencial ou pacote. A tela separa domínio confirmado de inferido e de não identificado. Endereço remoto cru continua proibido. Implementação na Fase 6.

**17/12/2026, Fase 0 antes do overlay.** Só o essencial: versão única, partidas gravadas, eventos com contexto, consulta pelo terminal, sugestão de jogo, medição real. Sem refatoração ampla. Pronta a base, a prioridade passa ao overlay e aos quadros.

**23/12/2026, revisão 2.0.** O dono deu liberdade técnica e de desenho para uma versão nova. O aspecto deixa de seguir `DESIGN.md` da raiz e passa a `docs/DESENHO-2.0.md`. A proposta original não foi editada.

**23/12/2026, modelo de curvas.** O modelo de curvas, sensores combinados, histerese, passo por segundo e calibração foi feito a partir de documentação pública e de comportamento observado, sem código de terceiros. Faltava o tempo de resposta do gatilho, agora incluído.

**23/12/2026, sem LibreHardwareMonitorLib.** A versão 0.9.6 não devolve direito o NCT6687D ao firmware. O componente fala com o chip pelos módulos assinados do PawnIO. Sai a biblioteca inteira do pacote, entram três módulos (62 KB, LGPL 2.1).

**23/12/2026, memória e discos SATA.** O índice térmico do dono usa os dois, e sem eles a importação perderia proteção. Memória: só leitura no SMBus, com trava compartilhada, e desiste depois de cinco voltas sem resposta. Discos: dois comandos ATA de leitura, e disco parado não é acordado. A temperatura do SSD SATA sai do serviço, que não tem permissão para lê-la.

**23/12/2026, versões equilibrada e silenciosa.** Saem da curva da pessoa: baixa só o meio (75 % e 50 % da subida). O começo, o mínimo de cada ventoinha e os 8 °C antes do topo não mudam. Abrem para conferir, nunca se ativam sozinhas.

**23/12/2026, gatilho de 1 minuto.** Resposta ao risco de "Finalizar tarefa" encerrar componente e vigia juntos. Ainda não provado no PC.

**23/12/2026, instalador único.** Substitui quatro scripts. Copia antes, volta sozinho se falhar e guarda uma versão anterior.

**23/12/2026, ventoinhas em cartões.** O dono achou difícil configurar e pediu uma organização em cartões, mais simples. Saem a lista, o assistente como porta de entrada e a separação entre "Agora" e "Curvas". Entra uma tela só: um cartão por ventoinha, em que se escolhe automático, velocidade fixa ou curva, e um cartão por curva com o ponto de agora. De novo: três modelos prontos, a prévia do que cada curva pede antes de ativar e um botão que traz a configuração de lá. Visual e código são próprios.

**23/12/2026, modelos prontos.** Processador segue o processador; gabinete segue o mais quente entre processador e placa de vídeo. A placa de vídeo continua cuidando das próprias ventoinhas. Conector sem medidor fica no automático. Todos chegam a 100 % até 88 °C.

**23/12/2026, atualizar sem administrador, só as telas.** O dono pediu para receber atualização sem dar permissão. Um serviço ou tarefa que instalasse programas elevados sozinho daria administrador a qualquer programa que rodasse na conta dele: assinatura não resolve, porque a chave estaria ao alcance da mesma conta. Por isso a janela, que já roda sem privilégio, passa a aceitar uma versão mais nova em `%USERPROFILE%\.lastro\telas`, conferida por SHA-256, da mesma família da instalada, nunca com o Lastro elevado, e volta sozinha para a instalada se a nova não ficar de pé. Gravador e componente de sensores continuam pedindo a permissão do Windows.

**23/12/2026, modo simples.** O dono achou o aplicativo complicado, a refrigeração mais ainda, e pediu que qualquer pessoa consiga usar, com o principal separado do avançado. O Lastro passa a abrir com sete telas sem abas. As telas de antes continuam inteiras em Opções avançadas, e uma chave traz o menu completo de volta. A escolha mora no arquivo `modo-completo`, ao lado das preferências, porque o ícone da bandeja 2.1.0 regrava as preferências e perderia um campo novo.

**23/12/2026, modos prontos na tela simples.** Silencioso, Equilibrado e Refrigerado são perfis de identificador fixo (`modelo-…`). Usar de novo não cria versão se nada mudou. Quem ajusta um deles no avançado salva um perfil próprio, com "(ajustado)" no nome. O botão "Usar este modo" substitui a caixa de confirmação: a mesma informação está escrita ao lado dele. Com outro programa no comando, ele fica desligado e diz qual fechar.

**23/12/2026, palavra da temperatura (C6, versão 1).** Quente e muito quente a partir de: processador 80 e 90 °C, placa de vídeo 80 e 87 °C, SSD e disco 65 e 75 °C, memória e placa-mãe 65 e 80 °C. São faixas de referência escolhidas para orientar, não o limite do fabricante de cada peça. Não mudam alerta nem controle de ventoinha.

**23/12/2026, gráficos ao vivo e cor por área.** O dono pediu um gráfico para cada coisa, com uma cor por setor, no espaço que sobrava. Cada cartão do modo simples ganhou um. O começo, de 10 minutos, vem do histórico, em um pedido só ao abrir. Depois o gráfico usa a leitura que a tela já fazia, sem pedido a mais ao gravador, e os pontos ficam na memória da janela. Medido por 45 s, com a janela fora da tela e as quatro versões ao mesmo tempo: Início passou de 0,025 % para 0,031 % do processador, e de 86 para 109 MB. Ventoinhas foi de 0,023 % para 0,011 %, diferença que está dentro do ruído, e de 105 para 122 MB. O limite é 0,5 % e 300 MB. O custo com a janela visível não foi medido.

**23/12/2026, atualizações e uso da rede.** O dono pediu programas e drivers atualizados pelo próprio Lastro, com o winget. Isto abre a primeira exceção de rede: só no clique, nunca sozinho. Vão para fora apenas o pedido do winget, a busca do Windows Update e, para placa GeForce, o modelo da placa e a versão do Windows, perguntados à NVIDIA. Fontes: só o catálogo oficial do winget. O catálogo oficial não tem driver GeForce nem de chipset AMD, por isso a NVIDIA abre a página dela. BIOS e firmware nunca são instalados. PawnIO e .NET ficam fora de "Atualizar todos". O driver é instalado pelo PowerShell do Windows, com roteiro fixo passado na chamada, e não por um arquivo em pasta que outro programa possa trocar. A MSI recusa consulta automática: a BIOS mostra a versão instalada e "Conferir no fabricante", sem dizer que está em dia. Provado com um programa pequeno, de 0.8.0 para 0.9.0, pelo botão da tela. Instalação de driver: não provada.

**23/12/2026, nota de saúde do disco (C10, método 1).** Ruim: o próprio disco prevê falha. Atenção: setor trocado, esperando conferência ou ilegível; no NVMe, erro de dados ou 90 % da vida prevista. Bom: nada disso. Sem página de saúde não há nota. Falha de comunicação aparece, sem mudar a nota, porque costuma ser do cabo e não zera. Disco parado não é acordado.

**23/12/2026, limite de potência da placa de vídeo.** Quem muda é o `nvidia-smi`, que vem com o driver em System32, com o Sim de administrador a cada vez. Assim o componente que cuida das ventoinhas não ganha um comando novo. O Lastro confere a faixa antes e lê a placa depois; só diz "pronto" se ela confirmou. Com outro programa de ajuste aberto, recusa. Nada é reaplicado sozinho. Não provado numa placa real.

**23/12/2026, plano de energia por programa.** O ícone troca, porque é quem vive na sessão da pessoa, e não precisa de administrador. Antes de trocar, ele grava em arquivo o plano a devolver. Provado com um programa de teste: mudou em 5 s, voltou em 6 s, e voltou também depois de o ícone ser morto e reaberto. Se a pessoa trocar o plano no meio, o Lastro não insiste. Só funciona com o ícone da 2.1.6 instalado.

**23/12/2026, bloqueio de internet por programa.** Regras do Firewall do Windows, de entrada e saída, no grupo "Lastro", criadas pelo PowerShell do Windows com o Sim a cada vez. Só regras desse grupo são lidas ou removidas. Programas da pasta do Windows, o antivírus e o Lastro não podem ser bloqueados. O aviso de primeiro uso compara nomes no próprio PC e vem desligado. Criar a regra de verdade ainda não foi provado.

**23/12/2026, luzes por um programa intermediário.** O Lastro fala com o servidor de um projeto livre de luzes, só em 127.0.0.1, com um cliente próprio escrito a partir da documentação pública do protocolo. Nenhum código GPL foi copiado e nada fala direto com a placa-mãe. Provado contra um servidor de mentira, não com luzes reais.

**23/12/2026, plano por programa pode apagar a tela.** No teste real, passar para um plano que apaga a tela após 5 minutos, com o PC já parado, coincidiu com a tela desligando um segundo depois, e a volta ao plano original não a religou. O Lastro não muda os tempos do plano. A tela da função agora diz, antes de criar a regra, quando o plano escolhido apaga a tela e suspende o PC. Testes futuros de plano só com alguém no PC ou entre planos que não apagam a tela.

**23/12/2026, luzes pelo próprio Lastro. Substitui a decisão anterior.** O dono pediu tudo dentro do aplicativo. O controlador da placa-mãe é um aparelho USB comum: não pede administrador nem driver. O formato do registro vem do que a placa devolve e das tabelas publicadas pela comunidade, usadas como documentação; nenhum código foi copiado. Só a placa conferida é aberta, o registro é conferido antes de escrever e relido depois, e o que não é conhecido volta igual. Gravar na memória da placa só com confirmação. Provado na placa: cor fixa, arco-íris, meteoro, temperatura (com leitura simulada), volume e mistura, e a volta ao estado original, byte a byte. O aspecto a olho não foi conferido. Memória RAM, teclado e mouse ficam de fora: escrever no barramento dos pentes sem conhecer o aparelho pode estragá-los.

**23/12/2026, efeitos ao vivo.** O ícone faz os que a placa não sabe, com cor fixa e onze níveis de brilho. O volume vem do medidor do Windows; nenhum som é ouvido nem gravado. Custo medido: 1 a 2 % de um núcleo com um deles ligado, e só a data de um arquivo quando desligado.

**23/12/2026, driver da NVIDIA.** O endereço vem da resposta da própria NVIDIA e só vale se for https no servidor de arquivos dela. O Windows confere a assinatura e o certificado, e o arquivo fica preso contra troca até o fim. O resultado é a versão lida depois, não a palavra do instalador. A conferência foi provada com arquivo bom, adulterado e de outra empresa. A instalação não foi provada: não havia versão mais nova.

**23/12/2026, velocidade da placa de vídeo.** Só teto, pelo `nvidia-smi`, com o Sim a cada vez. Ele não deixa reler o teto, então a tela diz que a placa aceitou, e não que confirmou. Sem overclock. Não provado numa placa real.

**23/12/2026, prioridade e núcleos.** Aplicados uma vez por programa aberto; se a pessoa mudar depois, fica o dela. Sem "tempo real", que pode travar o PC. Apagar a regra devolve o que era, enquanto o ícone estiver aberto desde então. Provado com um programa de teste.

**23/12/2026, tensões só ao vivo (C13).** O banco só aceita três tipos de sensor. Mudar o esquema por elas impediria voltar para a versão anterior, então elas não são gravadas. Leitura a cada 10 s, separada da das ventoinhas. Só as linhas em que as fontes públicas concordam sobre registro e divisor. Valor fora do possível vira "sem leitura". Falta comparar com a BIOS.

**23/12/2026, aviso de disco.** Um aviso quando a nota piora, inclusive na primeira vez que um disco aparece com problema. Olha a cada 30 minutos e não acorda disco parado. Vem ligado.

**23/12/2026, tela de luzes.** A tela ganha lugar próprio no menu e uma exceção às regras de desenho: nela a luz é o conteúdo, então há palco escuro nos dois temas, degradê e movimento contínuo, com botão para parar e parada automática quando a tela não aparece. Custo medido: 3 a 6 % de um núcleo com a tela aberta. Meteoro e arco-íris seguem tempos lidos em vídeo do PC de referência, só na velocidade devagar: 0,57 s por ventoinha de 8 luzes, volta em 7,1 s com a placa ajustada para 100 luzes, arco-íris de 6 s com 1,4 s entre ventoinhas. As contas fecham entre si (100 / 8 x 0,57 = 7,1). O Lastro passa a poder reduzir esse número de luzes, só a pedido e nunca acima de 100. Falta conferir a olho o resultado da redução.

**23/12/2026, efeitos de luz medidos em vídeo.** Os 18 efeitos que se mexem foram filmados na placa de referência, com 100 e com 16 luzes, e o desenho passou a usar os tempos lidos nos quadros. O que mudou na lista: o Meteoro duplo perdeu a escolha de cor, porque a placa a ignora; a Energia ganhou, porque respira na cor escolhida; o Piscar duplo perdeu o arco-íris, porque a placa fica apagada; a Chama saiu, porque nesta placa é só uma cor parada. Meteoro com 16 luzes: volta em 1,27 s, 0,90 s e 0,56 s nas três velocidades. Reduzir a quantidade de luzes tira a pausa e muda o ritmo do efeito, então a tela oferece a volta ao número de antes. Não medidos: Piscar duplo com cor, pausa do Anel de cores e as velocidades média e rápida fora do Meteoro e do Arco-íris. Em cinco trechos do vídeo outro efeito entrou por cima, e só o começo deles serviu.

**23/12/2026, a pausa original é o padrão.** Reduzir a quantidade de luzes tirava a pausa e isso ficava valendo para os efeitos seguintes sem ninguém pedir. Agora todo efeito escolhido começa com a quantidade que a placa tinha antes do Lastro, e "Sem pausa" é uma escolha à vista, feita em cada efeito.

**23/12/2026, desenhos entre as ventoinhas.** A placa aceita a cor de cada luz, uma por uma, como mostram tabelas públicas da comunidade. O Lastro passa a usá-lo, sempre sem gravar na memória da placa. Achado no PC de referência, acendendo cada grupo de uma cor: as duas da frente são separadas e as duas de trás dividem a mesma luz. Todo efeito principal vira um desenho entre elas, feito pelo ícone, e os originais da placa ficam numa parte própria, porque só eles funcionam com o Lastro fechado. Cada quadro é a média de 0,42 s, e um teste limita o salto de cada luz a um quinto da escala a cada 1/30 s. Medido na placa: 31 quadros por segundo, com o ícone inteiro em 4,8 % de um núcleo e 31 MB. O Meteoro guarda o passo e a pausa da placa. O mapa das ventoinhas ainda é fixo: em outro PC, a posição pode não bater.

**23/12/2026, revisão dos desenhos de luz.** Na 2.2.0, alguns desenhos ficavam numa cor parada. Causa: ao aplicar, a janela acertava o tamanho da fila regravando o efeito fixo por cima do desenho, e o ícone só tentava de novo depois de 30 s. Agora só o ícone escreve quando há um desenho, e as primeiras tentativas são de segundo em segundo. Cada desenho ganhou paleta própria, para uma cor que sobrou de outro efeito não tingir tudo, e um papel para cada ventoinha. A cor da pessoa virou opção e gera uma família de quatro tons. O que vai para a placa passa por uma curva de 1,8, porque a luz da ventoinha não tem a correção que a tela tem; o valor foi escolhido por conta, sem medidor de cor.

**24/12/2026, projeto público.** O repositório é público e o app precisa servir a outros PCs. Textos e documentos não citam programas de terceiros, salvo os que vêm dentro do Lastro ou de que ele depende. A detecção de conflito continua, com texto neutro. O arranjo das ventoinhas nas luzes passa a ser dito pela pessoa. Entra a leitura da temperatura de processadores Intel (módulo IntelMSR do PawnIO, 4 KB, LGPL 2.1, só leitura), **sem prova em hardware Intel**. O driver PawnIO deixa de ser obrigatório para instalar. Placa-mãe que não foi conferida continua sem leitura e sem comando: o mesmo chip tem variantes com outros registros.

**24/12/2026, visual do modo simples.** O dono achou as telas genéricas e pediu que tudo ajudasse a pessoa ou saísse da frente. Cada tela simples passa a abrir com uma faixa de ondas na cor da área, o Início ganha fundo vivo (Maré ou Aurora), a letra cresce com a janela e uma busca no topo leva à tela pelo que a pessoa quer fazer. Muda a regra 8 do desenho: o movimento contínuo, antes só em Luzes, vale também nessas faixas, com chave para desligar e parada quando a janela está coberta. Medido fora da tela, a 2560 x 1390, em dados inventados, amostras de 5 a 10 s: Início de 2,4 a 3,4 % de um núcleo, Ventoinhas 1,2 %, Internet 0,6 %, Luzes de 7,3 a 10 %.

**24/12/2026, linhas suaves.** Os gráficos trocam retas por curva monótona (Fritsch-Carlson), que não passa do valor das leituras vizinhas. Leituras demais para a largura são agrupadas só no desenho: o maior e o menor de cada trecho ficam na linha, no instante deles, e uma faixa mostra a variação. Números, totais, consultas e exportação não mudam. A curva de comando das ventoinhas continua com retas, porque é assim que o controle calcula.

**24/12/2026, engasgos, método 3.** Em jogo que entrega dois quadros juntos e espera um longo (1, 1, 36 ms), o método 2 contava um terço dos quadros como engasgo. Agora o quadro também precisa passar de 1,5 vez o percentil 90 dos últimos 30. Contagem antiga acima de 2 % dos quadros aparece como "ritmo irregular, sem contagem"; o valor gravado não muda.

**24/12/2026, desenho parado quando ninguém vê.** Com a janela do Lastro coberta por outra ou minimizada, as animações param. O desenho das ventoinhas em Luzes passou a reaproveitar a conta de luz de cada ponto.

**24/12/2026, notebook.** O app passa a servir a notebook sem saber qual é. A bateria vem do driver de bateria do Windows e não é gravada. A placa de vídeo pode ser de qualquer marca: a NVIDIA continua pela NVML; as outras usam os contadores e a temperatura que o Windows oferece. Em notebook com duas placas, a NVIDIA parada por 20 s fica até 60 s sem perguntas, para poder dormir, e dormindo não recebe nenhuma: a tela diz "Dormindo". As ventoinhas ficam com o fabricante, e o componente elevado nem procura as da placa de vídeo. As zonas térmicas do firmware aparecem como "Interior do notebook", nunca como processador, porque o fabricante não diz de que peça são. O menu esconde Luzes e Ventoinhas quando o PC não tem; a busca continua achando. Peça ausente deixa de contar como falha. **Sem prova em notebook de verdade.**

**24/12/2026, partida sem número.** O serviço exigia o número de partida do Windows e não abriria num PC em que ele falta. Agora, sem o número, ou com ele repetido, a partida é reconhecida pela hora em que o PC ligou, com 2 min de tolerância.

**24/12/2026, instalador com janela.** Um arquivo só, com o .NET dentro, para quem não tem nada instalado. A janela roda como a pessoa e pede administrador uma vez; o lado elevado abre o pacote numa pasta que só administrador escreve, confere o manifesto e roda os mesmos roteiros de antes. Falha na primeira instalação desfaz tudo. Entra a linha em Aplicativos instalados. O arquivo **não é assinado**, e o Windows avisa isso.

**24/12/2026, sensores como Sistema em conta comum.** A tarefa elevada usa a conta do dono. Conta que não é de administrador não abre nada elevado, e há contas que o agendador não usa sem senha. Só nesses casos a tarefa roda como Sistema. O programa é o mesmo, sai de pasta que só administrador escreve e só conversa com o serviço do Lastro. O serviço principal continua em LocalService.

**24/12/2026, PawnIO pelo instalador.** O instalador passa a oferecer o driver PawnIO, com a escolha à vista e o motivo dela. Ele vem pelo winget, do endereço oficial, com a soma conferida pelo winget. Não é redistribuído: a licença é do autor dele. Recusar ou falhar não impede a instalação. Desinstalar o Lastro não tira o driver, porque outros programas podem usar.

**24/12/2026, partida sem espera.** Num reinício do PC de referência com a 2.4.0, o ícone abriu 32 s depois de o Windows ligar e o serviço só aos 138 s, porque estava registrado como início atrasado. Até ali as ventoinhas ficaram com a placa. O serviço passa a ser automático comum, com dependência do log de eventos, prioridade alta só no primeiro minuto e espera de até 60 s pelo disco do histórico. O perfil de ventoinhas volta antes de o histórico ser aberto por inteiro. Fontes que falham são tentadas a cada segundo no primeiro minuto. O ícone abre por tarefa de entrada, sem elevação; a linha em Run continua sendo a chave da pessoa. **Meta:** serviço e curvas em até 30 s depois de ligar, e dados na janela em até 3 s depois de abri-la. **Falta medir** num reinício.

**24/12/2026, o travamento era do gravador de telas, não da troca de tema.** Uma gravação longa parou logo na cena que troca o tema. Prova: visitar as 31 cenas do modo completo e trocar o tema dez vezes, com e sem retratos, terminou nas duas vezes, com memória e identificadores estáveis. A parada voltou uma vez, em gravação curta, e não se repetiu nas cinco seguintes. A causa exata não foi achada: pode ser uma falha que abriu um aviso e ficou esperando alguém clicar. Agora, gravando, a falha vai para um arquivo. **Pendente:** achar a causa se ela aparecer lá. O gravador só existe para fazer as imagens da página, e passa a gravar em partes.

**24/12/2026, lista de peças vazia na partida.** Instalada no PC de referência, a 2.5.0 passou 1 minuto sem as ventoinhas da placa-mãe: o serviço perguntou ao componente antes de ele achar as peças e guardou a lista vazia por 60 s. A placa cuidou delas nesse tempo. Lista vazia agora é refeita em meio segundo, e a lista que chega numa leitura vale na hora. O instalador passa a contar as ventoinhas comandáveis antes e depois de atualizar e volta à versão anterior se faltar alguma em 45 s. Sem resposta antes, como em outra conta, não há comparação.

**24/12/2026, partida medida.** Com a 2.5.1, ligando o PC de referência do zero: serviço aos 17,8 s (eram 138,5 s com a 2.4.0), ícone aos 20,5 s e vigia das ventoinhas aos 24,1 s, que é quando o primeiro comando sai. A meta era 30 s. É uma medição só.

**24/12/2026, o Lastro procura a própria versão nova.** A pedido do dono, muda a regra de 23/12: ao abrir e de hora em hora, sem clique, o Lastro lê um arquivo pequeno na página de versões. Há chave para desligar. Toda versão publicada precisa aparecer nele: `publicar.ps1` assina, confere e só então tira o rascunho, e uma prova na nuvem reclama de versão sem aviso assinado. Instalar continua sendo um clique mais o aviso do Windows. O arquivo é assinado com chave própria porque um certificado pago ainda não existe, e porque só a soma, publicada no mesmo lugar do instalador, não protege de uma conta invadida. Recusado: tarefa elevada que instala sozinha, porque daria administrador a qualquer programa da conta.

**24/12/2026, fechar é fechar.** O menu do ícone só fechava o ícone, e o resto seguia aberto. Agora ele fecha janela, serviço e componente, com as ventoinhas devolvidas antes, e diz isso ao perguntar. Pausar continua no menu para quem só quer parar de gravar.

**24/12/2026, uma marca só.** O ícone dos programas ainda era o desenho antigo, e a janela do instalador já mostrava a marca de quatro barras. Os dois arquivos de ícone passam a sair de `tools/icone/icone.py`, com cada tamanho pequeno desenhado nos pixels dele.

**24/12/2026, bancada no próprio Windows.** `tools/bancada/abrir.ps1` prova instalação, atualização, falha com volta e desinstalação na Área Restrita do Windows, sem internet e sem programa novo. Achou duas coisas: a janela do instalador passava da tela num notebook pequeno com letra ampliada (agora diminui inteira) e uma instalação cortada deixava 140 MB em Arquivos de Programas (a seguinte apaga). Não prova ventoinhas, luzes nem sensores.

**24/12/2026, a versão fica à vista.** A pedido do dono, a barra de cima mostra o número da versão e "Procurar atualização" em todas as telas, e o mesmo botão atualiza quando há versão nova. A barra passou a medir o que cabe e a apertar um passo de cada vez, no lugar de larguras fixas.

**24/12/2026, provas no PC, não na nuvem.** A pedido do dono, testes, bancada e gravação das telas rodam no PC dele, dentro da Área Restrita. O GitHub guarda código, página e versões. As provas de lá ficam só para contribuições de fora e para um clique manual.

**25/12/2026, números na barra de tarefas.** A pedido do dono, as temperaturas e a bateria dos aparelhos sem fio ficam à vista ao lado do relógio. O Windows 11 não aceita mais extensões na barra, então é uma janela do próprio Lastro pousada no vão livre: não entra no Explorer, não vira filha da barra e some com tela cheia ou sem espaço. A posição dos botões vem da acessibilidade do Windows, só os retângulos, sem pedir nomes.

**25/12/2026, bateria de aparelho dormindo.** Exceção pequena à regra 1: mouse e fone não respondem dormindo, e o número sumiria a toda hora. A última leitura fica por até 30 min, apagada na barra e com a idade no menu e em Configurações. Nada disso vai para o banco. Os programas de referência do gênero têm licença GPL: nenhum código deles foi usado, só a descrição pública dos protocolos.

**25/12/2026, português e inglês no mesmo app.** A pedido do dono. O português continua sendo o texto de dentro: o que é gravado, comparado e escolhido. A tradução acontece só na saída (`Lang.Show`), por uma tabela de frases com espaço para números, então o banco, o pipe e a linha de comando não mudam. Na primeira vez segue o idioma do Windows; quem já usava continua em português; a escolha fica em Configurações. Nome de programa, de peça e o que a pessoa escreveu passam como estão. Um teste lê o código e os roteiros do instalador e falha se alguma frase não tiver inglês. Linha de comando e consultas continuam só em português, porque outros programas dependem delas.

**25/12/2026, a marca vira um L.** As quatro barras pareciam um F. O dono escolheu, entre cinco opções, duas barras em pé com o pé do L em maré azul. A onda se mexe na barra de cima do app e no instalador, e para com as outras animações. Nos ícones do Windows ela fica parada: a barra de tarefas não aceita ícone animado, e animar o do relógio gastaria processador o dia todo. As medidas são as mesmas em `src/Lastro.App/Brand.cs` e `tools/icone/icone.py`. O ícone de aviso continua em cinza e âmbar.

**25/12/2026, ícone antigo depois de atualizar e uma instalação por vez.** O Windows guarda a imagem do ícone pelo caminho do programa, e a barra de tarefas continuou com a antiga. A janela passa a entregar o próprio ícone, e o instalador pede ao Windows para reler os do Lastro no fim. No mesmo dia, dois pedidos de atualização com 6 segundos de diferença rodaram juntos no PC de referência. Os arquivos ficaram certos, mas foi sorte: agora uma trava do sistema recusa a segunda instalação.

**25/12/2026, primeira instalação recusada pelo Windows de outro PC.** Num notebook com Windows 11, o serviço abriu e caiu ao carregar `Lastro.Core.dll`: "Uma política de Controle de Aplicativo bloqueou este arquivo" (0x800711C7). A causa é a falta de assinatura reconhecida. Enquanto ela não existe: o instalador pergunta ao Windows, antes de mexer em qualquer coisa, se ele aceita os arquivos do Lastro, e explica a recusa; se o gravador cair por outro motivo, "Copiar detalhes" leva o erro real. O Lastro nunca ensina a desligar a proteção. No caminho, a leitura dos eventos antigos do Windows deixou de poder impedir o gravador de abrir: evento malformado é pulado e partida repetida conta uma vez.

**25/12/2026, drivers em fila e com andamento.** Visto num notebook: depois do clique, a tela não dizia o que estava acontecendo. Agora vários drivers do Windows Update entram em fila com um único pedido de administrador. O roteiro continua fixo e só recebe identificadores conferidos; ele escreve o andamento num canal de mão única, com nome sorteado, e nunca lê nada de volta. A porcentagem de baixar e instalar é a que o Windows informa. A procura não tem porcentagem, porque o Windows não diz quanto falta: a tela mostra uma barra correndo, quem já respondeu e o tempo. Preço: a instalação de verdade depende de haver driver novo no PC, e só foi ensaiada com identificadores inexistentes.

**25/12/2026, a barra de rolagem estava escondida.** As telas com rolagem própria desenhavam a barra fora do recorte da janela: rolava com a roda do mouse, mas ninguém via a barra. E as Configurações tinham altura mínima escrita à mão, menor que o conteúdo da parte Sobre. Agora a barra fica à vista e cada parte rola pelo tamanho que tem. O modo de captura aceita `--tamanho 1093x566` e escreve em `cortes.txt` o que ficou cortado.

**27/12/2026, a aba Programas instalados.** A tela que só mostrava o que tinha versão nova virou a lista de tudo o que está instalado, lida do registro do Windows e da pasta de aplicativos da Microsoft Store, sem internet, sem administrador e sem guardar nada. A versão nova vem do winget, em duas perguntas: o que tem atualização e o que o catálogo conhece. "Em dia" só aparece quando o catálogo conhece o programa e não tem nada mais novo; o resto é "Fora do catálogo" ou "Não deu para conferir". A atualização é uma fila de um por vez, porque o Windows só aceita um instalador por vez, e nunca corre junto com a de drivers. A porcentagem é a dos megabytes que o winget conta ao baixar; da instalação ele não diz quanto falta, então a barra só mostra que está trabalhando. Parar a fila deixa o programa de agora terminar. Desinstalar programas ficou de fora. A captura de telas com dados de verdade não consegue instalar nada.

**28/12/2026, idioma sempre junto com o Windows.** A pedido do dono. Muda a regra de 25/12: quem nunca escolheu também segue o idioma em que o Windows aparece. A escolha feita em Configurações continua valendo mais.

**28/12/2026, a aba Otimizar.** A pedido do dono. Ajustes do Windows com interruptor, um botão para os recomendados e volta exata. O valor antigo vai para o disco antes da mudança e cada item é relido depois. O que é do PC inteiro passa por uma segunda cópia do Lastro com o Sim do Windows, que só aceita nomes da lista fixa e números: nenhuma chave nem texto livre. Aplicativos do Windows só saem um a um, marcados pela pessoa, de uma lista fixa. Regras, itens e o que fica de fora em `docs/OTIMIZACOES.md`. Foi provado na Área Restrita: ligar tudo, desfazer tudo e ficar idêntico.

**28/12/2026, configuração inicial.** Só aparece em instalação nova. Cada passo já vem com uma escolha pronta, vale na hora e pode ser pulado. O comando das ventoinhas nunca é ligado por ela.

**28/12/2026, o painel de jogos.** A pedido do dono. Junta num lugar o que já existia (números por cima do jogo, medições, regras por programa, partidas) e soma o que faltava: hertz da tela, ajustes de jogo do Windows e o teste do controle. O controle é lido pelo XInput e, nas outras marcas, pela interface de joystick do Windows; nada é instalado e nada entra no jogo. A folga é o maior desvio das alavancas soltas, comparado com a zona morta que a Microsoft recomenda. O agendamento pela placa de vídeo só tem um botão para o Windows: o registro não diz com certeza se ele está ligado.

**28/12/2026, procurar programas e drivers sozinho.** A pedido do dono. Ligado por padrão, uma vez por semana, com intervalo de um dia a um mês ou nunca. O ícone da bandeja decide a hora: dez minutos depois de abrir, sem tela cheia, sem bloqueio e só depois da configuração inicial. Quem procura é o próprio aplicativo, sem janela, em prioridade baixa e sem administrador (`--procurar-novidades`). Ele não instala, não baixa driver e não aceita termos. O resultado fica no perfil da pessoa, em `procura.json`, e a tela já abre com ele; o que mudou de versão desde então sai da lista. Sem resposta, tenta no dia seguinte, e o aviso velho não se repete.

**28/12/2026, download e upload na barra de tarefas.** A pedido do dono. O mesmo anel das temperaturas, com escala logarítmica cheia em 1000 Mbps, porque a internet de casa vai de 1 a 1000. A largura do número é fixa, para os vizinhos não andarem.

**28/12/2026, Jogos e Otimizar mais simples.** A pedido do dono. O botão Otimizar mostra antes do clique tudo o que vai ligar, com nomes que dizem o resultado e não o mecanismo. O painel de jogos virou números grandes e um desenho do que aparece no jogo; ajuste por ajuste, medição e regras ficam fechados em Avançado. "Firmware", "winget" e "overlay" saíram das telas: a ventoinha está "no automático". Os comandos de terminal não mudaram.

**28/12/2026, um formato só para as chaves.** A pedido do dono. O nome diz a ação; embaixo, o que acontece "Ligado" e o que acontece "Desligado", com a linha de agora em destaque. Toda chave do aplicativo escreve o próprio estado ao lado. Três ajustes que o Windows já traz ligados não desligavam, porque "desligado" era o valor de fábrica; agora cada um tem o seu valor de desligado, e o valor de antes também é lembrado ao desligar. Se o Windows recusar, o motivo aparece na linha da chave.

**28/12/2026, desinstalar pela aba Programas.** A pedido do dono. O Lastro abre o desinstalador do próprio programa, um por vez e depois de uma pergunta, e não apaga pasta nem registro de ninguém. "Desinstalado" só aparece quando o programa sai da lista do Windows. O desinstalador nunca é aberto de dentro da pasta do programa, senão o Windows não a deixa apagar. O tamanho é o que o programa informa; sem isso, é a soma da pasta dele; sem os dois, "Não informado".

**28/12/2026, a ordem na barra de tarefas.** A pedido do dono. Internet primeiro, depois o resto. Todo item tem o número em cima e a unidade ou o nome embaixo, na mesma largura. Sem espaço, as baterias saem primeiro.

**28/12/2026, histórico com defeito não para mais o Lastro.** Antes, um arquivo corrompido derrubava o serviço até ele não voltar, e sem serviço não há temperatura nem ventoinha comandada. Agora o arquivo ruim vai para uma pasta `historico-com-defeito-<data>` ao lado, nunca é apagado, e volta a cópia de segurança mais nova que passar na verificação. Sem cópia boa, começa um histórico vazio. Se o defeito só aparece em uso, uma anotação faz a próxima abertura conferir o arquivo inteiro. Só vale para arquivo corrompido: disco ausente ou sem permissão continua sendo erro.

**28/12/2026, o leitor de sensores volta mais cedo.** Se ele cair com o serviço de pé, o ícone da bandeja pede a tarefa que o abre, sem esperar o minuto do agendamento. Num PC em que ele não abre, os pedidos vão ficando mais raros, até um por hora. Fechar o Lastro por completo continua valendo: com o serviço parado, nada é aberto.

**28/12/2026, um robô que tenta quebrar o Lastro.** `tools/bancada/quebrar.ps1` só roda no Windows descartável: aperta todos os controles, estraga cada arquivo de ajustes, corrompe o histórico e derruba os processos. Achou a configuração inicial que não abria no modo completo e três telas que caíam com arquivo estragado. Compilar antes para o processador foi medido e não entrou: a janela abriu em 0,94 s contra 0,96 s, e o pacote crescia 2,4 MB.

**28/12/2026, ventoinhas em placas que ninguém provou.** A pedido do dono, que mandou deixar funcionando e já ligado, com jeito fácil de desligar. Muda a regra de só comandar a placa conferida e a de nunca ligar o comando sem a pessoa pedir. Em troca, toda ventoinha de placa não provada passa por uma conferência: segura uma velocidade por nove segundos, sobe 35 pontos e a rotação tem de acompanhar. Sem resposta, sem medidor ou com o PC quente, ela volta para a placa e não é tentada de novo sozinha. O estado em que a BIOS deixou cada canal vai ao disco antes do primeiro comando, e o vigia usa essa anotação para devolver. Não entram: o NCT6683D, o NCT6686D e o NCT6687D fora da MSI, porque não há devolução documentada; e notebooks, onde quem manda é o firmware do fabricante. O modo Padrão conta a curva a partir do limite de cada peça: a tabela da AMD, o valor que o próprio processador Intel informa e o que a placa GeForce informa. Sem limite conhecido, vale 90 °C.

**28/12/2026, ventoinhas de notebook comandadas pelo Lastro.** A pedido do dono. Muda a regra de deixar o notebook sempre no comando. Só entra família com jeito conhecido de comandar e de devolver: ThinkPad pelo controlador embutido, Legion e LOQ, Predator e Nitro, OMEN e Victus, Alienware e Dell G, MSI pelo WMI do fabricante, ROG e TUF pelo driver da ASUS, e dez modelos Dell pelos degraus do firmware. Nenhuma foi conferida num aparelho igual: vale a mesma conferência das placas-mãe, e o firmware precisa responder como esperado antes do primeiro comando. Quem devolve não depende de lembrar o que pediu. O nível parado nunca é usado. Nos ASUS a curva enviada sobe a 100 % sozinha se tudo no Windows parar. O Padrão de notebook é mais quieto no frio, porque a ventoinha é pequena e fica perto da pessoa. Placa de vídeo dormindo conta como fria e não tira a ventoinha do Lastro. Modelo sem jeito conhecido mostra o que dá para ler e o motivo.

**28/12/2026, bateria de qualquer mouse sem fio.** A pedido do dono. Cada marca tem o próprio formato; o Lastro pergunta só às conhecidas, pela marca e pelo modelo, e nunca manda mensagem a aparelho desconhecido. Mouse sem fio sem resposta aparece com um traço e o motivo. A pergunta de rotina sai a cada 2 minutos e só com alguém usando o PC, para não gastar a bateria.

**28/12/2026, avisos de bateria.** A pedido do dono. Um aviso ao chegar em 15 % e um ao encher, para mouse, teclado, fone e controle. O de pouca só volta depois de a carga passar de 20 % ou de o aparelho ir para o carregador; o de cheia, só depois de ter caído a 95 % ou menos. Leitura velha não avisa. Só diz que está carregando quando o aparelho diz.

**29/12/2026, instruções em dia.** A pedido do dono. `AGENTS.md`, `CONTRIBUTING.md` e os documentos do plano ainda proibiam driver, mandavam seguir o roteiro das primeiras fases e descreviam telas que não existem mais. Roteiro, produto, telas e sistema visual antigos viraram história. A regra do driver passa a dizer o que já valia: só o PawnIO, opcional, e em notebook o driver do fabricante que já está nele. Prova é do que mudou, não de tudo a cada versão. Nenhum código mudou.

**02/01/2027, temperatura no overlay e baterias Logitech.** Um usuário avisou que a temperatura do processador não aparecia direito no overlay, que o MX Keys e o MX Master não apareciam nas baterias e que apareciam aparelhos que não são de entrada nem de som. O overlay jogava fora leitura com mais de 6 s, e o serviço e as telas aceitam até 9 s; também não usava o sensor da placa-mãe quando o do processador falhava, apagava o número a cada resposta perdida e ignorava o Fahrenheit. Agora segue a regra das telas, e uma resposta perdida não apaga o número por até 6 s. No Bluetooth o Windows escreve o fabricante de outro jeito no caminho (`VID&02046D`), e o Lastro só procurava o do receptor e do cabo. Quem dormia na primeira procura só era chamado de novo meia hora depois; agora os lugares vazios do receptor são chamados a cada pergunta de rotina. Celular, relógio e computador por Bluetooth saem da lista. Não há MX no PC de referência: o HID++ foi provado com aparelhos simulados.
