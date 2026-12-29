# Testes e critérios de aceite

Fonte de verdade sobre como se prova cada requisito. Limites de custo em [PERFORMANCE_BUDGET.md](PERFORMANCE_BUDGET.md).

## Quanto testar

Prove o que mudou e o que isso pode afetar, uma vez. As camadas e a matriz abaixo são o catálogo de provas, não uma lista para rodar inteira a cada versão. A bancada inteira (`tools/bancada`) é para mudança no instalador, no serviço ou no comando das ventoinhas. Teste que instala, desinstala ou muda o Windows roda na Área Restrita, não no PC de quem usa. O que não foi testado é dito.

## Princípios

- `Lastro.Core` é puro. Quase toda conta é testada sem Windows e sem esperar o relógio.
- **Replay**: fontes falsas tocam um diário sintético com hora acelerada pelo mesmo caminho da produção. Dez anos rodam em minutos.
- O resultado esperado é calculado por outro caminho, em um script independente, não pelo código em teste.
- Um teste que depende de "parece certo" não é teste. Cada um tem número.

## Camadas

| Camada | Cobre | Quando roda |
| --- | --- | --- |
| Unidade | Contadores, partição de tempo, tarifa, sessões, equivalência, formatação | Cada mudança |
| Propriedade | Somas fecham para qualquer sequência: leituras fora de ordem, quedas do contador, saltos de relógio | Cada mudança |
| Integração | Serviço com fontes falsas, banco real, pipe real | Cada mudança |
| Referência visual | Capturas do próprio app em claro, escuro, 100 e 150% | Cada mudança na interface |
| Máquina real | Fontes verdadeiras contra ferramenta de referência | Cada fase |
| Recuperação | Morte do processo, corte de energia, disco cheio, banco corrompido | Cada fase |
| Duração | 72 h nas Fases 1A e 1B, 14 dias no fim da Fase 2 | Fim de fase |
| Segurança | Lista em [SECURITY_MODEL.md](SECURITY_MODEL.md) | Cada fase que toca serviço ou pipe |
| Acessibilidade | Automação, teclado, contraste, texto a 200%, leitor de tela | Cada tela |

Testes que cortam energia, carregam a máquina, abrem jogos ou mexem em rede precisam de combinação com o dono. O corte real de energia usa uma máquina virtual ou outro PC, nunca este.

## Diários sintéticos obrigatórios

`dia-normal`, `queda-em-jogo`, `queda-em-repouso`, `duas-quedas-no-mesmo-minuto`, `seis-mil-e-oito-antigo`, `lacuna-com-energia`, `cpu-e-gpu-sem-sobreposicao`, `desligado-dez-dias`, `suspensao-na-meia-noite`, `servico-parado-22-min`, `salto-de-relogio-3h`, `mudanca-de-horario` (fuso com horário de verão), `fuso-de-30-min`, `contador-volta`, `driver-reinicia`, `agente-some`, `sem-login`, `gpu-trocada`, `ano-com-40-apps`, `dez-anos`.

## Matriz

| ID | Requisito | Implementação | Validação | Aceite |
| --- | --- | --- | --- | --- |
| R01 | Sobrevive a queda de energia | Commit a cada 2 s | 20 mortes forçadas do processo, 20 cortes de uma VM | Última linha ≤ 5 s antes do fim em todas. Banco íntegro em todas. Minutos abertos refeitos na partida seguinte |
| R02 | Toda queda vira ocorrência | Event Log e sinal de vida | Log de amostra e as quedas reais importadas. 6008 mais antigo que o sinal de vida. PC desligado por 10 dias | 100% aparecem uma vez. Parada limpa nunca vira queda. O entorno não é apagado |
| R03 | Abre o momento da queda | Estado incidente | Da notificação ao gráfico | 1 clique, dentro do orçamento de abertura |
| R04 | O tempo fecha | Partição com ajuste de relógio | Propriedade sobre 10 mil diários aleatórios, com saltos e deriva de 30 ppm | Diferença de 0 ms. Nenhum termo negativo, fora o ajuste |
| R05 | Energia consistente | Segmentos | 30 min em repouso e 30 em carga contra potência do mesmo sensor. **Não prova exatidão** | CPU ±3%. GPU ±5% em repouso e ±3% em carga. Fora disso a métrica não aparece |
| R06 | Lacuna nunca vira dado | `NULL` e `gap` | 7 tipos de lacuna em cada métrica | Nenhuma linha cruza, nenhum zero inventado |
| R07a | Faixa da tomada bem calculada (Fase 2) | Modelo e rótulo | Mínimo e máximo contra conta à mão. Lacuna de GPU de 2 h | Iguais. Rótulo sempre presente. Lacuna alarga a faixa ou esconde o total |
| R07b | Calibração honesta (Fase 5) | Pares do medidor | Monte Carlo com fonte não linear, erro de ganho do contador e do medidor | Cobertura de ±2u ≥ 93% |
| R08 | Custo correto | Tarifa | 12 casos: troca de preço, faixa, feriado, delta sem distribuição | Igual à conta feita à mão, ao centavo |
| R09 | Rede física correta | Contador da placa | 1 GB conhecido em cada direção | ±0,5% depois dos cabeçalhos |
| R10 | Rede por app correta | ETW | 9 passos da Fase 3 | TCP ±0,5%. ≥ 99% dos bytes no processo certo. Zero perda a 940 Mbit/s |
| R11 | Uso por app | Foco e processos | Roteiro de 30 min com tempos marcados | ±1% do total por app |
| R12 | Sessões certas | Regras | 40 sessões rotuladas à mão em dados reais | ≥ 95% com início e fim a ±1 min |
| R13 | Comparação não engana | Permutação, medida principal | 1.000 grupos iguais, 1.000 com diferença injetada, 5 × 5 a 20 × 20 | ≤ 1% de conclusão falsa. ≥ 90% detectados com sinal certo para 4 °C em 10 × 10, com desvio de 2 °C dentro do grupo. Entram casos com potência 10% diferente e ambiente que deriva |
| R14 | Agregação correta | Rollups e `bulk_delta` | Minuto, hora e dia contra soma direta do bruto. De novo depois de o bruto expirar. Carga máxima sustentada não é rejeitada | Igualdade exata em inteiros. Média sem bulk |
| R15 | História de 10 anos navegável | Consultas, inclusive ranking de apps | Banco `dez-anos` | Tabela de orçamento |
| R16 | Migração segura | `user_version` | Todas as amostras antigas | Totais idênticos. Falha no meio volta sozinha. Nada gravado depois da atualização se perde |
| R17 | Backup serve | Cópia verificada | Restaurar em pasta nova | Totais idênticos até a hora da cópia |
| R18 | Banco corrompido se recupera | Ordem fixa | Corromper 1, 10 e 100 páginas, com e sem backup. Alterar um valor sem quebrar a estrutura | Leituras vão para o arquivo de espera em ≤ 10 s e nenhuma se perde durante a restauração. Perda ≤ 7 dias ligados e mostrada. A cópia com total errado é recusada |
| R19 | Leve | Orçamento | Protocolos de desempenho | Nenhum máximo estourado |
| R20 | Não atrapalha jogo | Modo jogo | Protocolo de jogo | Fase 1B: um jogo, ou decisão escrita do dono. Versão 1.0: dois jogos dentro da margem |
| R21 | Permissão mínima | Conta e ACL | Lista de segurança | Todos os itens |
| R22 | Nada sai do PC | Rede só para atualizações | 24 h de captura por processo | Zero conexões além das consultas de atualização; com as chaves desligadas, zero |
| R23 | Privado não fica no arquivo | Regra de app | Marcar privado antes e **depois** de usar. Parar o agente e abrir o app privado. Busca no banco, WAL e backup | Nenhum nome encontrado |
| R24 | Interface fiel ao desenho | Páginas que mudaram | Regras do [DESENHO-2.0](../docs/DESENHO-2.0.md) | Todas, em claro e escuro, da janela mínima à larga |
| R25 | Acessível | Automação e teclado | Roteiro completo sem mouse, com Narrador, nas telas entregues | Toda tarefa possível. Contraste medido |
| R26 | Monitores diferentes | PerMonitorV2 | Arrastar entre 100 e 150% 20 vezes | Sem borrão, mesmo instante sob o cursor ±1 px |
| R27 | Convive com outros monitores | Uma leitura por vez, com as travas comuns | 8 h com programas de ventoinhas, de placa de vídeo e de rede abertos | Nenhum erro deles. Nenhuma sessão ETW alheia parada |
| R28 | Instala e remove limpo | Instalador próprio | Instalar, atualizar, remover 5 vezes | Nada sobra, menos os dados se a pessoa mantiver |
| R29 | Resumo diz a verdade | Modelos de frase | 12 semanas sintéticas com resposta conhecida | 100% dos vereditos certos |
| R30 | Padrões não inventam | Teste em 5, 10, 20 e 40 eventos | 10 mil históricos sem padrão, com quedas em grupo. Curva de poder publicada para 3, 5 e 10 vezes | ≤ 1% de alarme falso somando todas as verificações. ≥ 80% de detecção de um padrão de 5 vezes com 40 eventos e 12% de exposição. Na tela, "poucos casos" abaixo do poder de 80% |
| R31 | Deriva não confunde estação | Regressão sem ventoinha | Simulação física: resistência térmica sobe, ventoinha reage. Verão de +8 °C | Nenhum alerta sem desgaste. Desgaste de 5 °C detectado em ≤ 28 dias |
| R32 | Gravador morto é percebido | Agente | Parar o serviço e impedir o reinício | Notificação em ≤ 35 min de uso, uma por dia |
| R33 | Contexto de queda não exagera | Destaques | 1.000 quedas em hora sorteada, sem causa, com medidas assimétricas e dias agrupados | ≤ 10% com algum destaque |
| R34 | Veredito da semana calmo | Limiar com MAD | 1.000 semanas sorteadas do mesmo padrão, com variação de 5 a 30% | ≤ 5% fora do normal |
| R35 | Contratos executáveis | Esquema, tipos, pipe, gráfico | Criar o banco do arquivo, ida e volta de cada mensagem. Cada ID do catálogo tem coluna ou fórmula | Tudo passa antes de abrir trilha |

## Motivos para reprovar

Qualquer um basta, mesmo com o resto aprovado:

1. Um número na tela sem ID no catálogo ou sem dizer que é estimado.
2. Uma lacuna desenhada como dado, ou um zero que era ausência.
3. Dado perdido em atualização, migração ou restauração.
4. Uma frase que afirma causa.
5. Rótulo "PC" ou "computador" em energia que é só CPU + GPU.
6. Conexão de rede além das atualizações permitidas.
7. Driver fora dos permitidos no [SECURITY_MODEL.md](SECURITY_MODEL.md), proteção desligada ou processo de terceiro afetado.
8. Orçamento máximo estourado, ou teste inconclusivo apresentado como aprovado.
9. Imagem do projeto com dados que não fecham.

## Definição de pronto de uma tarefa

Código, teste que falhava antes, métrica no catálogo se for nova, migração com amostra se tocar no banco, captura de tela se tocar na interface, e o resultado real dos testes colado no relatório. "Deve funcionar" não é resultado.
