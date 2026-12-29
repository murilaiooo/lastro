# Lastro: guia para agentes

Gravador de voo e histórico de um PC Windows. Local, offline, um usuário. Interface em português do Brasil e inglês: por dentro tudo é português, e `Lang.Show` traduz só na saída, por `src/Lastro.Contracts/en.tsv`. Texto novo sem linha em inglês não passa no teste.

## Onde está a verdade

| Assunto | Arquivo |
| --- | --- |
| Índice e ordem de leitura | `plan-v2/README.md` |
| O que fazer agora | `plan-v2/IMPLEMENTATION_ROADMAP.md` e `docs/resultados/` |
| Produto | `plan-v2/PRODUCT_SPEC.md` |
| Processos, projetos, pipe, instalador | `plan-v2/ARCHITECTURE.md` |
| APIs e cadências | `plan-v2/DATA_COLLECTION.md` |
| Significado dos números | `plan-v2/METRICS_CATALOG.md` |
| Esquema, retenção, backup | `plan-v2/DATABASE_DESIGN.md`, `plan-v2/schema/schema_v1.sql`, `schema_v2.sql` e `schema_v3.sql` |
| Fórmulas e limiares | `plan-v2/ANALYTICS_ENGINE.md` |
| Aparência e layout | `docs/DESENHO-2.0.md`, desde 23/12/2026 |
| Telas e teclado | `plan-v2/UX_SPECIFICATION.md` |
| Limites de custo | `plan-v2/PERFORMANCE_BUDGET.md` |
| Permissões e proibições | `plan-v2/SECURITY_MODEL.md` |
| Provas | `plan-v2/TESTING_AND_ACCEPTANCE.md` |
| Por que é assim | `plan-v2/DECISION_LOG.md` |
| Como colaborar de fora | `CONTRIBUTING.md` |

`PLANO.md`, `DESIGN.md`, `MATRIZ-DE-METRICAS.md`, `wireframes/` na raiz e `original-codex/` são a proposta original do Codex. Não edite. Nada ali vale mais como regra; siga `plan-v2` e `docs/DESENHO-2.0.md`. Onde uma prancha antiga pede um dado que não é medido (tomada, temperatura da CPU), mostre o que é medido e diga o que é.

## Pare e pergunte ao dono antes de

Elevar, instalar ou registrar serviço. Criar pasta em `ProgramData` ou `Program Files`. Mexer em registro, política, plano de energia ou driver. Gerar carga, abrir jogo, transferir arquivos grandes, reiniciar ou suspender. Instalar programa na máquina. Publicar, enviar ou assinar qualquer coisa.

Pode sem perguntar: código, compilação, pacotes NuGet do projeto, testes, sondas sem elevação que só leem.

## Regras que não se negociam

1. Ausência é `NULL` com motivo. Nunca zero, nunca o último valor.
2. Energia e bytes vêm de contador. Queda do contador abre segmento.
3. Duração nunca vem da hora civil.
4. Número na tela tem ID no catálogo. Estimativa diz que é.
5. Nenhuma frase afirma causa.
6. Só o serviço abre o banco. A interface usa o pipe.
7. `Lastro.Core` não referencia Windows, banco nem relógio do sistema.
8. Nenhum driver, injeção, rede, título de janela, linha de comando ou endereço remoto gravado. Única exceção: domínio de destino, opcional e desligado por padrão (DECISION_LOG, 17/12/2026). Rede só para procurar e instalar atualizações, e só no clique da pessoa (DECISION_LOG, 23/12/2026). Consultas sozinhas, só duas: a de versão nova do Lastro, ao abrir e de hora em hora, com chave para desligar (DECISION_LOG, 24/12/2026). E a de versões novas de programas e drivers, uma vez por semana, com intervalo e chave nas Configurações: só procura e avisa, nunca instala nem aceita termos (DECISION_LOG, 28/12/2026).
9. Nunca parar processo, serviço ou sessão ETW de outro programa.
10. Fórmula nova é versão nova de método. A história não muda em silêncio.

## Outros PCs

O app é público. Nada de nome de peça, posição de ventoinha, disco ou pasta fixos no código: descobrir, e explicar o que faltar. Peça desconhecida não recebe comando, e o app diz isso. Chip conhecido em placa não provada passa antes pela conferência (`ControlEngine.Probe`), e o app diz que falta prova. Textos não citam programas de terceiros, salvo os que vêm dentro do Lastro ou de que ele depende. O que só foi provado no PC de referência é descrito assim.

## Trabalho

- Uma tarefa do roteiro por vez. Trilhas paralelas só depois dos contratos congelados e em projetos diferentes.
- Teste que falha primeiro. Resultado esperado calculado por outro caminho.
- Interface: comparar com a prancha e rodar os 18 itens do sistema visual. Mostrar a captura.
- Plano errado? Escreva a evidência, proponha a linha no `DECISION_LOG.md` e siga o que for reversível.
- Relatório de fase com números reais, inclusive os que reprovaram. "Inconclusivo" não é aprovado.
- Sem dependência nova sem dizer licença, tamanho e o que substitui.

## Comandos

Definidos na Fase 0 e mantidos aqui:

```
dotnet build Lastro.sln
dotnet test
dotnet run --project tools/Lastro.Ensaio -c Release      # quedas simuladas, sem hardware
.\instalador\preparar.ps1                                # monta .local/entrega-<versão>
pwsh .\instalador\publicar.ps1 -Exe <instalador> -Notas <arquivo> -Novidades '...' -News '...'   # assina, confere e publica; só com o dono, e nunca pela página do GitHub
.\instalador\telas.ps1 -Versao 2.1.1                    # atualiza só a janela, sem administrador; vale ao reabrir
.\tests\instalador.ps1 -Entrega <pasta> -Anterior <pasta com os programas antigos>
pwsh .\tools\bancada\abrir.ps1 -Atual <instalador> -Saida <pasta nova>   # Windows 11 limpo na Área Restrita; abre janela, avise antes
pwsh .\tools\bancada\chaves.ps1 -Entrega <pasta de preparar.ps1> -Saida <pasta nova>   # clica em cada chave do Otimizar e desinstala programas de ensaio, no mesmo Windows descartável
pwsh .\tools\bancada\quebrar.ps1 -Instalador <Instalar-Lastro-x.y.z.exe> -Saida <pasta nova>   # tenta quebrar o Lastro: todos os botões, ajustes e histórico estragados, processos derrubados. Também só no Windows descartável
pwsh .\tools\bancada\telas.ps1 -Saida <pasta nova>       # grava as telas da página no mesmo Windows descartável; depois, tools/telas/animar.sh
tools/Lastro.Bancada <pasta> [--so-leitura]              # hardware real, elevada: só com o dono
```

As pranchas são refeitas com `sh shoot.sh <chrome-headless-shell.exe>` dentro de `plan-v2/wireframes`.
