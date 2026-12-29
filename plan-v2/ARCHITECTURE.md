# Arquitetura

Fonte de verdade sobre processos, tecnologias, contratos e instalação. Coleta em [DATA_COLLECTION.md](DATA_COLLECTION.md), banco em [DATABASE_DESIGN.md](DATABASE_DESIGN.md), permissões em [SECURITY_MODEL.md](SECURITY_MODEL.md).

**[V]** verificado · **[H]** hipótese que a Fase 0 confirma.

## Visão geral

```
 Sessão 0                               Sessão do usuário
┌─────────────────────────────┐   pipe  ┌──────────────────────────┐
│ Lastro.Service (LocalService)│◄───────►│ Lastro.Agent (bandeja)   │
│  fontes → amostra → rollup   │         │  entrada, foco, bloqueio │
│  eventos → incidentes        │         └──────────────────────────┘
│  único escritor do SQLite    │   pipe  ┌──────────────────────────┐
│  consultas tipadas           │◄───────►│ Lastro.App (WPF)         │
└──────────────┬──────────────┘         │  aberto sob demanda      │
               ▼                         └──────────────────────────┘
        lastro.db (WAL)  →  backup semanal
```

Três processos é o mínimo. O quarto, de sensores, e o dos números por cima do jogo são opcionais. O serviço vive antes do login e depois do logout. `GetLastInputInfo` e a janela em primeiro plano só existem dentro da sessão do usuário, por isso o agente [V]. A interface é pesada e fica fechada quase sempre.

## Escolha por componente

| Componente | Escolha | Por que | Rejeitado |
| --- | --- | --- | --- |
| Linguagem | C# com .NET 10, self-contained, JIT + ReadyToRun | Uma só cadeia de ferramentas, contratos compartilhados | Rust ou C++: 20 a 40 MB a menos [H] não pagam duas linguagens e FFI para uma pessoa |
| GC do serviço | Workstation não concorrente, `ConserveMemory` 5 a 7 | Memória estável em processo quase ocioso | Server GC |
| AOT | Não na v1. Código do agente escrito compatível com AOT | TraceEvent bloqueia AOT no serviço [V] | |
| Coletor | Um processo, um laço, fontes isoladas por interface | Menos contexto e menos acordadas da CPU | Um processo por fonte |
| ETW (Fase 3) | TraceEvent primeiro. Consumidor P/Invoke pequeno se a alocação passar do orçamento | Reversível | Driver WFP, EStats |
| Banco | SQLite WAL, `synchronous=FULL`, um só escritor | Ordem e recuperação do WAL já prontas | DuckDB como banco principal, arquivo circular próprio |
| IPC | Named pipe. JSON gerado em compilação para comandos, colunas binárias para séries | Simples e rápido o bastante | gRPC, HTTP local, leitura direta do banco pela interface |
| Interface | WPF, estilos próprios, PerMonitorV2 | DPI por monitor e automação maduros, vem com o .NET LTS | WinUI 3 (segundo runtime), Avalonia (portabilidade inútil aqui), shell web |
| Gráficos | Controle WPF próprio: linha, envelope, barra, trilha de estado | O difícil é a semântica: lacuna, proveniência, cursor sincronizado, automação | ScottPlot e LiveCharts2, usados só como oráculo na Fase 0 |
| Bandeja | `Shell_NotifyIcon` por P/Invoke dentro do agente, sem WPF | O agente fica residente e precisa ser leve | Bandeja na interface |
| Relatórios | HTML gerado pela interface, com CSS de impressão. CSV para dados | Sem biblioteca de PDF | PDF |
| Instalador | Janela própria, um arquivo só com o .NET dentro (`Lastro.Instalador`), por máquina, elevado uma vez | Serve a quem não tem nada instalado (DECISION_LOG, 24/12/2026) | Inno Setup, MSI/WiX, MSIX |
| Atualização | Por dentro do app desde a 2.6.0: o Lastro avisa, a pessoa clica e aceita o pedido do Windows. Arquivo assinado e conferido | Nada se instala sozinho. Ver [SECURITY_MODEL.md](SECURITY_MODEL.md) | Atualização silenciosa |

O suporte do .NET 10 termina em **14/11/2028** [V]. O plano prevê trocar de LTS a cada 2 ou 3 anos. Essa troca é uma tarefa de manutenção com a bateria completa de testes, não uma fase.

## Projetos do repositório

| Projeto | Conteúdo | Pode depender de |
| --- | --- | --- |
| `Lastro.Core` | Tipos, unidades, relógio, agregação, energia, custo, sessões, regras. **Puro**: sem Windows, sem banco, sem relógio do sistema | nada |
| `Lastro.Contracts` | Quadros do pipe, comandos, colunas | Core |
| `Lastro.Sources` | EMI, NVML, NVMe, interfaces, processos, Event Log, ETW. Cada uma atrás de `ISource` | Core |
| `Lastro.Storage` | Esquema, migrações, escrita, consultas, backup | Core, Contracts |
| `Lastro.Service` | Laço, rollup, incidentes, servidor do pipe | todos acima |
| `Lastro.Agent` | Entrada, foco, bloqueio, bandeja | Contracts |
| `Lastro.App` | WPF, controle de gráfico, páginas | Core, Contracts |
| `Lastro.Thermal` | Componente de sensores, ventoinhas e luzes | ver adiante |
| `Lastro.Overlay` | Números por cima do jogo, em janela própria | |
| `Lastro.Instalador` | Janela do instalador | |
| `tests/*` | `Lastro.Core.Tests` e `Lastro.Storage.Tests` | |
| `tools/probes` | Sondas da Fase 0. Nunca viram produção | |

Regra de dependência: `Lastro.App` e `Lastro.Agent` **não** referenciam `Storage` nem `Sources`. Um teste de arquitetura falha a compilação se isso mudar.

## Contrato de fonte

```csharp
public interface ISource {
    SourceInfo Info { get; }                 // id, versão do método, unidade, cadência mínima
    ValueTask<Probe> ProbeAsync(CancellationToken ct);   // existe? por que não?
    Reading Read(in ClockStamp now);         // sem alocação no caminho quente
}
```

`Reading` é um valor ou uma ausência **com motivo** (`NotPresent`, `AccessDenied`, `Timeout`, `DriverReset`, `PausedByUser`, `NotScheduled`). Uma fonte nunca devolve zero para dizer "não sei". Uma fonte que estoura 50 ms três vezes seguidas sai do laço por 60 s e registra a lacuna. As outras continuam.

## Laço de coleta

Um temporizador coalescível a cada 2 s, sem `timeBeginPeriod`. Em cada volta: relógio, fontes da vez, uma linha bruta, um commit. A cada 10 s, os aplicativos ativos entram na mesma transação. A cada minuto: fechamento do minuto, aplicativos, e limpeza em lotes pequenos. A primeira leitura de `GPU Engine` leva 6,5 s [V], então ela espera 3 min depois da partida, em prioridade baixa. Chamadas nativas rodam em uma thread dedicada por fornecedor, para que um driver travado não pare o laço.

**Modo jogo** (aplicativo em tela cheia em primeiro plano, entra depois de 10 s e sai depois de 30 s): EMI continua a cada 2 s porque não toca na GPU. NVML passa para um lote a cada 5 s e recua para 10 s se o p99 da chamada passar de 5 ms. `GPU Engine` por processo para, com o leitor mantido aberto. Se a interface estiver visível em outro monitor, o ao vivo cai para 1 quadro por segundo. O gravador não pode ficar cego em jogo, porque uma queda pode acontecer ali.

## Pipe

Quadro: `u32 tamanho | u16 versão | u16 tipo | u32 id | corpo`. Pedido de até 64 KB, resposta de até 16 MB. Séries são colunas little-endian: `i64 t0`, `i32 passo`, `i32 n`, depois uma matriz por métrica e um mapa de bits de ausência. Versão incompatível: a interface mostra "atualize a interface" e não tenta adivinhar.

Comandos da v1. As versões seguintes acrescentaram outros: a lista de hoje está em `src/Lastro.Contracts`.

| Grupo | Comandos |
| --- | --- |
| Ler | `Hello`, `Live`, `Series`, `Apps`, `States`, `Events`, `EventDetail`, `Changes`, `Sessions`, `Compare`, `Components`, `Week`, `Coverage`, `GetSettings` (opções, tarifa, regras de app, notas) |
| Agente | `AgentState`, `AgentIdentity` (PID, sequência, nome, pacote, assinante) |
| Escrever | `Answer`, `Annotate`, `SaveSession`, `EditSession`, `Vote`, `AppRule`, `SetTariff`, `SetOption`, `Pause(minutos)` |
| Cuidar | `BackupNow`, `ListBackups`, `Restore(id)`, `EraseRequest`, `EraseCancel`, `ExportBegin`, `ExportRead`, `ExportEnd` |

Tudo por identificador, nunca por caminho. Não existe comando que receba SQL, caminho de arquivo ou nome de processo a executar.

`Series` recebe intervalo, passo da escada e lista de métricas. O serviço escolhe a tabela e encaixa cada leitura na grade pelo instante real. Um ponto da grade só fica ausente quando a lacuna passa de 2,5 vezes a cadência **daquela fonte naquele momento**. Assim, a GPU lida a cada 5 s não vira pontilhado. Limite: 2.880 pontos por métrica.

## Falhas

| Falha | Comportamento |
| --- | --- |
| Serviço cai | SCM reinicia em 5 s, 30 s e 60 s. A lacuna fica registrada |
| Serviço não volta | O **agente** percebe sozinho: 30 min ligado sem linha nova geram uma notificação, uma vez por dia, fora de tela cheia |
| Pipe ocupado | A coleta continua |
| Agente cai ou não há login | Uso vira "agente sem sinal". Energia e carga seguem |
| Interface trava | Nada se perde |
| Driver NVIDIA reinicia | Nova época do contador. Trilha da GPU marca a falha |
| Disco cheio (< 1 GB livre) | Para os dados por aplicativo, mantém a linha bruta e avisa. Abaixo de 200 MB para tudo e avisa |
| Banco corrompido | Ver recuperação em [DATABASE_DESIGN.md](DATABASE_DESIGN.md) |
| Banco de versão mais nova | O serviço não abre para escrita e diz qual versão precisa |

## Instalação, atualização e remoção

1. O instalador confere a pasta de dados, cria ACLs, registra o serviço e a entrada do agente em `HKLM\...\Run`. Um serviço LocalService não consegue iniciar processo na sessão do usuário, porque `WTSQueryUserToken` exige LocalSystem [V].
2. Atualizar: o instalador para o serviço e troca binários em `Program Files`. A cópia de segurança e a migração rodam dentro do serviço, nunca elevadas: o instalador escreve um trabalho único em chave `HKLM` que só administrador altera e inicia o serviço pelo SCM. O serviço lê o trabalho, registra o fim na própria pasta e **ignora qualquer argumento de partida**, porque o dono pode iniciá-lo. Volta de versão em [DATABASE_DESIGN.md](DATABASE_DESIGN.md).
3. Remover: tira serviço, agente e binários. **Pergunta** sobre os dados, com a opção padrão de manter.

O app é distribuído ao público, ainda sem assinatura que o Windows reconheça. Ver [SECURITY_MODEL.md](SECURITY_MODEL.md).

## Hardware futuro

Nada no código cita um modelo de CPU, GPU ou disco. Cada componente tem identidade, e um conjunto de componentes, drivers e métodos forma uma **época**, definida em [DATABASE_DESIGN.md](DATABASE_DESIGN.md). Trocou a GPU: abre época nova, a tela mostra a troca como marco e nenhuma comparação cruza a fronteira sem avisar. GPUs AMD e Intel são lidas pelos contadores do Windows (DECISION_LOG, 24/12/2026). Sem fonte, a trilha diz "sem fonte" e some do padrão.

## Componente de sensores (versão 2.0)

`Lastro.Thermal` gera `Lastro.Sensores.exe`, quarto processo, opcional e elevado, aberto por tarefa agendada. Fala só com o serviço, por um canal próprio. O motor de curvas e a proteção ficam em `Lastro.Core/Thermal`, sem Windows. O serviço decide, o componente confere os limites e aplica. Sem ele, o Lastro lê placa de vídeo e NVMe e não comanda nada.

Desde a 2.0 o componente é um executável nativo único, sem LibreHardwareMonitor. Ele lê e comanda o NCT6687D pelo módulo `LpcIO`, lê o Ryzen por `AMDFamily17`, os pentes DDR5 por `SmbusPIIX4` e os discos SATA por SMART. A placa de vídeo é comandada pela NVML. Todos os barramentos usam as travas que os outros programas de monitoramento respeitam.

Quem devolve as ventoinhas à placa, em ordem:

1. O próprio componente, quando o serviço para de renovar o empréstimo ou quando sai.
2. O vigia (`--vigia`), outro processo, quando o componente morre ou congela.
3. O gatilho de 1 minuto da tarefa agendada, que reabre o componente se os dois morrerem juntos. Ao abrir, ele devolve o que ficou anotado em `ventoinhas.txt`.

O que nenhum deles cobre: Windows inteiro congelado, ou a tarefa desativada à mão com o componente morto. Nesses casos vale o último valor até reiniciar. A proteção térmica do processador e da placa de vídeo continua sendo a do firmware.

## Instalador (versão 2.0)

`instalador/preparar.ps1` compila e monta a pasta de entrega. Dentro dela, `Instalar.cmd` confere o manifesto, guarda programas, tarefa e registro em `Lastro.retorno-<id>`, copia o banco para a pasta de cópias, troca tudo e confere se abriu. Se não abrir, repõe a versão anterior sozinho. `Voltar para a anterior.cmd` desfaz depois. O ensaio sem administrador é `tests/instalador.ps1`.
