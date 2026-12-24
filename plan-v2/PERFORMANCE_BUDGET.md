# Orçamento de desempenho

Fonte de verdade sobre limites de custo. **Ideal** orienta o projeto. **Máximo** reprova a entrega. Percentual de CPU é da máquina inteira: 1 núcleo lógico deste PC são 3,1%. Nenhum número aqui foi medido ainda no Lastro. As estimativas partem dos custos por chamada medidos em [DATA_COLLECTION.md](DATA_COLLECTION.md).

| Grandeza | Ideal | Máximo | Como medir |
| --- | --- | --- | --- |
| CPU em repouso, serviço + agente, interface fechada | 0,02% | 0,05% | Ciclos por `QueryProcessCycleTime` dos dois processos em 60 min, 3 vezes. Processo System e DPC informados à parte |
| CPU com rede por app ligada, tráfego leve (Fase 3) | 0,05% | 0,15% | Igual |
| CPU do coletor com a máquina a 100% | 0,05% | 0,10% | 30 min de carga em todos os núcleos |
| Pontualidade com a máquina a 100% | 99,9% das leituras a ≤ 500 ms da hora | 99% | Mesma carga |
| Partida do serviço e do agente | 3 s de CPU nos primeiros 5 min | 10 s | 5 partidas. `GPU Engine` só depois de 3 min |
| CPU com 1 Gbit/s e rede por app (Fase 3) | 0,5% | 1,5% | 60 s a 940 Mbit/s, 5 vezes |
| Interface aberta, ao vivo, parada | 0,1% de CPU e 0,5 W | 0,5% e 2 W | 10 min, 144 Hz, contra o mesmo período com ela fechada |
| Memória privada do serviço | 50 MB | 100 MB | Máximo em 72 h, sem crescer mais de 5 MB por dia |
| Memória do núcleo para ETW (Fase 3) | 4 MB | 16 MB | Buffers da sessão |
| Memória privada do agente | 15 MB | 35 MB | Máximo em 72 h |
| Memória privada da interface | 150 MB | 300 MB | Depois de 200 navegações |
| Escrita por dia de 24 h | 280 MB | 350 MB | Bytes gravados pelo processo. O contador do NVMe não serve: o PC já grava 4,8 GB por hora |
| Crescimento do banco em 1 ano, 24 h por dia | 551 MB | 689 MB | Ano sintético com o número real de aplicativos |
| Latência do commit a cada 2 s | p99 5 ms | p99 25 ms | 24 h com uso normal. O pior caso é informado. Trinta commits de teste: mediana 0,62 ms |
| Abrir a interface até o gráfico de hoje, fria | 1,2 s | 2,5 s | Da criação do processo ao primeiro quadro com dados, depois de 5 partidas que o dono já faria |
| Abrir a interface, quente | 0,6 s | 1,2 s | Igual, 50 vezes |
| Consulta de 1 dia, no serviço, com ranking de apps | p95 30 ms | p95 100 ms | Banco sintético de 10 anos, inclusive dia com mais de 90 dias |
| Consulta de 1 ano | p95 80 ms | p95 250 ms | Igual |
| Consulta de 10 anos | p95 150 ms | p95 500 ms | Igual, e de novo com o cache do Windows frio |
| Trocar de período, resposta visível à tecla | p95 25 ms | p95 50 ms | Marca de tempo na entrada e no quadro, 500 trocas |
| Trocar de período, dados completos (1 dia, 1 ano, 10 anos) | p95 60, 120, 250 ms | p95 150, 350, 600 ms | Igual, com tabela e inspetor, com e sem cache |
| Cursor e arrasto | ≥ 99% dos quadros em até 1,5 atualização | ≥ 99% em até 2,5 atualizações, nenhum acima de 50 ms | 60 s de movimento, medido por fora na apresentação do quadro, em cada monitor |
| FPS médio em jogo | perda ≤ 0,5% | perda ≤ 1% | Protocolo de jogo abaixo |
| 1% low | perda ≤ 1,5% | perda ≤ 3% | Só informativo, com intervalo. Não reprova |
| Frametime p99 e p99,9 | aumento ≤ 1,5% | aumento ≤ 3% | Protocolo de jogo |
| Quadros acima de 2× a mediana, por minuto | sem diferença | +1 por minuto | Igual. Pega o engasgo que o p99 esconde |
| Energia adicional de CPU + GPU | 0,3 W, estimado pelo teste de dose | 1 W | Protocolo de energia |
| Repouso da GPU | ≤ 0,2 W a mais | ≤ 0,5 W a mais | Contador da GPU lido só no começo e no fim de cada bloco. Estado P só como diagnóstico |

## Protocolo de jogo

1. Ruído: 10 pares sem o Lastro dos dois lados. Se o ruído for maior que a margem, a cena não serve.
2. Pares sorteados na ordem com-sem ou sem-com. Cena fixa, ≥ 60 s, primeiro minuto descartado, FPS sem limite.
3. A unidade é a **rodada**, não o quadro. Captura com PresentMon em versão fixada, aprovada antes pelo dono, porque pede elevação.
4. O Lastro grava a hora de cada ação própria. Os quadros que coincidem com uma ação são comparados com os outros. Esse é o teste mais sensível. Passa se a proporção de quadros acima de 2× a mediana, nos que coincidem, não for maior que nos outros em mais de 0,5 ponto. Inclui a abertura do jogo.
5. Passa só se o intervalo de confiança de 90% da diferença ficar **inteiro** dentro da margem (dois testes unilaterais). Senão é "inconclusivo", que não é aprovado.
6. Cerca de 11 a 13 pares quando o desvio entre pares é igual à margem. Cinco só bastam se ele for metade disso.
7. Fase 1B: um jogo, com teto de 3 h do tempo do dono. Se der inconclusivo, o dono decide instalar ou não, e o resultado fica escrito como inconclusivo. Antes da versão 1.0: dois jogos, um limitado pela CPU e um pela GPU. Sem anticheat na primeira rodada.

Rodar jogos e cargas no PC do usuário exige combinação prévia com ele.

## Protocolo de energia

1. Um leitor externo lê E1 a cada 60 s **nos dois braços**, e E3 só no começo e no fim do bloco, para não acordar a GPU. Sem isso, o contador da CPU pode dar a volta só no braço sem o Lastro e inventar diferença.
2. Piloto com 10 blocos iguais, para medir o ruído. O número de blocos sai dele.
3. Blocos de 10 min em ordem sorteada, com os programas de sempre abertos. Passa se o limite superior do intervalo de 95% for ≤ 1 W.
4. Teste de dose para a CPU: fontes a 10 vezes a cadência, diferença dividida por 10. A GPU é medida à parte, porque não responde em linha reta: uma vez com outros programas de placa de vídeo abertos, outra com eles fechados pelo dono.
5. Ruído que não deixa ver 1 W dá "inconclusivo". A soma não inclui NVMe, RAM nem fonte.

Nota: o plano de energia Equilibrado deixa o NVMe entrar em repouso profundo depois de 2 s. Gravar a cada 2 s pode impedir isso. Neste PC, em Alto desempenho, o efeito deve ser pequeno [H].

## Regras de projeto que sustentam o orçamento

- Um temporizador coalescível. Nada de espera ativa, nada de `timeBeginPeriod`.
- Nenhuma alocação por amostra no laço depois do aquecimento, conferida por teste.
- A interface pede no máximo um ponto a cada pixel e não redesenha séries quando o cursor se move.
- Identidade de programas pelo agente: ler só o nome no certificado, sem calcular hash do arquivo. Cache por arquivo, tamanho e data. Um por vez, em prioridade baixa. Arquivo novo durante jogo espera.
- Interface aberta durante jogo: no máximo 1 quadro por segundo, conferido no protocolo de jogo.
- Sem trabalho de segundo plano em modo jogo: backup, limpeza e relatórios esperam.
- O próprio Lastro publica Q2. Se passar do máximo por 10 min, ele reduz cadência e avisa.
