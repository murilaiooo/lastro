# Banco de dados

Fonte de verdade sobre retenção, tamanho, backup, recuperação e migração. O esquema é um arquivo executável: [schema/schema_v1.sql](schema/schema_v1.sql). Ele é gerado e testado por `schema/gen_schema.py`, que também mede a largura das linhas. Cada coluna de medida cita o ID do [catálogo](METRICS_CATALOG.md).

## Regras

1. Só o processo do serviço abre o arquivo. Uma conexão escreve e faz checkpoint. Manutenção (backup, migração, volta de versão) é um trabalho do próprio serviço, pedido pelo instalador em [ARCHITECTURE.md](ARCHITECTURE.md).
2. Inteiros escalados, tabelas `STRICT`, chaves estrangeiras declaradas e ligadas.
3. `NULL` é ausência, zero é zero medido. O motivo fica em `gap`.
4. `journal_mode=WAL`, `synchronous=FULL`, `secure_delete=ON`, `foreign_keys=ON`, `busy_timeout=2000`, `auto_vacuum=NONE`, páginas de 4 KiB.
5. Na partida, exigir `sqlite_version() >= 3.51.3`.
6. Tabelas guardam **numeradores e tempo coberto**, não médias. A divisão acontece na consulta. Por isso hora e dia são somas exatas de inteiros.

## Tempo

**Eixo do PC:** `t = boot_id × 2^36 + interrupt_ms`. Só cresce, inclui suspensão e nunca é corrigido. É a chave de tudo que é medido.

**Hora civil:** `utc_ms`, derivada de `clock_map`. Pode ser corrigida depois, sem mexer em chave nem em medida.

- O serviço grava um deslocamento na partida, a cada sincronização e a cada ajuste acima de 50 ms.
- O lado confiável de um salto é o que vem **depois de uma sincronização**. Se o salto passar de 2 s, o novo deslocamento vale para trás até a sincronização anterior ou o começo da partida, com a marca `backcast`. Ajuste manual não volta no tempo.
- Depois de uma correção, uma transação corrige **toda** coluna civil daquela partida e refaz as horas e dias antigos e novos envolvidos: `host_min.utc_ms`, `session.utc_ms`, `incident.utc_lo` e `utc_hi`, `boot.start_utc_ms` e `event.utc_ms` dos eventos ao vivo, que têm `t`. Eventos importados mantêm a hora do Windows. Aplicativos e discos usam `t0`, então acompanham.
- `tz_history` guarda o fuso. O dia civil usa o fuso vigente no minuto.

## Minuto

Um minuto fecha quando a hora civil vira o minuto, quando a **época** muda, quando a partida acaba ou quando o serviço para. Por isso `len_ms` varia, nenhum minuto mistura épocas, e duas partidas no mesmo minuto civil são duas linhas. Vale sempre `acordado + suspenso = len_ms`.

**Minuto sem leitura.** Na volta da suspensão ou do serviço, cada minuto civil que faltou **na mesma partida** ganha sua linha: tempos acordado e suspenso vindos dos relógios, estado "agente sem sinal", cobertura 0 e medidas `NULL`. Assim, oito horas de suspensão não caem em um minuto só, atravessam a meia-noite certo, e a cobertura não finge 100%. PC desligado não gera linha.

Na partida do serviço, todo minuto sem linha em `host_min` é refeito a partir de `raw`, `app_tick` e `disk_tick`, com gravação idempotente e a marca `parcial`. Depois de uma queda, a tela mostra os últimos segundos por `raw` (PC e aplicativo em foco) e os últimos 10 s por `app_tick`.

## Contadores, segmentos e lacunas

`raw` guarda o valor **absoluto** de cada contador. A última linha basta para continuar a conta depois que o serviço reinicia. Um segmento novo em `counter_segment` é aberto por partida, queda do valor, reinício do driver de vídeo, volta da suspensão, troca de dispositivo ou delta impossível. Nenhum delta cruza segmentos.

Leitura mais espaçada que 2,5 vezes a cadência vira `bulk_delta`: o total é conhecido, a distribuição não. Essa tabela é pequena e fica para sempre. O total de um período é `Σ minutos + Σ bulk contido nele`. Regras completas em [ANALYTICS_ENGINE.md](ANALYTICS_ENGINE.md).

## Época

Abre época nova: troca de CPU, placa-mãe, RAM, GPU ou disco do sistema, BIOS, driver de vídeo, limite de potência da GPU, build do Windows e versão de método de uma métrica. **Partida não abre época**, só segmento. A impressão digital é o hash da lista ordenada desses fatos, então voltar ao estado anterior é reconhecível.

Horas e dias guardam `epochs`, o número de épocas que contêm. Comparações leem minutos.

## Agregação

| Grandeza | Minuto → hora → dia |
| --- | --- |
| Energia, bytes, tempos, numeradores, cobertura | soma |
| Média | numerador ÷ cobertura da própria fonte, na consulta |
| Mínimo e máximo | mínimo e máximo, com o tamanho da janela. Máximos de janelas diferentes não se comparam |
| CPU + GPU | colunas `both_*`, só o tempo em que as duas tinham leitura |
| Percentis | do `raw`, calculados ao fechar a sessão e guardados no resumo. Sessão criada depois de 7 dias não tem percentis e diz isso |

Horas e dias são refeitos a partir de minutos enquanto os minutos existem. Depois que `app_min` expira, `app_hour` e `app_day` ficam congelados. `bulk_delta` nunca entra neles.

## Retenção

| Dado | Mantém |
| --- | --- |
| `raw`, `app_tick`, `disk_tick`, `net_tick` (v3) | 7 dias, mais o entorno de incidentes para sempre |
| `host_min`, `disk_min`, `bulk_delta` | para sempre |
| `app_min` | 90 dias, ajustável para 30 |
| `app_hour`, `app_day`, `host_hour`, `host_day`, `disk_hour`, `disk_day` | para sempre |
| `self_min` | 90 dias |
| Eventos, mudanças, sessões, saúde, espaço | para sempre |

Entorno de um desligamento inesperado: os últimos 30 min da partida que morreu e os primeiros 10 min da seguinte, gravados em `keep_range`. A limpeza **só começa** depois que a importação de eventos e a detecção de incidentes da partida atual terminaram. Assim, um PC parado por semanas não perde a evidência. Lotes de até 500 linhas por minuto, nunca em jogo.

Um desligamento inesperado é um incidente por **partida que morreu** (`dead_boot_id`). Os eventos 41 e 6008 e o sinal de vida que faltou alimentam o mesmo registro.

## Tamanho

Larguras medidas com este esquema e valores sintéticos: `raw` 121 B, `host_min` 192 B, `app_min` 43 B, `app_tick` 39 B, `disk_tick` 41 B, `disk_min` 47 B, `app_hour` 40 B. Premissas: 5 discos, 25 apps por minuto, 12 por `app_tick`, 60 por hora, 100 por dia, 15% de folga.

| Uso do PC | 30 dias | 1 ano | 3 anos | 5 anos | 10 anos |
| --- | --- | --- | --- | --- | --- |
| 24 h por dia | 167 MB | 551 MB | 1,15 GB | 1,75 GB | 3,26 GB |
| 66%, o uso real | 111 MB | 368 MB | 774 MB | 1,18 GB | 2,20 GB |
| Pior caso aceito, +25% | 209 MB | 689 MB | 1,44 GB | 2,19 GB | 4,07 GB |

Uma linha `raw` por commit gerou cerca de 4,4 KB de WAL em teste, ou 190 MB por dia. Com `app_tick`, minutos, limpeza e checkpoint, a conta vai a cerca de 275 MB. O limite está no [orçamento](PERFORMANCE_BUDGET.md).

## Durabilidade

Uma transação `FULL` a cada 2 s. Promessa: "normalmente se perdem até 4 s". Nunca "zero". Trinta commits de teste neste PC deram mediana de 0,62 ms e máximo de 2,1 ms. A prova P3 repete por 24 h. Se falhar, entra o plano B: arquivo circular pré-alocado, com setores inteiros, sequência, CRC e `FlushFileBuffers`.

## Backup

- A primeira cópia é feita no primeiro dia. Depois, `VACUUM INTO` a partir do 5º dia, quando o HDD já estiver acordado. No 7º dia acorda o disco, uma vez, fora de jogo.
- Destino: pasta criada e protegida pelo instalador, presa ao **GUID do volume**, não à letra. Antes de cada cópia, o serviço confere dono, ACL e ausência de ponto de reanálise. Não conferiu: não copia e avisa.
- Sem HDD: só em outra pasta que o instalador já tenha preparado. Nunca improvisa destino.
- Verificação: `PRAGMA integrity_check`, horas e dias refeitos dos minutos e comparados **onde os minutos ainda existem**, e contagem e somas por tabela comparadas com a origem no mesmo instante, SHA-256. O SQLite só protege o WAL com checksum, não as páginas do banco, por isso a conferência de totais existe.
- Mantém 4 semanais e 6 mensais. A cópia antiga só sai depois que a nova passou.
- Os backups no PC não são cifrados. Quem levar o disco lê os dados. A tela de Backup diz isso.

## Corrupção

**Gatilho:** `SQLITE_CORRUPT`, `SQLITE_NOTADB` ou verificação reprovada.

1. Fechar o banco e desviar as leituras para um arquivo de espera simples na pasta de dados, até a restauração acabar. Copiar 3 a 4 GB de um HDD pode passar de 60 s.
2. Renomear o arquivo ruim, com data. Só é apagado, inteiro, quando a pessoa apaga dados que ele contém.
3. Restaurar o último backup verificado, aplicar o arquivo de espera e seguir. **Sem backup válido:** criar banco novo, reimportar o Event Log e avisar que a história anterior ficou só no arquivo ruim.
4. Marcar o trecho perdido como lacuna `recovered` e avisar.

Perde-se no máximo o tempo desde o último backup: até 7 dias ligados. Não há junção automática com o arquivo ruim, porque os identificadores numéricos dos dois divergem. Um comando manual de resgate, que casa por chaves naturais (`boot.guid`, `app.key_hash`, `event.record_key`), fica para quando houver um caso real.

## Migração e volta

`PRAGMA user_version`, só para frente, em transação, com cópia antes. Cada versão deixa um banco de amostra, e o teste migra todas.

**Volta de versão:** se a versão nova falhar nos primeiros 10 min, volta tudo, e os minutos gravados nesse meio viram lacuna declarada. Depois disso, não se volta o banco: corrige-se para frente. Cada migração diz se a versão anterior ainda consegue ler o banco novo. Só nesse caso os binários podem voltar sem perder dados.

Fórmula nova cria linha em `method` e época nova. A história não muda em silêncio.

## Exportar, mudar de lugar, apagar

- **Exportar:** o serviço manda os dados em blocos pelo pipe, e a interface grava como usuário. CSV do intervalo, ou a cópia SQLite de um backup verificado.
- **Mudar a pasta:** só pelo instalador, elevado. Ele cria a pasta vazia e protegida. O serviço copia, verifica e troca. O caminho fica em chave `HKLM` que só administrador altera.
- **Restaurar:** só backup da lista, por identificador. O banco atual é guardado antes, por 30 dias, e entra na lista de cópias.
- **Importar outro banco ou levar a história para um PC novo:** fora da v1. O backup é um SQLite comum e continua legível. Quando for preciso, o arquivo entra por pasta de preparo só de leitura para o serviço, com esquema idêntico conferido, sem gatilhos nem visões, `trusted_schema=OFF`, e as linhas são copiadas para um banco novo.
- **Espera de 24 h, visível e cancelável:** restaurar, encurtar a retenção, e apagar mais de 1 dia de história somando tudo que foi pedido em 24 h. A recuperação automática de corrupção não espera. Apagar um app marcado privado também não.
- **Apagar:** por app, intervalo ou tudo. O serviço mantém uma lista de **todas** as cópias (backups, cópia de migração, arquivo ruim, origem de mudança) e limpa cada uma. Um diário de exclusões fora do banco é reaplicado depois de qualquer restauração. Texto na tela: "Removido dos arquivos do Lastro. Uma perícia no disco ainda pode recuperar partes, e cópias que você exportou continuam com você."

## Banco v4 (versão 1.3)

Só acrescenta. Esquema em `schema/schema_v4.sql`, cópia anterior em `lastro-antes-da-v4.db`. A 1.2 não abre um banco v4.

- `raw.detail`: detalhe de 10 s e quadro térmico, na linha que já ia ser gravada. Formato em `src/Lastro.Core/TickLog.cs`. As tabelas antigas de 10 s ficam com o que têm e vencem em 7 dias.
- `thermal_block`: leituras, minutos, horas e dias. Formato em `src/Lastro.Core/Thermal/Blocks.cs`. Bloco de versão desconhecida ou danificado fica ausente e nunca é apagado por isso.
- Um bloco não atravessa hora, suspensão nem partida. Depois de uma queda, é refeito das linhas brutas.
- A limpeza começa no limite e para em 90 %. Protegidos, o último de cada camada e o que ainda não foi resumido não saem.
