# Produto

> **Histórico, não é regra.** Produto como foi pensado para um PC só, antes do app público. O que o Lastro faz hoje está no [README](../README.pt-BR.md), e as mudanças no [DECISION_LOG](DECISION_LOG.md).

Era a fonte de verdade sobre o que o aplicativo faz, o que não faz e em que ordem. Nome de trabalho: **Lastro**.

## Para quem e para quê

Uma pessoa, um PC, uso contínuo por anos. O PC de referência perde energia sem aviso cerca de uma vez a cada dez dias, e o Windows não guarda o motivo (ENVIRONMENT.md). Esse é o problema que o primeiro lançamento resolve.

Frase do produto: **o gravador de voo e o histórico do seu PC.** Ele responde perguntas sobre o tempo. Ele não é um painel de medidores ao vivo.

## Perguntas que ele responde, por ordem de valor

| Frequência | Pergunta | Onde |
| --- | --- | --- |
| Todo dia, em segundos | Está tudo normal? O que está usando o PC? | Bandeja, Registro |
| Umas 3 vezes por mês | Por que ele desligou? O que estava acontecendo? | Registro, no momento do evento |
| Toda semana | O que aconteceu nesta semana e quanto custou deixar ligado? | Resumo |
| Toda semana | Por que ficou lento ou quente às 21h? | Arrastar no Registro |
| 2 a 4 vezes por mês | Aquele driver piorou o jogo? | Sessões, comparar |
| Uma vez por ano | Alguma peça está se degradando? Consigo provar? | Máquina, dossiê |

## Decisão sobre cada ideia do pedido

| Ideia | Decisão | Fase | Motivo |
| --- | --- | --- | --- |
| System Flight Recorder | Núcleo | 1 | Problema real e sem substituto instalado |
| System Change Tracking | Núcleo | 1 | Toda comparação depende dele |
| Data Quality Monitor | Núcleo, sem página própria | 1 | Cobertura aparece em cada número. O detalhe fica em Configurações |
| Activity Timeline | Núcleo, mínimo | 1 | Ativo, sem entrada, bloqueado, sem sessão. Sem categorias de produtividade |
| Energy Efficiency | Núcleo, como energia medida e custo de deixar ligado | 1 e 2 | "Eficiência" sem FPS ou trabalho útil não tem denominador. Por isso não existe nota de eficiência |
| Session Comparison | Núcleo | 2 | Precisa de histórico e de regras de equivalência |
| Personal System Report | Uma página semanal | 2 | Diário e anual viram intervalos no Registro. Sem PDF: HTML imprimível e CSV |
| Hardware Baseline | Depois | 4 | Exige pelo menos 60 dias de dados. A coleta começa no primeiro dia |
| Resource Fingerprints | Depois, só uma forma | 4 | "Este app está diferente dos últimos 30 dias dele". Nada além disso |

## Acrescentado pela auditoria

1. **"O que você viu?"** Uma pergunta depois de um desligamento inesperado: apagou de vez, travou e eu desliguei, faltou luz, não sei. Nenhum sensor separa esses casos, e a pessoa responde em dois segundos.
2. **Dia zero útil.** Importa cerca de 100 dias do Event Log na instalação. Tudo entra marcado "importado, sem contexto de sensores".
3. **"Desde quando estava bom".** A pessoa escolhe uma data boa e vê cada mudança de driver, BIOS, Windows, dispositivo e limite de potência desde então.
4. **Padrões por exposição.** "7 de 10 quedas acima de 100 W na GPU, onde o PC passa 12% do tempo" (exemplo). Contagem sozinha engana. No ritmo atual de quedas, o normal é a tela dizer "poucos casos" por muitos meses.
5. **Gravador que avisa quando morre.** Se o serviço parar e não voltar, o agente diz. Um gravador parado em silêncio é pior que nenhum.
6. **Espaço em disco no tempo.** Espaço livre por volume e "dias até encher" quando a tendência for clara.
7. **Custo de deixar ligado.** Energia de CPU e GPU sem ninguém usando e sem download, render ou IA em andamento.
8. **Dossiê de evidências.** Datas, condições, saúde dos discos, mudanças e lacunas, em página imprimível para garantia ou assistência. Sem diagnóstico.

## Removido

| O que saiu | Motivo |
| --- | --- |
| Mapa de calor | A régua já mostra o mesmo, sem outra leitura |
| Categorias de produtividade | Julga a pessoa e pede manutenção eterna |
| Relatório diário e anual, PDF | Viram intervalo no Registro e HTML imprimível |
| Sondas de latência | Geram tráfego e quebram a regra de não usar a rede |
| Lista de conexões | Sensível, e outros programas já fazem |
| Projeção anual de custo | Multiplica uma faixa larga por 52 |
| Nota única de estabilidade ou eficiência | Esconde o motivo |
| 11 rotas de navegação | Viraram 4 |
| Importar outro banco, na v1 | Obriga o serviço a abrir arquivo estranho |

## Adiado

| Item | Quando | Condição |
| --- | --- | --- |
| Rede por aplicativo | Fase 3 | Outros programas já guardam isso. O ganho é cruzar com sessões |
| Deriva térmica | Fase 4 | Pelo menos 60 dias de dados |
| Padrões de falha | Contagem na Fase 2, teste na Fase 4 | Afirmar algo deve exigir dezenas de eventos. Pode nunca acontecer |
| Parcela de energia por aplicativo e calibração da tomada | Fase 5 | Só se o dono sentir falta, ou tiver medidor |
| FPS e frametime | Fase 5 | Opt-in por sessão |
| Temperatura da CPU | Fase 5 | Só por fonte que já exista no PC. Ver [SECURITY_MODEL.md](SECURITY_MODEL.md) |

## Limites que o produto declara

- O gravador lê a cada 2 s. Um corte da fonte dura milissegundos. Ele estreita as circunstâncias e pode **nunca** apontar a causa. Os testes de fonte, cabos, memória e overclock continuam necessários.
- "CPU + GPU" não é o PC inteiro. A tomada é sempre uma faixa estimada até haver leituras de um medidor.
- Sem FPS, o produto nunca diz que um jogo ficou mais rápido ou mais lento.

## Primeira versão que vale instalar (fim da Fase 1A)

Sem gráficos, para começar a gravar logo. Importação do Event Log, gravador contínuo (energia, carga, temperatura de GPU e NVMe, RAM, disco, rede física), tempo de uso, tempo e CPU por aplicativo, "O que você viu?", registro de mudanças, bandeja, backup verificado e uma página do incidente para ler ou mandar à assistência. A tela Registro vem em seguida, na 1B, já com dados reais.

## Experiência ao longo do tempo

| Momento | O que a pessoa vê |
| --- | --- |
| Primeiro minuto | "90 dias, 100 partidas, 2 desligamentos inesperados", vindos do Windows, com a régua já ao vivo |
| Primeira semana | Registro completo. Resumo aparece no primeiro domingo com cobertura suficiente |
| 30 dias | Primeiras comparações entre sessões. Custo de deixar ligado contra a mediana |
| 1 ano | Ano contra ano no mesmo Registro. Trocas de peça marcam capítulos |
| 3 anos ou mais | As mesmas quatro telas. O detalhe por minuto do PC continua disponível |

## Regra de corte

Depois de 90 dias, sai do produto toda aba aberta menos de 3 vezes, exceto as que servem a incidente ou falha de hardware. A contagem fica só no PC.
