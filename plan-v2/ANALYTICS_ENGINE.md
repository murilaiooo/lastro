# Cálculos e regras

Fonte de verdade sobre fórmulas, limiares e frases automáticas. Tudo aqui vive em `Lastro.Core`, sem Windows e sem banco, e tem teste com valor esperado. Cada regra tem número de versão.

## Contadores

Para leituras `c₀, c₁` no mesmo segmento: `Δ = c₁ − c₀`. `P_máx` é 400 W na CPU e 1,5 vezes o maior limite informado pela NVML na GPU, guardado na época. É uma trava contra valor absurdo, não uma estimativa de consumo. O segmento termina quando `c₁ < c₀`, na partida, na volta da suspensão, no reinício do driver de vídeo (eventos 4101, 153) ou quando `Δ > 1,1 · P_máx · Δt`. Sem essas regras, um contador que zera e cresce de novo durante uma lacuna passaria por normal. `Δt` da CPU é o carimbo do próprio EMI. `Wh_CPU = ΔpWh / 10¹²`. `Wh_GPU = ΔmJ / 3,6×10⁶`. `W = 3600 · Wh / s`.

**Delta normal** (até 2,5 vezes a cadência): é repartido entre os minutos que toca, em proporção ao tempo, com arredondamento pelo maior resto, para a soma em inteiros fechar.

**Delta de lacuna** (maior que isso): vira uma linha em `bulk_delta`. O total é conhecido, a distribuição não.

- `Energia do período = Σ minutos + Σ bulk contido nele`. Bulk que só cruza a borda do período entra como faixa `[0, E_bulk]`.
- `Potência média = Σ minutos ÷ cobertura`. Bulk **nunca** entra em média, senão a potência sai inflada.
- A lacuna continua hachurada no gráfico.

Exceção: se a lacuna da CPU passar de `65.536 J / P_máx` (164 s), o valor é limite inferior e a tela escreve "pelo menos", até a Fase 0 provar que o contador não se perde.

Integral por trapézio só quando não houver contador, e só entre amostras instantâneas com intervalo ≤ 2,5 vezes a cadência.

## Partição do tempo

`ligado + suspenso + desligado + desconhecido + ajuste do relógio = período`, exato em milissegundos. O ajuste é a diferença, com sinal, entre a hora civil e o relógio do PC dentro de cada partida. Normalmente são poucos segundos por dia. Acima de 1 min no período, a tela o mostra.

- Na mesma partida: `ligado = Δ tempo sem suspensão`. `suspenso = Δ tempo de interrupção − ligado`.
- **Desligado confirmado**: do registro de desligamento limpo até a próxima partida.
- Parada suja, com sinal de vida do Lastro: `início = maior(última linha gravada, hora do 6008)`. O 6008 guarda a última marca periódica do Windows e costuma ser **mais antigo** que o nosso sinal. Se vence a nossa linha, **desconhecido** é `[início, menor(início + 4 s, próxima partida)]`. Se vence o 6008, porque o Lastro já tinha parado, tudo até a próxima partida é desconhecido. **Desligado inferido** é daí até a próxima partida.
- Parada suja importada, sem sinal do Lastro: tudo entre o 6008 e a próxima partida é desconhecido.
- Dentro de ligado: `entrada ativa + provavelmente presente + sem entrada + bloqueado + sem sessão + agente sem sinal = ligado`.
- Jogo, mídia, carga e tela desligada são camadas sobrepostas. Nunca entram na soma.

## Energia na tomada

`E = a·T_ligado + b·E_cpu + c·E_gpu + s·T_suspenso + o·T_desligado`

| Coeficiente | Central | Faixa | Cobre |
| --- | --- | --- | --- |
| a | 40 W | 25 a 65 | placa, RAM, discos, ventoinhas, perda fixa da fonte |
| b | 1,25 | 1,05 a 1,50 | fonte, reguladores, erro do contador, RAM correlacionada |
| c | 1,12 | 1,00 a 1,25 | fonte, erro do contador |
| s | 3 W | 1 a 8 | suspensão |
| o | 1,5 W | 0,3 a 5 | desligado na tomada |

Valores de julgamento, não medidos neste PC. Só a torre. Monitores são itens digitados à parte.

- **Sem calibração**: a faixa usa todos os mínimos e depois todos os máximos. A tela mostra a faixa, nunca só o centro, com "estimado, sem calibração".
- O modelo é linear. Por isso o banco guarda os insumos em cada minuto, e a história inteira pode ser recalculada com coeficientes novos.
- Tempo desconhecido não entra, e a tela diz quanto ficou de fora.
- Tempo ligado sem leitura de CPU ou GPU **não vale zero**: soma a faixa `[P_mín, P_máx] · T_sem_leitura` de cada peça, com `T_sem_leitura = ligado − cobertura − tempo com bulk`. Nos totais, tempo com `bulk_delta` conta como coberto, e com `lower_bound` a faixa é `[E_bulk, P_máx·T]`. Com cobertura conjunta abaixo de 95%, a tela mostra "cobertura insuficiente" no lugar do total.

**Calibração com leituras de um medidor barato (Fase 5, só se houver medidor).** Para cada par de leituras `i`, `g_i = [T, E_cpu, E_gpu, T_s, T_o]` e `y_i` em Wh:

`Σ = (Σ₀⁻¹ + GᵀR⁻¹G)⁻¹`, `θ = Σ(Σ₀⁻¹θ₀ + GᵀR⁻¹y)`

`Σ₀` é diagonal com `u = (máx − mín)/√12`. `R` usa `u = resolução/√6` por par. Aceita a calibração com pelo menos 3 regimes contrastantes (repouso, CPU, GPU), 1 kWh por par e 3 leituras reservadas que caiam dentro de ±2u, com `u/E ≤ 5%`. `u_ganho` vem da especificação do medidor (2% se ela não disser) e `r_j` é o resíduo aleatório de cada par. Incerteza do período: `u² = gᵀΣg + (u_ganho·E)² + Σr_j²`, somando `g` **antes**. Incertezas diárias nunca se somam em quadratura, porque o erro sistemático não diminui com os dias. Trocar fonte, CPU ou GPU encerra a validade.

## Custo

`custo = Σ_janela E_janela · tarifa_janela`. A tarifa é uma lista de vigências. Cada vigência tem preço único ou faixas por dia da semana e hora, mais feriados digitados. Delta sem distribuição conhecida que cruza faixas vira intervalo `[E·mín, E·máx]`. Arredonda só na tela.

Demanda (US$/kW), se o plano tiver, aparece separada: "até US$ X, se o PC estava ligado na sua hora de pico". Depende da casa inteira e nunca entra no total. Nenhuma tarifa vem embutida.

## Ligado sem ninguém

`E8 = Σ away_both_mj` dos minutos que **não** se sobrepõem a sessão de jogo, IA ou download. Precisa de cobertura conjunta ≥ 80% desses minutos.

## Parcela de energia por aplicativo (Fase 5)

`E_app = Σ_núcleo ΔE_núcleo · (t_app / t_ocupado)`. Sem tempo por núcleo, usa a fração do tempo total de CPU e confiança menor. `E_pacote − ΣE_núcleo` é "compartilhado". GPU: `max(0, E_gpu − P_repouso·Δt) · fração do motor`, com as frações normalizadas quando passam de 100%. A lista sempre fecha com E1 + E3, com as linhas "compartilhado" e "não atribuído".

## Resíduo de rede (Fase 3)

Por direção: `resíduo = octetos da placa − Σ bytes úteis − pacotes × cabeçalho − parcela conhecida de VM e túnel`. Usa a contagem real de pacotes. Referência: TCP IPv4 3,70%, com timestamps 4,56%, IPv6 5,14%, UDP IPv4 2,85%. O resíduo nunca é rateado entre apps.

## Sessões

| Tipo | Começa | Junta pausas de até | Termina |
| --- | --- | --- | --- |
| Jogo | App da lista de jogos em primeiro plano por ≥ 5 min | 10 min | Saída, partida ou suspensão |
| IA local | App da lista com GPU ≥ 30% por ≥ 60 s | 5 min | 5 min abaixo de 10% |
| Download | Recebido ≥ 20 Mbit/s por ≥ 3 min | 2 min | Abaixo de 5 Mbit/s por 2 min |
| Salva pela pessoa | Intervalo selecionado | | |

Falta de entrada não encerra jogo, vídeo nem IA. Sessões de tipos diferentes podem se sobrepor. Como se sobrepõem, as energias de sessões nunca são somadas entre si. Edição da pessoa vence a regra e sobrevive ao reprocessamento.

## Comparação

Duas sessões são equivalentes quando **todas** valem: mesmo app e tipo, ≥ 15 min depois de tirar os 5 primeiros, cobertura ≥ 90% em cada métrica mostrada, mesmo modo de vídeo e limite de potência, mediana da potência da GPU dentro de ±10%, nenhuma outra tarefa pesada em mais de 10% do tempo. Se a potência é o que está em teste, o critério vira uso da GPU dentro de ±10 pontos.

A mudança de versão é a **variável**, não um defeito. Não equivalente: os gráficos aparecem, a conclusão não.

Métricas sem cobertura em jogo, como E/S por app, não entram no critério de cobertura nem na comparação.

**Conclusão.** Cada tipo de sessão tem uma medida principal, escolhida antes de olhar os dados: temperatura **corrigida** da GPU em jogo, energia por hora em IA local. A correção é `T − β·(P − P_ref) − ambiente`, com `β` ajustado na época anterior à mudança. Sem ela, 10% a mais de potência já valem cerca de 3 °C e a culpa cairia no driver. O ambiente só é confiável depois da Fase 4. Até lá, a comparação de temperatura mostra gráficos e diferença, com "sem conclusão: a temperatura do quarto não é medida". Exige ≥ 5 sessões equivalentes de cada lado, teste exato de permutação com p < 0,01, diferença maior que o efeito mínimo (2 °C, 5% de energia) e nenhuma outra mudança registrada no meio. Mostra a diferença de Hodges-Lehmann com intervalo. As outras medidas aparecem como descrição, sem conclusão.

Com menos de 5 de um lado: "Faltam 3 sessões para concluir". A frase nunca diz "melhor desempenho" sem dados de FPS.

## Contexto de um incidente

Janelas de 10 min, 2 min e 30 s antes da última linha.

**Referência.** Minutos anteriores com o mesmo aplicativo em primeiro plano e na mesma época, de pelo menos 3 dias e 60 min. Não depende de sessões, por isso funciona desde a Fase 1A. A janela de 10 min é comparada com médias de 10 min, uma por hora de uso. As janelas de 2 min e 30 s mostram o valor, sem referência histórica, porque o dado de 2 s só vive 7 dias.

**O que a tela diz.** Para cada medida: valor, mediana de referência, diferença e posição, como "maior que 18 de 20". Sem referência suficiente: "sem referência".

**Destaque.** No máximo 2 por incidente, entre 5 medidas fixas (potência da CPU, potência da GPU, temperatura da GPU, temperatura do NVMe, RAM em uso). Só com ≥ 20 dias diferentes de referência, um valor sorteado por dia, e valor fora do mínimo e máximo alargados em 50%. Comparar dez medidas com percentis 5 e 95 destacaria algo em quase toda queda, mesmo sem motivo. A frase fixa é: "Isso não prova que tenha sido a causa."

## Padrões de falha (Fase 4)

- Só eventos **com contexto gravado**. Importados não contam. Eventos da mesma partida ou a menos de 24 h contam como um.
- No máximo 5 condições sim ou não, fixadas antes: GPU acima de 100 W, CPU acima de 120 W, jogo em primeiro plano, menos de 30 min desde a partida, temperatura da GPU acima de 60 °C.
- Razão de taxas: `RR = (k/T_dentro) / ((n−k)/T_fora)`. Mostra padrão com RR ≥ 3 e teste binomial exato contra a fração do tempo ligado.
- O teste só roda com 5, 10, 20 e 40 eventos, com p < 0,0025 em cada vez, dividido pelo número de condições.
- **Expectativa honesta:** com 10 eventos, um padrão real de 5 vezes passa em menos de 2 de cada 10 casos. Com 40 eventos, em cerca de 8 de cada 10. Provar um padrão leva muitos meses. Antes disso a tela mostra contagem, exposição e "poucos casos para afirmar".
- "Não voltou a acontecer" exige o dobro do maior intervalo calmo anterior.

## Deriva térmica (Fase 4)

1. Trecho: ≥ 10 min estável, desvio da potência da GPU ≤ 5%, entre 130 e 160 W.
2. Regressão de Huber na referência: temperatura ~ potência + ambiente aproximado. A **ventoinha fica de fora**: ela reage à temperatura, e incluí-la esconde justamente o desgaste. A mudança da ventoinha na mesma potência é mostrada ao lado, como segundo sinal.
3. Ambiente aproximado [H]: primeira leitura do NVMe em até 2 min da partida, depois de ≥ 6 h desligado. Validar com termômetro por duas semanas. Sem validação, a frase ganha "pode ser a estação do ano".
4. Alerta com ≥ 10 trechos em ≥ 7 dias de cada lado, resíduo mediano recente ≥ 5 °C, intervalo de 95% por reamostragem de dias sem incluir zero, em duas verificações semanais seguidas.
5. Reinicia com troca de placa, BIOS, curva de ventoinha ou limite de potência.

## Frases automáticas

- No máximo 3 por semana. Zero é um resultado válido.
- Cada uma traz afirmação, tamanho do efeito, número de casos, período, cobertura, link para o gráfico e uma explicação alternativa.
- Não aparece com cobertura < 80%, se uma mudança conhecida já explica, ou se o efeito é menor que o ruído da métrica.
- A mesma frase dorme 28 dias, salvo piora de 50%. Dois votos "não útil" calam a regra.
- Nunca notifica durante um jogo.
- As frases são modelos fixos preenchidos com números. Não há geração livre de texto.

Veredito da semana, o primeiro que valer: houve desligamento inesperado → houve outra ocorrência crítica → cobertura < 80% → energia por hora ligada fora do normal → "Semana sem ocorrências".

"Fora do normal" exige ≥ 8 semanas anteriores, cobertura ≥ 95% nos dois lados e `|x − mediana| > maior(4 · 1,4826 · MAD, 15%)`. Comparar com o mínimo e o máximo de 4 semanas acusaria 40% das semanas comuns.
