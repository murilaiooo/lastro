# Coleta de dados

Fonte de verdade sobre APIs, cadências e armadilhas de leitura. O significado de cada número está em [METRICS_CATALOG.md](METRICS_CATALOG.md). As contas estão em [ANALYTICS_ENGINE.md](ANALYTICS_ENGINE.md).

**[V]** verificado neste PC ou em documentação · **[H]** a Fase 0 confirma.

## Cadências

| Fonte | Normal | Em jogo | Sem ninguém há 10 min | Duração medida por leitura (relógio, não CPU) |
| --- | --- | --- | --- | --- |
| Relógios, `GetSystemTimes`, memória | 2 s | 2 s | 2 s | desprezível |
| EMI, energia da CPU | 2 s | 2 s | 2 s | 0,06 a 3,9 ms [V] |
| NVML, lote único | 2 s | 5 s, recua para 10 s | 10 s | a medir |
| Interfaces físicas | 2 s | 2 s | 2 s | 0,09 ms por placa [V] |
| Disco, contadores por disco físico | 2 s | 2 s | 2 s | a medir |
| Lista básica de processos | 2 s | 2 s | 4 s | 0,033 ms [V] |
| Tempos e E/S de todos os processos | 10 s | 10 s | 30 s | 8 ms [V] |
| `GPU Engine` por processo | 10 s | desligado | 30 s | 2,4 a 3,9 ms a quente, 6,5 s na primeira carga [V] |
| NVMe, temperatura | 30 s | 30 s | 60 s | a medir |
| NVMe, saúde | 6 h e após cada partida | não | 6 h | a medir |
| Espaço em volumes | 15 min, só discos acordados | não | 15 min | desprezível |
| Event Log | assinatura com marcador | igual | igual | por evento |
| Inventário e mudanças | partida, evento PnP e 1 vez por dia | não | igual | a medir |

Leituras da mesma volta são feitas juntas, para acordar a CPU uma vez só. Discos mecânicos **nunca** são acordados pela coleta.

## Energia da CPU: EMI

- Interface de dispositivo EMI, metadados `Microsoft / PPM` [V]. Abrir com `GENERIC_READ`. Com acesso 0 o handle abre, mas o IOCTL falha com erro 5 [V].
- Enumerar **só interfaces presentes**. Este PC ainda lista 8 interfaces de um Ryzen 5800X antigo [V].
- Achar o canal pelo nome (`RAPL_Package0_PKG`), nunca pela posição. Pacote e Core0 dividem o mesmo dispositivo [V].
- Unidade: pWh cumulativos. Nunca usar `Energy Meter(_Total)`, que soma pacote e núcleos [V]. Nunca somar núcleos ou iGPU ao pacote.
- **Volta do contador [H].** O registro da AMD tem 32 bits e volta a cada 65.536 J: cerca de 18 min a 60 W e 5,5 min a 200 W. Não sabemos se o Windows acumula quando ninguém lê. Até a Fase 0 provar, uma lacuna de coleta maior que `65.536 J / potência máxima` transforma o delta em **limite inferior**.
- Acesso por LocalService na sessão 0 ainda não foi testado [H].

## GPU: NVML

- Energia por `nvmlDeviceGetTotalEnergyConsumption`, em mJ desde a última carga do driver [V]. Qualquer queda do valor abre segmento novo.
- No mesmo lote: potência, temperatura, uso, memória, clock, ventoinha, estado P, limite de potência e motivos de limitação.
- Carregar `nvml.dll` só do diretório do sistema, por caminho absoluto.
- Há relatos de que o contador subestima a energia em repouso [H]. A Fase 0 compara contador e potência por 30 min, com leitura a cada 2, 10 e 60 s.
- A leitura pode manter a GPU acordada [H]. A Fase 0 mede o estado P e a potência com e sem leitura.

## Discos

- NVMe: `IOCTL_STORAGE_QUERY_PROPERTY` com handle de acesso 0 entrega temperatura e log de saúde, sem admin [V].
- SATA: só o estado geral que o Windows informa. Sem rota limpa para SMART sem admin, então o detalhe é "sem fonte".
- Bytes e tempo ocupado por disco físico: `IOCTL_DISK_PERFORMANCE` ou PDH, o que a Fase 0 provar mais barato e sem acordar HDD [H].

## Rede física

- `GetIfTable2` na partida e em mudança. Depois `GetIfEntry2Ex` por placa.
- Somar `HardwareInterface && ConnectorPresent && !FilterInterface`. Em agregação de placas, somar os membros.
- Chave por LUID e GUID. O índice muda. Qualquer queda do contador abre segmento novo.

## Processos e aplicativos

- `NtQuerySystemInformation(SystemProcessInformation)` para tempos, E/S e memória de todos os processos em uma chamada. `SystemBasicProcessInformation` traz `SequenceNumber`, que resiste a reuso de PID [V].
- Essas chamadas ficam em uma única classe. Na partida ela compara o próprio processo com `GetProcessTimes`. Divergiu: cai para as APIs documentadas e registra a troca de método.
- **Identidade:** o serviço só enxerga o nome da imagem. O agente resolve (PID, sequência) para pacote, caminho e assinante e manda o rótulo. O caminho vira hash no serviço e não é gravado. Enquanto o rótulo não chega, o programa do dono fica como "Não identificado".
- Agrupamento, na ordem: regra do usuário → identidade de pacote → pasta de jogo da Steam → raiz de instalação com assinante e produto → caminho. Nunca agrupar só por nome de empresa.
- `svchost` usa o nome do serviço quando há um só. Senão, "Serviços do Windows".
- `node` e `python` vão para o ancestral mais próximo que não seja um shell. Sem ancestral útil, usam runtime e caminho.
- Linhas de comando **nunca** são gravadas.
- Linha por hora só se o app teve ≥ 1 s de CPU, ≥ 1 MB de rede ou primeiro plano. O resto soma em "Outros", para o total fechar.

## GPU por processo

Em jogo, o app em tela cheia recebe o uso total da GPU vezes o tempo, marcado como informado. Os outros ficam "–". Fora de jogo: PDH `GPU Engine`, leitor mantido aberto, filtrado pelo LUID da GPU física. Por aplicativo, usar o motor mais ocupado de cada instante, sem somar motores. VRAM por app é "informada pelo Windows" e pode estar errada [V para Windows 10, H para 11]. O total vem do adaptador.

## Presença e uso, no agente

- `GetLastInputInfo` a cada 2 s, e 5 s quando já não há entrada, com a hora da transição tirada do próprio valor. `SetWinEventHook` para foco, `WTSRegisterSessionNotification` para bloqueio.
- Controles de jogo podem não contar como entrada. Por isso existem três estados: **com alguém usando** (entrada nos últimos 60 s. Na saída, os 60 s de espera são devolvidos para "sem entrada"), **provavelmente presente** (tela cheia em jogo ou mídia tocando) e **sem entrada**.
- O título da janela nunca é lido. Só a identidade do aplicativo.
- O agente manda um resumo a cada 2 s. O serviço trata esse dado como não confiável para qualquer permissão.

## Event Log

Assinatura `EvtSubscribe` com marcador gravado no banco junto com o evento. Ler **campos**, nunca a mensagem traduzida, que contém marcas invisíveis de direção [V]. Cada ID tem a lista dos campos que podem ser gravados. O resto é descartado.

| Provedor e ID | Uso |
| --- | --- |
| Kernel-Power 41 | Partida depois de parada suja. O horário é o da **partida seguinte** [V] |
| EventLog 6008 | Horário estimado da parada [V] |
| Kernel-General 12, 13 | Partida e desligamento limpo |
| Kernel-Power 42, 107, 506, 507 | Suspensão e volta |
| User32 1074 | Quem pediu o desligamento |
| volmgr 46, 161 | Falha ao gravar despejo |
| WHEA-Logger, todos | Erro de hardware |
| nvlddmkm 13, 14, 153 e Display 4101 | Reinício do driver de vídeo |
| storahci 129, stornvme 11 e 129, disk 7, 11, 51, 153 | Reinício de porta e erro de disco |
| BugCheck 1001 | Tela azul |
| Kernel-General 1 | Ajuste de relógio |
| WindowsUpdateClient 19, UserPnp 20001, Kernel-PnP | Mudanças |

No primeiro início, o mesmo leitor percorre o log inteiro e marca tudo como importado.

## Mudanças rastreadas

Versões de driver de vídeo, chipset, rede e armazenamento. BIOS, build do Windows, atualizações instaladas, dispositivos que entram ou saem, limite de potência da GPU, plano de energia, resolução e taxa do monitor principal, perfil de memória se visível, e versão de jogos em primeiro plano. Cada mudança é valor antigo, valor novo e **intervalo** em que ocorreu.

## Rede por aplicativo (P0 de 13/12/2026)

Como ficou no código (`NetworkTrace`, `NetLedger`). Onde difere da lista abaixo, vale este parágrafo: uma sessão só, `Lastro-Rede`, recebe os dois provedores. O filtro de eventos deixa passar só 10, 11, 26, 27, 42, 43, 58 e 59. A soma é por processo em trechos de 10 s da hora do PC. Trecho com perda avisada pelo Windows vale como mínimo. Processo curto sem nome conta para quem o abriu. Desligada de fábrica. A classificação em rede local e Internet não foi feita: é P1. Falta a prova P9 no PC real.

Plano original:

- Provedor `Microsoft-Windows-Kernel-Network` {7dd42a49-5329-4832-8dfd-43d979153a88}, keywords `0x10|0x20`, sessão própria em tempo real e nome fixo.
- PID **do payload**, nunca do cabeçalho do evento [V]. TCP 10, 11, 26, 27. UDP 42, 43, 58, 59. Retransmissão 14 e 30 em separado. TCPCopy 18 e 34 fora do total [H].
- Buffers: 64 KB, mínimo 64, máximo 256. Se perder eventos, 128 KB × 256. Descarga de 1 s com a tela ao vivo aberta, 5 s em segundo plano.
- Callback sem alocação, sem DNS, sem nomes: soma em tabela pré-alocada por (PID, direção, protocolo, alcance, interface).
- `EventsLost` e `RealTimeBuffersLost` a cada 10 s. Subiu: o intervalo é incompleto. **Nunca** multiplicar para compensar.
- Ao iniciar: consultar, parar a sessão órfã de mesmo nome, abrir, registrar a lacuna. Nunca parar sessão de outro programa.
- Uma segunda sessão pequena recebe `Microsoft-Windows-Kernel-Process` keyword `0x10`, para processos curtos. Processos encerrados ficam 60 s na memória para casar eventos atrasados.
- Teto esperado: 81 mil eventos/s a 1 Gbit/s, 203 mil a 2,5 Gbit/s [cálculo].
- Endereço local → interface. Loopback fora. Túnel vira "VPN". `warp-svc` na placa física é "transporte do túnel", visível e fora do ranking. WSL e máquinas virtuais viram uma linha, tirada da placa virtual.
- Alcance, em ordem: túnel → multicast, link-local, RFC 1918, ULA e mesma sub-rede são "rede local/privada" → resto é Internet. CGNAT fica indeterminado. Endereços remotos são classificados em memória e **não** são gravados.

## O que fica sem fonte neste PC

Temperatura da CPU, rotação das ventoinhas da placa-mãe, potência isolada da iGPU e da RAM, temperatura da memória da GPU, SMART dos discos SATA, consumo real na tomada. A tela diz "sem fonte" uma vez, em Máquina. O Registro não mostra trilhas vazias.
