# Ventoinhas: primeira validação física

23/12/2026, MSI MAG B650 TOMAHAWK WIFI (MS-7D75), NCT6687D, RTX 5060. Bancada elevada (`tools/Lastro.Bancada`), com o outro programa de ventoinhas fechado durante o teste e reaberto no fim. Registro bruto: [dados/ventoinhas-fisico-2026-12-23.txt](dados/ventoinhas-fisico-2026-12-23.txt). 59 verificações, nenhuma falha.

## Comando

| Ventoinha | RPM a 40 % | RPM a 70 % | Voltou ao firmware |
| --- | ---: | ---: | --- |
| Gabinete 1 | 831 | 1253 | sim |
| Gabinete 2 | 1238 | 1818 | sim |
| Gabinete 5 | 1277 | 1938 | sim |
| RTX 5060, 1 | 1404 | 2331 | sim, repouso automático |
| RTX 5060, 2 | 1384 | 2345 | sim, repouso automático |
| Processador | 1382 | 1944 | sim |

O pedido de 5 % para o processador foi recusado. O comando levou até 132 ms.

## Falhas provocadas

Com as três do gabinete e as duas da placa de vídeo sob comando. A do processador não entrou nestes casos.

| Caso | Placa-mãe de volta | Placa de vídeo de volta |
| --- | ---: | ---: |
| Componente encerrado à força | 94 ms | 208 ms |
| Componente congelado | 6157 ms | 6262 ms |
| Vigia encerrado à força | 311 ms | 311 ms |

Quando o serviço para de renovar, o empréstimo vence e as cinco voltam. Na saída normal, a devolução levou 49 ms pelo diário do vigia. Os 23,9 s do registro bruto são a espera pela saída, marcada para 25 s, e não demora na devolução.

## O que não foi testado

- Suspender, hibernar, reiniciar e desligar.
- "Finalizar tarefa" no Agendador. Na bancada, o Windows não deixou o vigia sair do grupo de processos (job) de quem o abriu. Se acontecer o mesmo sob o Agendador, encerrar a tarefa pode levar os dois juntos. Não se sabe ainda: tratar como risco aberto.
- O programa instalado: a bancada usa o mesmo código, compilado à parte.
- A ventoinha do processador nas falhas provocadas.
- Jogos, a pedido do dono.

# Segunda validação: o programa instalado, versão 2.1.4

23/12/2026, mesmo PC, sem nenhum outro programa de ventoinhas ou de placa de vídeo aberto e com o dono fora da mesa. Desta vez é o Lastro instalado (serviço, componente e tarefa do Windows), com as seis ventoinhas sob comando, **a do processador inclusive**. Um vigia à parte lia as temperaturas a cada 2 s, pronto para devolver tudo a 88 °C.

## Comando

| O que | Resultado |
| --- | --- |
| Velocidade fixa de 45 % e 65 % em cada uma das seis | A rotação subiu em todas; devolvidas em 1 s |
| Modos Silencioso, Equilibrado e Refrigerado | Assumiram em 2,3 s e seguraram a velocidade pedida |
| Curvas importadas de outro programa | Assumiram em 2,3 s |
| Limite de emergência baixado para 45 °C | As quatro da placa a 100 % em 1 s, e de volta em 15 s |
| Outro programa de ventoinhas aberto com o Lastro no comando | O Lastro largou as seis antes da primeira conferência, 5 s depois |

Uma leitura ficou fora da minha tolerância de 3 pontos: a segunda ventoinha da placa de vídeo mostrou 48 % para um pedido de 45 %, ainda desacelerando. No pedido seguinte ela acertou.

## Falhas provocadas

| Caso | O que cuidou das ventoinhas | Curvas de volta sozinhas |
| --- | --- | ---: |
| Componente encerrado à força | O vigia devolveu à placa em 59 ms | cerca de 124 s |
| Tarefa do Windows finalizada | A placa; o vigia continuou vivo | 60 s |
| Serviço encerrado à força | O empréstimo venceu e a placa assumiu | 12 s |
| Serviço parado do jeito normal | A placa | 5 s depois de aberto |

Sem o componente, a placa-mãe manteve as do gabinete em 60 % e o Lastro ficou sem temperatura do processador por até 97 s, mostrando a falta. Isso é barulho e falta de leitura, não falta de refrigeração. O Windows só reabre a tarefa de minuto em minuto.

O risco aberto da primeira validação foi respondido: finalizar a tarefa no Agendador não leva o vigia junto neste PC.

## Comparação com outro programa de ventoinhas

Oito fios de cálculo por 100 s, com as mesmas curvas. Uma rodada de cada, então diferença pequena não quer dizer nada.

| | Outro programa | Lastro |
| --- | ---: | ---: |
| Processador, média | 66,8 °C | 67,5 °C |
| Processador, máxima | 70,5 °C | 73,0 °C |
| Ventoinha do processador, média | 1634 RPM | 1627 RPM |
| Gabinete 1, 2 e 5, média | 862, 1426 e 1109 RPM | 893, 1473 e 1117 RPM |

## Custo, no comando

Um minuto: serviço 1,27 % de um núcleo, componente 0,39 %, ícone 0,10 %.

## O que continua sem prova

- Suspender, hibernar e desligar. Reiniciar passou depois: as curvas voltaram sozinhas ao ligar o PC.
- O Windows travar por inteiro: a placa guarda a última velocidade.
- Uso por vários dias, e jogos.
- Calibração pelo programa instalado, curvas de gatilho e automática, sensor lido de arquivo.

## Primeira carga pesada com o Lastro sozinho no comando (24/12/2026, 2.3.0)

Cerca de 50 minutos de carga real, sem outro programa de ventoinhas. Números lidos do histórico gravado.

| Medida | Resultado |
| --- | --- |
| Processador | pico de 88,8 °C por alguns segundos no começo, depois quase sempre entre 64 e 78 °C |
| Placa de vídeo | máximo de 57 °C |
| Emergência, devolução por erro ou ventoinha parada | nenhuma |
| Temperatura do processador sem leitura | 61 s em 2.970 s (2,1 %), em 28 vezes, a maior de 3 s |
| Mesma peça, pelo sensor da placa-mãe | nenhuma falha |
| Processador gasto por todos os processos do Lastro | 4,6 % de um núcleo, 0,15 % do total de 32 |

**Defeito achado.** Outro programa de hardware segura a trava comum do barramento do processador por até 244 ms, em cerca de 8 % das tentativas. O Lastro esperava 200 ms e perdia a leitura. As ventoinhas seguiram no último comando, como previsto, mas a temperatura sumia da tela. Na 2.4.0 a espera é de 700 ms, e a tela usa o sensor da placa-mãe quando o principal atrasa. **A correção ainda não foi provada em hardware.**

Depois que esse programa foi removido, 367 tentativas com o PC parado não tiveram nenhuma espera. Antes, eram 21 acima de 200 ms em 269. Falta repetir sob carga.
