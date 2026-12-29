# Lastro: guia para agentes

Gravador de voo e histórico de um PC Windows. Lê sensores, comanda ventoinhas e luzes, e ajusta o Windows. Os dados ficam no PC. App público, feito para PCs diferentes. Interface em português do Brasil e inglês: por dentro tudo é português, e `Lang.Show` traduz só na saída, por `src/Lastro.Contracts/en.tsv`. Texto novo sem linha em inglês não passa no teste.

## Onde está a verdade

Quando dois textos discordam, vale o que o dono pediu por último, depois a decisão mais nova no `DECISION_LOG.md`, depois este arquivo. Abra só o que a tarefa pede.

| Assunto | Arquivo |
| --- | --- |
| O que fazer agora | O pedido do dono e as [issues abertas](https://github.com/murilaiooo/lastro/issues) |
| Por que é assim, e o que mudou | `plan-v2/DECISION_LOG.md`. É longo: procure pelo assunto, e a data mais nova vale |
| Processos, projetos, pipe, instalador | `plan-v2/ARCHITECTURE.md` |
| APIs e cadências | `plan-v2/DATA_COLLECTION.md` |
| Significado dos números | `plan-v2/METRICS_CATALOG.md` |
| Esquema, retenção, backup | `plan-v2/DATABASE_DESIGN.md` e `plan-v2/schema/schema_v1.sql` a `schema_v6.sql` |
| Fórmulas e limiares | `plan-v2/ANALYTICS_ENGINE.md` |
| Aparência, layout e menus | `docs/DESENHO-2.0.md` |
| Ajustes do Windows (Otimizar) | `docs/OTIMIZACOES.md` |
| Limites de custo | `plan-v2/PERFORMANCE_BUDGET.md` |
| Permissões e proibições | `plan-v2/SECURITY_MODEL.md` |
| Provas | `plan-v2/TESTING_AND_ACCEPTANCE.md` |
| Ventoinhas, privacidade e como colaborar | `CONTRIBUTING.md` |

São só história, e não valem como regra: `plan-v2/IMPLEMENTATION_ROADMAP.md`, `PRODUCT_SPEC.md`, `UX_SPECIFICATION.md` e `DESIGN_SYSTEM.md`, a proposta original do Codex e as pranchas. As duas últimas não estão neste repositório.

## Pare e pergunte ao dono antes de

No PC de alguém: elevar, instalar programa ou serviço, criar pasta em `ProgramData` ou `Program Files`, mexer em registro, política, plano de energia ou driver, gerar carga, abrir jogo, transferir arquivos grandes, reiniciar ou suspender. Publicar, enviar ou assinar qualquer coisa.

Uma autorização permanente do dono conta como resposta: não pergunte de novo o que ela já cobre. Quem colabora de fora não publica versões.

Pode sem perguntar: código, compilação, pacotes NuGet do projeto, testes, sondas sem elevação que só leem. A bancada do Windows descartável (`tools/bancada`) também, com aviso antes, porque abre janela.

## Regras que não se negociam

1. Ausência é `NULL` com motivo. Nunca zero, nunca o último valor.
2. Energia e bytes vêm de contador. Queda do contador abre segmento.
3. Duração nunca vem da hora civil.
4. Número na tela tem ID no catálogo. Estimativa diz que é.
5. Nenhuma frase afirma causa.
6. Só o serviço abre o banco. A interface usa o pipe.
7. `Lastro.Core` não referencia Windows, banco nem relógio do sistema.
8. Nada de injeção em outro programa. Nunca gravar título de janela, linha de comando ou endereço remoto. Única exceção: domínio de destino, opcional e desligado por padrão (DECISION_LOG, 17/12/2026).
   - **Driver:** só o PawnIO, opcional, instalado pelo winget com a escolha da pessoa (DECISION_LOG, 24/12/2026). Em notebook, vale também o driver do fabricante que já está nele, como o da ASUS (28/12/2026). O Lastro não traz driver no pacote. Sem ele, o app abre e diz o que falta.
   - **Rede:** só para procurar e instalar atualizações, no clique da pessoa. Consultas sozinhas, só duas, cada uma com chave para desligar: a versão nova do Lastro, ao abrir e de hora em hora (24/12/2026), e versões novas de programas e drivers, uma vez por semana, com intervalo ajustável (28/12/2026). Elas só procuram e avisam: nunca instalam nem aceitam termos.
9. Nunca parar processo, serviço ou sessão ETW de outro programa.
10. Fórmula nova é versão nova de método. A história não muda em silêncio.

## Outros PCs

O app é público. Nada de nome de peça, posição de ventoinha, disco ou pasta fixos no código: descobrir, e explicar o que faltar. Peça desconhecida não recebe comando, e o app diz isso. Chip conhecido em placa não provada passa antes pela conferência (`ControlEngine.Probe`), e o app diz que falta prova. Textos não citam programas de terceiros, salvo os que vêm dentro do Lastro ou de que ele depende. O que só foi provado no PC de referência é descrito assim.

## Trabalho

- Faça só o que foi pedido. Ideia extra vira sugestão, não código.
- Prove o que mudou e o que isso pode afetar, uma vez. A bancada inteira é para mudança no instalador, no serviço ou no comando das ventoinhas. Diga o que não foi testado.
- Teste que falha primeiro. Resultado esperado calculado por outro caminho.
- Interface: seguir `docs/DESENHO-2.0.md` e olhar a captura nos tamanhos e temas que a mudança afeta.
- Plano errado? Escreva a evidência, proponha a linha no `DECISION_LOG.md` e siga o que for reversível.
- Resultado com números reais, inclusive os que reprovaram. "Inconclusivo" não é aprovado.
- Sem dependência nova sem dizer licença, tamanho e o que substitui.

## Comandos

```
dotnet build Lastro.sln
dotnet test
dotnet run --project tools/Lastro.Ensaio -c Release      # quedas simuladas, sem hardware
.\instalador\preparar.ps1                                # monta .local/entrega-<versão>
pwsh .\instalador\publicar.ps1 -Exe <instalador> -Notas <arquivo> -Novidades '...' -News '...'   # assina, confere e publica; só com autorização do dono, e nunca pela página do GitHub
.\instalador\telas.ps1 -Versao <x.y.z>                    # atualiza só a janela, sem administrador; vale ao reabrir
.\tests\instalador.ps1 -Entrega <pasta> -Anterior <pasta com os programas antigos>
pwsh .\tools\bancada\abrir.ps1 -Atual <instalador> -Saida <pasta nova>   # Windows 11 limpo na Área Restrita; abre janela, avise antes
pwsh .\tools\bancada\chaves.ps1 -Entrega <pasta de preparar.ps1> -Saida <pasta nova>   # clica em cada chave do Otimizar e desinstala programas de ensaio, no mesmo Windows descartável
pwsh .\tools\bancada\quebrar.ps1 -Instalador <Instalar-Lastro-x.y.z.exe> -Saida <pasta nova>   # tenta quebrar o Lastro: todos os botões, ajustes e histórico estragados, processos derrubados. Também só no Windows descartável
pwsh .\tools\bancada\telas.ps1 -Saida <pasta nova>       # grava as telas da página no mesmo Windows descartável; depois, tools/telas/animar.sh
tools/Lastro.Bancada <pasta> [--so-leitura]              # hardware real, elevada: só com o dono
```
