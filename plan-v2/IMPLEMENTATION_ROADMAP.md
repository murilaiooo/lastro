# Roteiro de implementação

> **Histórico, não é regra.** Roteiro das primeiras fases, de dezembro de 2026. O que fazer agora vem do pedido do dono e das issues abertas; o que mudou está no [DECISION_LOG](DECISION_LOG.md).

Era a fonte de verdade sobre ordem, portões e o que pode andar em paralelo. O risco maior vem primeiro. Uma fase só começa quando os portões da anterior passaram, com o resultado escrito em `docs/resultados/fase-N.md`.

**Núcleo:** fases 0, 1A, 1B e 2. **Avançado:** 3 e 4. **Futuro:** 5. O produto é completo em si ao fim da fase 2.

Os tamanhos são relativos (P, M, G). Estimativa de calendário sem código escrito seria invenção.

## Autorização

O dono aprovou começar depois da revisão. Isso cobre código, compilação, pacotes do projeto e sondas sem elevação. **Precisam de pedido próprio**: instalar serviço, qualquer elevação, criar pasta protegida, gerar carga, abrir jogos, transferências grandes, reiniciar ou suspender o PC.

---

## Fase 0: provas

**Objetivo.** Descobrir cedo o que pode derrubar o plano. **Escopo.** Sondas e um protótipo do gráfico. Nada instalado. **Dependências:** nenhuma.

**0A, sem elevação**

| Prova | Pergunta | Aprova | Se reprovar |
| --- | --- | --- | --- |
| P1 EMI | O contador é consistente com a potência? Perde voltas sem leitura? | ±3% em 30 min de uso normal. Com lacuna > 131.072 J, perda medida e documentada | Lacuna longa vira "pelo menos" (já previsto) |
| P2 NVML | Consistente em repouso? Ler aumenta o consumo? Quanto demora? | ±5% em repouso, ≤ 0,5 W a mais, p99 ≤ 5 ms | Cadência de 5 a 10 s. Contador pior que a potência: usar potência integrada |
| P3 Commit | Quanto custa `FULL` a cada 2 s neste NVMe, com a carga completa de escrita? | p99 ≤ 25 ms em 24 h, ≤ 350 MB por dia | Plano B do arquivo circular |
| P4 Banco | 10 anos respondem no prazo, com ranking de apps? | Orçamento de consultas | Revisar chaves antes de existir dado real |
| P5 Régua | O controle anda a 144 Hz? Fonte nítida no monitor? | Orçamento de quadro. Dono aprova a nitidez | ScottPlot por baixo da mesma API. Segoe UI |
| P6 Direção | A régua explica uma queda mais rápido que uma lista? | 5 casos na régua e 5 na lista, ordem sorteada, cronometrados. Régua mais rápida em ≥ 4 e sem mais erros | Rever o design antes da 1B |
| P7 Disco e NVMe | Contador por disco sem acordar o HDD? | Sem acordar em 1 h | Só discos SSD |

**0B, com elevação, depois de um pedido próprio**

| Prova | Aprova | Se reprovar |
| --- | --- | --- |
| P8 Serviço LocalService temporário, **com o token final** (privilégios cortados, SID de serviço), na sessão 0. Testa em separado: EMI, NVML, NVMe, Event Log, lista de processos, identidade, `GPU Engine`, contador de disco | EMI, NVML, Event Log e lista leem. Identidade vem do agente, como previsto | Fonte problemática passa ao agente, com menos cobertura |
| P9 Mesmo serviço recebe `Kernel-Network` | 100 MB com PID e bytes certos | Performance Log Users. Depois, Fase 3 cancelada |

**Componentes:** `tools/probes`, `Lastro.Core` (contadores e relógio), protótipo do gráfico. **Tarefas:** uma por prova, mais o relatório. **Decisões técnicas em aberto:** arquivo circular, biblioteca do gráfico, origem de cada fonte. **Riscos:** P8 e P5. **Testes:** os da tabela, mais unidade em contadores. **Aceite:** cada prova aprovada ou com o plano B escrito. **Entregas:** sondas, relatório com números, decisões atualizadas. **Reversão:** apagar a pasta. 0B tem script de remoção, conferido. **Avança se:** P1 a P4 resolvidas e P8 aprovada. P5 e P6 bloqueiam a 1B. P9 só bloqueia a Fase 3.

---

## Fase 1A: gravador ligado

**Objetivo.** Começar a gravar o quanto antes. Cada semana sem gravador é uma queda que se perde. **Escopo:** coleta, banco, importação do Windows, agente mínimo, pergunta, backup e instalador. **Sem gráficos:** o incidente sai em uma página HTML simples. **Dependências:** P1 a P4 e P8.

| Tarefa | Tam. | Trilha | Depende |
| --- | --- | --- | --- |
| 1.0 **Contratos:** `schema_v1.sql` (pronto), tipos C# de `ISource` e `Reading`, mensagens do pipe, API do gráfico, com R35 | M | | |
| 1.1 Escritor, migração, banco de amostra | M | A | 1.0 |
| 1.2 Laço e fontes: EMI, NVML, rede, disco, memória, processos | G | B | 1.0 |
| 1.3 Partição do tempo, rollups, segmentos, lacunas, épocas | G | A | 1.1 |
| 1.4 Event Log: importação, marcador, ocorrências, mudanças, entorno | M | B | 1.1 |
| 1.5 Serviço e pipe | M | A | 1.1 |
| 1.6 Agente: entrada, foco, bloqueio, identidade, bandeja, pergunta, aviso de gravador morto, janela simples com marcar privado, apagar, fazer backup e restaurar | M | C | 1.5 |
| 1.7 Contexto do incidente e página HTML exportável | M | B | 1.3, 1.4 |
| 1.8 Backup, restauração, corrupção | M | A | 1.3 |
| 1.9 Instalador, ACL, remoção | M | C | 1.5, 1.6 |
| 1.9b 72 h de duração e custo do serviço e do agente | M | | tudo |

**Componentes:** todos, menos `Lastro.App`. **Decisões técnicas:** commit de 2 s, linhas largas, sem AOT. **Riscos:** exatidão do tempo em quedas e suspensão, contas e permissões reais. **Testes obrigatórios:** R01, R02, R04 a R06, R09, R11, R14 a R18, R19 (serviço e agente), R21 a R23, R27, R28, R32, R33, R35. **Aceite:** todos. Antes de instalar, o dono é avisado de que o efeito em jogo só será medido na 1B. **Entregas:** instalador, guia curto, relatório. **Reversão:** desinstalar mantendo dados. Volta de versão em [DATABASE_DESIGN.md](DATABASE_DESIGN.md). **Avança se:** 7 dias com cobertura ≥ 99% do tempo ligado.

## Fase 1B: Registro

**Objetivo.** Ver e entender, em segundos, os dados que já estão sendo gravados. **Escopo:** controle de gráfico, tela Registro, Configurações. **Dependências:** 1A instalada, P5 e P6.

| Tarefa | Tam. | Depende |
| --- | --- | --- |
| 1.10 Controle de gráfico completo, com automação e teclado | G | 1.0 |
| 1.11 Registro: régua, trilhas, seleção, tabela, inspetor | G | 1.10 |
| 1.12 Estado incidente e primeira abertura | M | 1.11 |
| 1.13 Configurações: fontes, privados, backup, apagar | M | 1.11 |
| 1.14 72 h de duração, jogo, auditoria de fase | M | tudo |

**Componentes:** `Lastro.Chart`, `Lastro.App`. **Decisões técnicas:** redesenho separado de cursor e séries, limite de 1 quadro por segundo em jogo. **Riscos:** tamanho do trabalho do gráfico. **Testes obrigatórios:** R03, R19 (interface), R20, R24 a R26, mais regressão da 1A. **Aceite:** todos, mais uma semana de uso real sem intervenção. **Entregas:** aplicativo com Registro, capturas, relatório. **Reversão:** a interface sai sem tocar no gravador. **Avança se:** nenhum motivo de reprovação aberto.

## Fase 2: entender

**Objetivo.** Comparar, resumir e dar custo. **Escopo:** sessões, comparação, Resumo, Máquina sem deriva, espaço livre e "dias até encher", "ligado sem ninguém", tarifa, faixa da tomada, "desde quando estava bom", dossiê. **Dependências:** 1B e 14 dias de dados.

| Tarefa | Tam. | Trilha | Depende |
| --- | --- | --- | --- |
| 2.1 Regras de sessão e edição | M | A | |
| 2.2 Equivalência e comparação | M | A | 2.1 |
| 2.3 Tarifa e faixa da tomada | M | B | |
| 2.4 Tela Sessões | M | C | 2.2 |
| 2.5 Tela Máquina, espaço e dossiê | M | C | |
| 2.6 Resumo e frases | M | B | 2.1, 2.3 |
| 2.7 Contagem local de uso das telas, para a regra de corte | P | C | |
| 2.8 14 dias de duração e segundo jogo | M | | tudo |

**Componentes:** `Lastro.Core` (regras), `Lastro.App` (três telas). **Decisões técnicas:** resumo da sessão calculado ao fechar, porque o bruto expira. **Riscos:** regras que não batem com o uso real, conclusões demais. **Testes:** R07a, R08, R12, R13, R20 com dois jogos, R29, R34, mais regressão. **Aceite:** todos, e o dono lê 2 resumos e não encontra número errado. **Entregas:** versão 1.0. **Reversão:** sessões e frases são derivadas e podem ser refeitas. **Avança se:** 30 dias de uso e lista do que o dono abriu.

## Fase 3: rede por aplicativo

**Estado em 13/12/2026.** P0 instalada na 1.2.0. P9 passou, elevada e na conta do serviço. R10 pendente. Ver `docs/resultados/rede-p0.md`.

**Objetivo.** Dizer qual app usou a rede e fechar a conta com a placa. **Escopo:** duas sessões ETW, atribuição, resíduo, túnel, VM, processos curtos. **Dependências:** P9 aprovada e Fase 2. **Componentes:** `Lastro.Sources.Etw`, colunas de rede em `app_min`.

**Tarefas em ordem:** consumidor e perdas, tabela pré-alocada, vida dos processos, classificação, resíduo, tela. **Decisão técnica:** TraceEvent ou P/Invoke, pela alocação medida. **Riscos:** perda em velocidade alta, conflito com outro monitor de rede, conta dupla em túnel.

**Testes, 5 rodadas cada, com um segundo PC na rede:** 1) conta e privilégio, 2) 100 mil datagramas e 1 GB TCP em v4 e v6, 3) 100, 500 e 940 Mbit/s, 4) consumidor parado por 1, 2 e 5 s, 5) 1.000 processos de 50 a 500 ms, 6) 500 MB por loopback, SMB, WSL, VPN e QUIC, 7) com outro monitor de rede ativo, 8) 20 mortes do coletor, 9) 72 h.

**Aceite:** R10 e orçamento. **Entregas:** versão 1.1, relatório dos 9 testes. **Reversão:** desligar a fonte. As colunas ficam `NULL`. **Avança se:** 14 dias com resíduo explicado. **Cancela se:** exigir LocalSystem ou driver.

## Fase 4: padrões longos

**Objetivo.** Dizer algo que só a história longa permite. **Escopo:** deriva térmica, padrões de falha, app diferente do normal. **Dependências:** ≥ 60 dias para deriva e app. Para padrões de falha, a tela mostra contagem desde a Fase 2 e o teste roda a partir do 5º evento com contexto. Uma afirmação deve exigir dezenas deles.

**Tarefas, independentes:** 4.1 deriva, 4.2 exposição e teste, 4.3 app contra os próprios 30 dias. **Componentes:** `Lastro.Core`, Máquina, Resumo. **Decisões técnicas:** regras com versão e chave própria. **Riscos:** alarme falso, estação do ano, poucos eventos para sempre. **Testes:** R30, R31. **Aceite:** os limites, e zero frase causal. **Entregas:** versão 1.2, curva de poder publicada. **Reversão:** desligar a regra. **Avança se:** 60 dias sem alerta falso confirmado.

## Fase 5: opcional

Cada item é um projeto separado, com aprovação e portão próprios:

| Item | Portão |
| --- | --- |
| FPS por sessão com PresentMon | Dono aceita a elevação. Protocolo de jogo passa |
| Medidor de tomada e calibração | Existe medidor. R07b |
| Parcela de energia por app | O dono sente falta depois de 30 dias de uso. Fecha com o total |
| Temperatura da CPU | Fonte que já exista no PC, sem driver novo |
| Tokens por segundo da IA local | Sem guardar texto |
| Importar outro banco | Precisou de verdade. Arquivo lido fora do serviço |
| Assinatura, distribuição, inglês | Outra pessoa vai usar |

## Manutenção

Trocar de .NET antes de 14/11/2028. Depois de cada atualização grande do Windows, rodar o grupo de máquina real. Depois de trocar peça, conferir se a época nova abriu. Aplicar a regra de corte a cada 90 dias.
