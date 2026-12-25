# Catálogo de métricas

Fonte de verdade sobre o significado de cada número. Nenhum número aparece na tela sem um ID daqui. Cada métrica tem duas linhas: a definição (tabela A) e a confiança (tabela B).

**Prov.** medido (M), calculado a partir de medidos (C), estimado (E), informado pelo Windows sem garantia (I). **Custo** é por leitura, na cadência de [DATA_COLLECTION.md](DATA_COLLECTION.md). Fórmulas em [ANALYTICS_ENGINE.md](ANALYTICS_ENGINE.md). Regra geral de ausência: valor `NULL` com motivo, trilha interrompida, nunca zero e nunca o último valor repetido.

## Energia

**A**

| ID | Nome na tela | Definição | Unidade | Prov. | Fonte e método | Frequência | Agregação |
| --- | --- | --- | --- | --- | --- | --- | --- |
| E1 | Energia da CPU | Energia do pacote do processador, informada por ele | Wh, kWh | M | EMI, delta do canal de pacote em pWh | 2 s | soma |
| E2 | Potência da CPU | E1 dividida pelo tempo coberto | W | C | de E1 | 2 s | energia ÷ tempo. Mín. e máx. com o tamanho da janela ao lado |
| E3 | Energia da GPU | Energia da placa de vídeo inteira | Wh, kWh | M | NVML, delta em mJ | 2 a 10 s | soma |
| E4 | Potência da GPU | E3 dividida pelo tempo coberto | W | C | de E3. Potência instantânea do NVML só como conferência | 2 a 10 s | como E2 |
| E5 | CPU + GPU | E1 + E3. Total do período com bulk. Média só onde as duas têm leitura ao mesmo tempo | kWh | C | colunas `both_*` e `bulk_delta` | | soma |
| E6 | Tomada | Energia da torre na tomada, sem monitores | kWh, faixa | E | modelo afim sobre tempo ligado, E1, E3, suspensão e desligado | no cálculo | soma dos insumos, depois o modelo |
| E7 | Custo | E6 ou E5 multiplicada pela tarifa vigente | US$ | E ou C | tarifa com vigência e horário | no cálculo | soma, arredondada só na tela |
| E8 | Ligado sem ninguém | E5 durante sem entrada, bloqueado ou sem sessão, fora de tarefa em andamento | kWh | C | colunas `away_both_*` menos minutos de sessões | minuto | soma |
| E9 | Parcela estimada do app (Fase 5) | Parte de E1 e E3 atribuída por tempo de núcleo e de motor | kWh | E | ver fórmulas | 5 s | soma, com "compartilhado" e "não atribuído" |

**B**

| ID | Precisão esperada | Limites | Como validar | Custo | Sem fonte |
| --- | --- | --- | --- | --- | --- |
| E1 | Consistente para comparar este PC com ele mesmo. Erro absoluto em Zen 5 **desconhecido** | Modelo interno da AMD, não medidor. Deixa de fora a maior parte da RAM. Volta do contador [H] | Consistência com a potência do mesmo canal, que **não** prova exatidão. Lacuna de 2 voltas. Exatidão só com medidor | 0,06 a 3,9 ms | Trilha de CPU some, E5 vira "só GPU" |
| E2 | Igual a E1 | Picos menores que 2 s não aparecem | Igual a E1 | zero | Lacuna |
| E3 | ±5% sistemático em placas estudadas, não nesta | Zera com o driver. Pode subestimar em repouso [H] | Contador contra integral de potência, em repouso e em carga | a medir | Lacuna |
| E4 | Igual a E3 | Máximo de janela de 10 s é menor que o de 2 s na mesma carga. Só se comparam janelas iguais | Igual a E3 | no lote | Lacuna |
| E5 | Soma das duas | **Não é o PC inteiro** | Soma conferida a cada minuto | zero | "Só CPU" ou "só GPU", escrito |
| E6 | Faixa larga sem calibração (exemplo: 105 a 176 W em uso leve). Cerca de ±5% calibrado, em uso parecido [H] | Fonte e perdas desconhecidas. Monitores fora | Medidor de tomada, leituras reservadas para teste | zero | Não aparece |
| E7 | A de E6 ou E5, mais a da tarifa digitada | Sem impostos e taxas fixas, salvo se digitados. Demanda fora do total | Conta refeita à mão com 3 tarifas de exemplo | zero | "Informe a tarifa" |
| E8 | A de E5. A classificação depende de T2 | Não inclui o resto do PC | Dias sintéticos com resposta conhecida | zero | Não aparece com cobertura < 80% |
| E9 | Baixa. Só para ordenar apps | Nunca chamar de consumo do app | Cargas isoladas de um app só. Soma igual a E1 + E3 | baixo | Não aparece |

## Tempo e uso

**A**

| ID | Nome na tela | Definição | Unidade | Prov. | Fonte e método | Frequência | Agregação |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T1 | Ligado, suspenso, desligado, desconhecido | Partição completa do período | tempo | M, C | relógios com e sem suspensão, registros de partida e parada | 2 s e eventos | soma. Sempre fecha com o período |
| T2 | Com alguém usando, provavelmente presente (jogo em tela cheia ou mídia), sem entrada, bloqueado, sem sessão, agente sem sinal | Partição do tempo ligado | tempo | C | última entrada, tela cheia ou mídia, bloqueio | 1 s | soma. Sempre fecha com T1 ligado |
| T3 | Primeiro plano | Tempo do app em foco, com a sessão desbloqueada | tempo | M | eventos de foco | evento | soma |
| T4 | Aberto | União dos intervalos em que o app teve processo | tempo | M | lista de processos | 2 a 4 s | união por hora, depois soma |
| T5 | Partidas e desligamentos | Cada partida com a forma como a anterior terminou | contagem | M | Event Log e sinal de vida | evento | contagem |

**B**

| ID | Precisão esperada | Limites | Como validar | Custo | Sem fonte |
| --- | --- | --- | --- | --- | --- |
| T1 | ±2 s em parada limpa. Intervalo em parada suja | "Desligado" depois de queda é inferido | Diário sintético com queda, suspensão, salto de relógio | desprezível | Vira desconhecido |
| T2 | ±2 s na transição, ±5 s na volta depois de longa ausência. Presença é inferência | Controle de jogo pode não contar como entrada | Roteiro com teclado, controle, vídeo e jogo | desprezível | "Agente sem sinal" |
| T3 | ±1 s | Não diz se a pessoa olhava | Roteiro de troca de janelas | desprezível | Igual |
| T4 | ±1 leitura. Processos mais curtos entram na Fase 3 | Helpers do mesmo app contam uma vez | 1.000 processos curtos | 0,033 ms | Lacuna |
| T5 | Contagem exata com o log intacto | O log é circular | Contra o Event Log, linha a linha | por evento | Só a partir da instalação |

## Carga

**A**

| ID | Nome na tela | Definição | Unidade | Prov. | Fonte e método | Frequência | Agregação |
| --- | --- | --- | --- | --- | --- | --- | --- |
| L1 | Uso da CPU | Tempo ocupado ÷ capacidade de todos os processadores lógicos | % | M | `GetSystemTimes` | 2 s | ponderada por tempo, com máximo |
| L2 | Tempo de CPU do app | Soma do tempo de todos os núcleos | tempo | M | `SystemProcessInformation` | 10 s | soma |
| L2b | Parte do trabalho do processador | L2 do app dividido pela soma de L2 de todos os apps lidos, nos últimos 10 minutos | % | C | de L2 | 10 s | não se soma entre períodos |
| L3 | Uso da GPU | Uso informado pelo driver | % | I | NVML | 2 a 10 s | ponderada, com máximo |
| L4 | Tempo de GPU do app | Tempo do motor mais ocupado do app. Em jogo, uso total da GPU atribuído ao app em tela cheia | tempo | I | PDH `GPU Engine`, ou L3 em jogo | 10 s | soma |
| L5 | RAM usada | Total visível menos disponível | GB | M | `GlobalMemoryStatusEx` | 2 s | média e máximo |
| L6 | Memória comprometida | Commit atual contra o limite | GB | M | `GetPerformanceInfo` | 2 s | máximo |
| L7 | VRAM usada | Dedicada em uso na placa | GB | M | NVML | com E3 | máximo |
| L8 | Disco, lido e gravado | Bytes por disco físico | GB | M | contador do disco | 2 s | soma |
| L9 | Disco ocupado | Tempo com pedido em andamento | % | M | contador do disco | 2 s | ponderada, com máximo |
| L10 | E/S do processo | Bytes pedidos pelo app, inclui cache, rede e dispositivo | GB | M | `SystemProcessInformation` | 5 s | soma |

**B**

| ID | Precisão esperada | Limites | Como validar | Custo | Sem fonte |
| --- | --- | --- | --- | --- | --- |
| L1 | ±1 ponto contra o Windows em 60 s | Não diz se o clock caiu | Carga de 25, 50 e 100% dos núcleos | desprezível | Lacuna |
| L2 | ±1% contra `GetProcessTimes` | Processo entre leituras se perde até a Fase 3 | Processo com tempo conhecido | 8 ms para todos | Lacuna |
| L3 | Definição do fornecedor: tempo com algum trabalho | 100% não é a GPU cheia | Carga longa e repouso | no lote | Lacuna |
| L4 | Baixa. Serve para ordenar | Em jogo, o uso de outros apps vai junto para o jogo | Um app só em 3D, outro em vídeo | 2,4 a 3,9 ms | "–" |
| L5, L6 | Exata no instante | Média esconde pico < 2 s | Alocar 4 GB e soltar | desprezível | Lacuna |
| L7 | Exata no instante | Por app não é mostrado | Carregar modelo de tamanho conhecido | no lote | Lacuna |
| L8, L9 | ±1% em cópia de 10 GB sem cache | Compactação e cache mudam a camada | Cópia conhecida | a medir | Lacuna |
| L10 | Exata na camada do processo | **Não é disco** | Leitura com e sem cache | incluído | Lacuna |

## Saúde

**A**

| ID | Nome na tela | Definição | Unidade | Prov. | Fonte e método | Frequência | Agregação |
| --- | --- | --- | --- | --- | --- | --- | --- |
| S1 | Temperatura da GPU | Sensor principal | °C | M | NVML | com E3 | média ponderada e máximo |
| S2 | Ventoinha da GPU | Alvo informado | % | I | NVML | com E3 | média |
| S3 | Limitação da GPU | Motivo que o driver informa: potência, térmica, tensão | motivo | I | NVML | com E3 | tempo em cada motivo |
| S4 | Temperatura do NVMe | Sensor composto | °C | M | IOCTL NVMe | 30 s | média e máximo |
| S5 | Saúde do NVMe | Desgaste, bytes gravados, horas, paradas inseguras, erros de mídia | vários | M | log de saúde | 6 h | último valor e diferença |
| S6 | Saúde de discos SATA | Estado geral do Windows | estado | I | API de armazenamento | 1 vez por dia | último |
| S7 | Espaço livre | Bytes livres por volume | GB | M | `GetDiskFreeSpaceEx` | 15 min | último |
| S8 | Deriva térmica (Fase 4) | Mudança da temperatura corrigida por potência e ambiente | °C | E | regressão robusta | semanal | nenhuma |

**B**

| ID | Precisão esperada | Limites | Como validar | Custo | Sem fonte |
| --- | --- | --- | --- | --- | --- |
| S1 | Resolução de 1 °C | Não é o ponto mais quente | Contra o painel da NVIDIA | no lote | Lacuna |
| S2 | Pode divergir da rotação real | Com duas ventoinhas, guarda a maior | Igual | no lote | "Sem fonte" |
| S3 | Como o driver informa | Motivos mudam entre drivers. A versão fica na época | Baixar o limite em teste autorizado | no lote | "Sem fonte" |
| S4 | Resolução de 1 °C | | Contra ferramenta já instalada | a medir | "Sem fonte" |
| S5 | Exata como o disco informa | Desgaste é do fabricante | Contra ferramenta já instalada | a medir | "Sem fonte" |
| S6 | Grosseira | "Em dia" não prova saúde | | a medir | "Sem fonte" |
| S7 | Exata | | Contra o Explorer | desprezível | "Disco em repouso" |
| S8 | Detecta ≥ 5 °C sustentados | Verão parece deriva. Sem temperatura do ambiente | Desgaste simulado com a ventoinha reagindo | baixo | "Dados insuficientes: 4 de 10 trechos" |

## Rede

**A**

| ID | Nome na tela | Definição | Unidade | Prov. | Fonte e método | Frequência | Agregação |
| --- | --- | --- | --- | --- | --- | --- | --- |
| N1 | Rede, recebido e enviado | Bytes nas placas físicas, com cabeçalhos | GB, Mbit/s | M | `GetIfEntry2Ex`, delta | 2 s | soma. Máximo de janelas de 2 s |
| N2 | Rede por app, v1 | Bytes úteis TCP e UDP do processo, sem cabeçalhos, sem o que não saiu do PC. Transporte da VPN fora da soma | GB, Mbit/s | M | ETW `Kernel-Network` | trechos de 10 s. Velocidade de agora: 4 s completos | soma |
| N3 | Não atribuído, v1 | Bytes vistos na mesma camada do N2 sem processo conhecido. Não é mais o resíduo contra a placa: N1 tem cabeçalhos, e a diferença não tem dono | GB | M | ETW `Kernel-Network` | trechos de 10 s | soma |
| N4 | Conexão da placa | Ligada ou não, e velocidade | estado | M | notificação | evento | tempo em cada estado |

**B**

| ID | Precisão esperada | Limites | Como validar | Custo | Sem fonte |
| --- | --- | --- | --- | --- | --- |
| N1 | ±0,5% depois dos cabeçalhos, em 1 GB conhecido | Inclui rede local. Não é a franquia do provedor | Transferência com tamanho exato | 0,09 ms | Lacuna só na trilha de rede |
| N2 | TCP ±0,5%. ≥ 99% dos bytes no processo certo | SMB, núcleo do Windows e WSL podem faltar | 9 testes da Fase 3 | ≤ 1,5% da CPU a 1 Gbit/s | "Por app: indisponível" |
| N3 | ≤ 2% em janelas ≥ 100 MB, sem VPN nem VM. ≤ 5% misto | Abaixo de 10 MB mostra bytes, não percentual | Igual a N2 | zero | Não aparece |
| N4 | Exata | Cabo ligado não prova Internet | Desligar o cabo | por evento | Lacuna |

## Eventos e qualidade

**A**

| ID | Nome na tela | Definição | Unidade | Prov. | Fonte e método | Frequência | Agregação |
| --- | --- | --- | --- | --- | --- | --- | --- |
| V1 | Ocorrências | Desligamento inesperado, reinício do vídeo, erro de disco, WHEA, tela azul | contagem | M | Event Log, sinal de vida | evento | contagem e taxa por hora de exposição |
| V2 | Mudanças | Valor antigo e novo de item do inventário | texto | M | inventário | evento e diário | lista |
| Q1 | Cobertura | Tempo com leitura válida ÷ tempo **ligado** | % | C | `*_cov_ms` | 2 s | soma dos tempos, depois divisão |
| Q2 | Custo do Lastro | CPU, memória e escrita dos próprios processos | %, MB | M | o próprio processo | 60 s | média e máximo |

**B**

| ID | Precisão esperada | Limites | Como validar | Custo | Sem fonte |
| --- | --- | --- | --- | --- | --- |
| V1 | Toda ocorrência do log aparece uma vez | O Windows pode não registrar a queda. O sinal de vida cobre | Log de amostra com 50 eventos | por evento | Aviso em Configurações |
| V2 | Detectada em até 24 h ou na partida | Intervalo, não instante | Trocar item simulado | a medir | Lista os itens não lidos |
| Q1 | Exata | 98% pode esconder a parte que importa. Por isso é conferida por regime | Lacunas injetadas | zero | Sempre existe |
| Q2 | ±5% | `GetProcessTimes` errou 27% em rajadas curtas de teste | Ciclos de CPU por `QueryProcessCycleTime`, conferidos em carga conhecida | desprezível | Sempre existe |

## Exibição

- Energia: kWh com 2 casas até 10, 1 casa até 100, inteiro acima. Potência em W inteiros. Faixa com 1 casa.
- Rede em GB decimais (10⁹). RAM em GB como o Windows mostra (2³⁰). A unidade fica no cabeçalho da coluna.
- Zero medido aparece como `0`. Não medido aparece como `–`.
- Toda faixa estimada leva a palavra "estimado" ao lado, não em dica flutuante.

## Acréscimos da versão 1.1 (13/12/2026)

| ID | Nome | Definição | Unidade | Tipo | Fonte | Cadência |
| --- | --- | --- | --- | --- | --- | --- |
| T4 | Aberto | Tempo com processo do app, por amostra. Erro de até 2 min em cada ponta | tempo | M | lista de processos | 2 min |
| T5 | Partida de jogo | Minutos com um app do tipo jogo em primeiro plano. Pausas de menos de 10 min não separam partidas | tempo | C | T3 | no cálculo |
| L11 | Memória do app, máxima | Maior soma da memória privada dos processos do app | MB | M | `SystemProcessInformation` | 2 min |
| L12 | Uso por processador lógico | Só ao vivo, não é gravado | % | I | `NtQuerySystemInformation` | com a tela aberta |
| L13 | Clock da CPU | Desempenho informado pelo Windows vezes o clock nominal. Só ao vivo | GHz | I | PDH | com a tela aberta |
| S3 v2 | Limite de potência da GPU | Como S3, só com uso de 50 % ou mais | tempo | I | NVML | com E3 |
| E6 simples | PC inteiro, estimado | (E5 + resto informado × T1) ÷ eficiência da fonte | kWh | E | E5, T1 e dois números da pessoa | no cálculo |

## Acréscimos da versão 1.3 (14/12/2026)

| ID | Nome | Definição | Unidade | Tipo | Fonte | Cadência |
| --- | --- | --- | --- | --- | --- | --- |
| C1 | Temperatura por sensor | Valor do chip. Média pesada pelo tempo coberto. Mínima e máxima de todas as leituras, não só das gravadas | °C | I | NVML, NVMe, SMART dos discos SATA, SPD5118 dos pentes DDR5, NCT6687D e SMN do Ryzen pelo PawnIO | 3 s, 1 s com ventoinha sob comando, memória 5 s, discos 30 s |
| C2 | Rotação | Tacômetro da ventoinha | RPM | I | NVML, NCT6687D | 3 s, 1 s sob comando |
| C3 | Acionamento | Percentual informado pelo controlador. Não é rotação | % | I | NVML, NCT6687D | 3 s, 1 s sob comando |
| C4 | Andam juntas | Correlação de Pearson entre duas curvas no período. Não indica causa | -1 a 1 | C | C1 com C2 ou potência | no cálculo |
| C5 | Espaço previsto | Bytes por dia ligado × dias, com os prazos de cada camada | MB | E | o que este PC gravou, ou a bancada no começo | no cálculo |
| C6 | Palavra da temperatura | Normal, quente ou muito quente, pela faixa do tipo de peça (DECISION_LOG, 23/12/2026). Sem leitura, não há palavra | palavra | C | C1 | no cálculo |
| C7 | Pedido do modo agora | Velocidade que um perfil pediria com as leituras de agora, sem histerese nem média no tempo | % | E | C1 e o perfil | no cálculo |
| C8 | Ventoinha mais rápida | Maior rotação entre as ventoinhas à vista, em cada instante. Sem nenhuma leitura, não há valor | RPM | C | rotação de cada ventoinha | no cálculo |
| C9 | Minutos de uso por fatia | O período em até 24 fatias; em cada uma, o tempo com alguém usando | min | C | linha do tempo de uso | no cálculo |
| C10 | Nota do disco | Bom, atenção ou ruim, pelo método 1 (DECISION_LOG, 23/12/2026). Sem página de saúde, não há nota | palavra | C | SMART dos discos SATA pela previsão de falha do Windows, registro de saúde NVMe | ao abrir a tela |
| C11 | Ficha das peças | Texto do fabricante, sem número de série. A tensão da memória é a que a BIOS declara, não uma medida | texto | I | SMBIOS, NVML, registro do Windows | ao abrir a tela |
| C13 | Tensão da placa-mãe | Valor do chip vezes o divisor da linha. Não é gravada. Fora da faixa possível, não há valor | V | I | NCT6687D pelo PawnIO | 10 s |
| C12 | Versão mais nova | A que a fonte consultada informou, com a data dela. Sem resposta, diz que não procurou ou não achou | versão | I | winget, Windows Update, NVIDIA | no clique |

## Acréscimos para notebook (24/12/2026)

| ID | Nome | Definição | Unidade | Tipo | Fonte | Cadência |
| --- | --- | --- | --- | --- | --- | --- |
| B1 | Carga da bateria | Capacidade restante ÷ capacidade cheia de hoje, somando as baterias do PC. Não é gravada | % | I | driver de bateria do Windows | 5 s |
| B2 | Saúde da bateria | Capacidade cheia de hoje ÷ a de fábrica, até 100. Sem uma das duas, não há valor | % | I | a mesma | 5 s |
| B3 | Potência da bateria | O que entra ou sai agora. Sem informação do firmware, não há valor | W | I | a mesma | 5 s |
| B4 | Tempo restante | Previsão do próprio Windows, só fora da tomada | min | E | `GetSystemPowerStatus` | 5 s |
| B5 | Cargas completas | Contagem do firmware. Zero é tratado como não informado | contagem | I | a mesma de B1 | 5 s |
| B6 | Bateria do aparelho sem fio | Carga que o próprio aparelho informa. Fones da Apple só informam de 10 em 10 %, e vale o lado mais baixo fora do estojo. Dormindo, o aparelho não responde: o número fica até 30 min, apagado e com a idade. Não é gravada | % | I | propriedade de bateria do Windows (Bluetooth), HID++ 2.0 (Logitech), XInput (faixas) e anúncio Bluetooth (Apple) | 2 min, só com alguém usando o PC |
| C1 zona | Interior do notebook | Zona térmica que o firmware declara. Não se sabe de que peça é | °C | I | contador "Thermal Zone Information" | 5 s |
| L14 | Uso de vídeo pelo Windows | Motor mais ocupado da placa, somando os programas. Para placa que não é NVIDIA | % | C | contador "GPU Engine" | 5 s |
| L15 | Temperatura de vídeo pelo Windows | O que o driver informa ao Windows. Zero é tratado como não informado | °C | I | `D3DKMTQueryAdapterInfo` | 5 s |
