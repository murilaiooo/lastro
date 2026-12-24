# Lastro: plano v2

Plano revisado de um aplicativo pessoal que grava e explica a história de um PC Windows. Substitui a proposta do Codex, guardada intacta em [../original-codex/](../original-codex/).

**Estado em 16/12/2026:** instalada a 1.6.0 (Fases 2 a 8, banco v6), em 16/12/2026. Resultados: [fase-0-1.4.0](../docs/resultados/fase-0-1.4.0.md), [fase-1-1.5.0-rc1](../docs/resultados/fase-1-1.5.0-rc1.md) e [fases-2-a-8-1.6.0](../docs/resultados/fases-2-a-8-1.6.0.md).

| Versão | O que trouxe | Relatório |
| --- | --- | --- |
| 1.0 | Gravador e telas | [fase-0](../docs/resultados/fase-0.md), [fase-1-curta](../docs/resultados/fase-1-curta.md) |
| 1.1 | Mais dados e ajustes | [versao-1.1](../docs/resultados/versao-1.1.md) |
| 1.2 | Rede por aplicativo e gráfico de investigação (P0) | [rede-p0](../docs/resultados/rede-p0.md) |
| 1.3 | Sensores, séries térmicas compactadas e cota | [relatório da 1.3](../docs/resultados/termica-1.3.md) |
| 1.4.0-rc.1 | Auditoria, candidata de leitura física e paridade simulada | [paridade](../docs/resultados/paridade-1.4-rc1.md), [segurança térmica](../docs/resultados/seguranca-termica-candidata.md), [validação física](../docs/resultados/validacao-fisica-1.4-rc1.md) |

**Em aberto:** R10 (precisão da rede sob carga), gravação e recursos em uso real por 24 h e 72 h, jogo, leitor de tela e monitor a 150 %. O controle de ventoinhas físicas permanece bloqueado até haver evidência de recuperação autônoma por peça. Os marcos históricos abaixo descrevem requisitos e fases, não o estado da instalação.

## O plano em dez linhas

1. O PC desliga sozinho cerca de uma vez a cada dez dias, e o Windows não diz por quê. O gravador de voo vem primeiro.
2. Três processos: serviço com permissão mínima, agente leve na bandeja, interface aberta só quando preciso.
3. C# com .NET 10, WPF e SQLite. Nenhum driver.
4. Energia da CPU e da GPU por contador acumulado, sem admin. A tomada é uma faixa estimada até haver medidor.
5. Uma linha a cada 2 s, gravada de verdade a cada 2 s.
6. Minuto do PC guardado para sempre. Dez anos cabem em 2,2 a 3,3 GB, pelo cálculo.
7. Uma régua de tempo é a tela, a navegação e a identidade.
8. Quatro destinos: Registro, Sessões, Máquina, Resumo.
9. Nada sai do PC, nada afirma causa, toda ausência aparece.
10. Cada requisito tem prova, e cada prova tem número.

## Ordem de leitura

| Para | Leia |
| --- | --- |
| Decidir | [AUDIT_REPORT](AUDIT_REPORT.md), [PRODUCT_SPEC](PRODUCT_SPEC.md), [pranchas](wireframes/) |
| Construir | [AGENTS](../AGENTS.md), [IMPLEMENTATION_ROADMAP](IMPLEMENTATION_ROADMAP.md), [ARCHITECTURE](ARCHITECTURE.md) |
| Dados | [DATA_COLLECTION](DATA_COLLECTION.md), [METRICS_CATALOG](METRICS_CATALOG.md), [ANALYTICS_ENGINE](ANALYTICS_ENGINE.md), [DATABASE_DESIGN](DATABASE_DESIGN.md), [schema_v1.sql](schema/schema_v1.sql), [v2](schema/schema_v2.sql), [v3](schema/schema_v3.sql) |
| Tela | [DESIGN_SYSTEM](DESIGN_SYSTEM.md), [UX_SPECIFICATION](UX_SPECIFICATION.md) |
| Provar | [PERFORMANCE_BUDGET](PERFORMANCE_BUDGET.md), [SECURITY_MODEL](SECURITY_MODEL.md), [TESTING_AND_ACCEPTANCE](TESTING_AND_ACCEPTANCE.md) |
| Conferir | [DECISION_LOG](DECISION_LOG.md), [RESEARCH_SOURCES](RESEARCH_SOURCES.md), [ENVIRONMENT](ENVIRONMENT.md) |

Cada assunto mora em um só arquivo. Os outros apontam para ele.
