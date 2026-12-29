# Sistema visual: A Régua

> **Histórico, não é regra.** Substituído por [DESENHO-2.0](../docs/DESENHO-2.0.md) em 23/12/2026. As pranchas citadas não estão neste repositório.

Era a fonte de verdade sobre aparência. Comportamento em [UX_SPECIFICATION.md](UX_SPECIFICATION.md). Pranchas em wireframes/, geradas por código a partir de um único conjunto de dados que fecha as contas.

## Ideia

A história do PC é uma régua física, e a vida dele está gravada nela. Nas quatro telas, a visão geral fica em y 40 e a régua em y 72, com a mesma altura e o mesmo x inicial. O resto muda embaixo dela. Em Sessões, a régua conta desde o início da sessão e a visão geral dá lugar às abas de tipo. Configurações não tem régua.

A assinatura é a **escala inteira**: um pixel lógico vale sempre uma unidade inteira de tempo. Em 1920 de largura, o gráfico tem 1440, e um dia é exatamente um minuto por pixel. Alargar a janela mostra mais tempo, nunca estica.

| Degrau | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 px vale | 1 s | 5 s | 15 s | 1 min | 7 min | 30 min | 2 h | 8 h | 1 dia | 3 dias |
| 1440 px mostram | 24 min | 2 h | 6 h | 1 dia | 7 dias | 30 dias | 120 dias | 1,3 ano | 3,9 anos | 11,8 anos |

Em 1280 de largura, o gráfico tem 800 e cada degrau vale o dobro: 2 min por pixel mostram o dia e as últimas 2 h 40 de ontem, com os dias escritos na régua e "hoje" ao lado dos totais. Em 7 dias, um dia tem 205,7 px, porque o degrau é de 7 min: as marcas de dia arredondam para o pixel.

## Grade, em pixels lógicos

| | 1920 × 1032 | 1280 × 800 |
| --- | --- | --- |
| Colunas: cabeçalho, gráfico, inspetor | 160, 1440, 320 | 160, 800, 320 |
| Título | 40 | 40 |
| Visão geral e régua | 32, 40 | 28, 36 |
| Trilhas: Eventos, Uso, Energia, Rede, Temperatura | 28, 84, 176, 128, 104 | 26, 60, 136, 92, 80 |
| Tabela | o resto | o resto |
| Estado | 24 | 24 |

Mínimo suportado: 1280 × 720. No monitor de 2560 lógicos, a largura extra vai toda para o gráfico, em múltiplos de 80. O inspetor fica em 320. Espaços: 4, 8, 12, 16, 24. Controles com 28 de altura, alvos do título com 40, linhas de tabela com 28, cabeçalho de tabela com 32.

## Texto

| Uso | Fonte | Tamanho e linha | Peso |
| --- | --- | --- | --- |
| Número principal, no máximo um por tela | Bahnschrift | 24/28 | 400 |
| Título de região | Segoe UI | 16/22 | 600 |
| Corpo, controles, nomes | Segoe UI | 13/18 | 400, 600 |
| Números de tabela e leitura | Bahnschrift, algarismos tabulares | 13/18 | 400 |
| Eixo, régua, legenda | Bahnschrift | 12/16 | 400 |

Nada abaixo de 12. Título da semana em 24/32 Segoe UI, e nessa tela não há outro número principal. Bahnschrift **não tem** − ↓ ↑ → ≈ ≥: esses sinais usam Segoe UI. A fonte vem com o Windows e não é redistribuída. Na mesma linha, alinhar pela linha de base das duas fontes, não pelo topo.

Se a Fase 0 mostrar problema de nitidez no monitor principal, o plano B é Segoe UI em tudo.

## Cor

| Papel | Claro | Escuro |
| --- | --- | --- |
| Gráfico e tabela | `#FAFAFA` | `#1D1E20` |
| Moldura | `#E8E9EA` | `#292A2D` |
| Tinta, secundária, terciária | `#1A1B1D` `#53565B` `#63666C` | `#E6E7E9` `#B0B3B8` `#9DA1A7` |
| Linha | `#C9CBCE` | `#43464B` |
| Borda de controle | `#74787E` | `#80848B` |
| Acento | `#1F5FBF` | `#78A9F5` |
| Energia | `#956300` | `#D0952A` |
| Rede | `#00665C` | `#25937F` |
| Uso | `#B9479A` | `#C86FAD` |
| Campo desligado | `#E8E9EA` | `#161719` |
| Máquina | `#4C4F54` | `#B9BCC1` |
| Crítico | `#B3261E` | `#FF7D70` |
| Linha selecionada | `#D6E2F5` | `#26364F` |
| Hachura: fundo e traço | `#D9DADC` `#9A9DA2` | `#333539` `#70747A` |

Regras:

- Texto ≥ 4,5:1 e marcas ≥ 3:1 nos dois fundos, já calculado.
- Um domínio por gráfico. Alguns pares se confundem para daltônicos (crítico e energia, por exemplo), por isso crítico **sempre** tem forma e todo gráfico tem nome.
- Acento só em seleção, foco e ação principal. "Agora" é a linha de acento, porque é o cursor do tempo.
- Atenção não tem cor: triângulo cheio em tinta. Informação: traço vertical.
- Gráfico e moldura têm contraste baixo entre si (1,16). Em painel TN isso some, então toda fronteira tem linha.
- Tema claro é projetado primeiro. Padrão: seguir o Windows. Alto contraste usa as cores do sistema e mantém as formas.

## Acabamento

Raio 0 em gráfico, trilha e tabela. 3 em controles. 6 em menus e bandeja. Sombra só em menu, a do sistema. Nada de gradiente, desfoque, brilho, textura, cartão, selo, barra lateral ou ícone decorativo. Ícones só para buscar, fixar, congelar, exportar e fechar: 16, traço 1, com nome acessível.

Tabela: só linhas horizontais, sem zebra, números à direita com a unidade no cabeçalho, seta só na coluna ordenada. A proporção é um sublinhado de 2 px sob o número, alinhado à direita, com até 64 px.

## Gramática dos gráficos

| Significado | Desenho |
| --- | --- |
| Medido | Linha sólida de 1,5. Agregado ganha envelope de mínimo e máximo |
| Estimado | Centro tracejado 6/3 com faixa e bordas. Barra: contorno com hachura na cor do domínio |
| Sem leitura | A linha para. Campo hachurado neutro, postes nas pontas, "sem leitura, 22 min" se couber |
| Desligado confirmado | Campo liso na cor "campo desligado", "desligado, 7 h 10" |
| Desligado deduzido | Igual, com borda crítica e "último sinal 17:11:38" |
| Com alguém, sem entrada, bloqueado | Barra cheia de 14, barra vazada de 5, linha fina |
| Comparação | A na cor do domínio, 2 px. B em tinta secundária, pontilhado 2/3. As letras A e B no fim de cada linha |
| Trecho fora da comparação | Hachura por cima, com o motivo escrito |
| Época ou mudança | Linha vertical pontilhada com o nome em cima |
| Zero medido | Desenhado na linha de base |

Sem suavização. No máximo 4 linhas horizontais de grade. O valor fica no cabeçalho da trilha, à direita, na altura da linha, nunca sobre os dados. Só os gráficos de Máquina, sem cabeçalho ao lado, escrevem o valor dentro. Nunca dois eixos. Energia e temperatura são linhas. kWh e GB por período são barras que começam em zero. Rede espelha recebido e enviado em uma base só, com a **mesma escala em raiz quadrada** nos dois lados e o texto "escala em raiz" no cabeçalho. Sem isso, 10 Mbit/s somem ao lado de um download de 300.

Na tela do dia, a trilha de Energia mostra só o medido. A faixa da tomada aparece como número no cabeçalho e no inspetor. Duas faixas sobrepostas foram testadas nas pranchas e ficaram ilegíveis. O gráfico da tomada existe quando a pessoa troca a trilha para "Tomada".

## Movimento

Dados, cursor, zoom, abas e teclado: 0 ms. Menus: 120 ms. Gaveta do inspetor, só em janela estreita: 160 ms. Tudo 0 quando o Windows está com animações desligadas. Não há animação de entrada nem esqueleto de carregamento.

## Verificação por captura de tela

Qualquer item que falhe bloqueia a entrega.

1. O mesmo instante tem o mesmo x (±1 px) na visão geral, na régua e em cada trilha.
2. A régua aparece nas quatro telas, em y 72, com data e escala.
3. No máximo um número ≥ 24. Nenhuma fileira de indicadores iguais.
4. Zero gradiente, desfoque ou brilho. Sombra só em menu.
5. Nenhum raio acima de 3 fora de menus.
6. Nenhuma caixa com borda dentro de outra.
7. Acento só em seleção, foco, agora e ação principal.
8. Cada gráfico tem uma cor de domínio e um eixo com unidade.
9. Em tons de cinza, medido, estimado, sem leitura e desligado continuam distintos.
10. Nenhuma linha de dados cruza um vazio.
11. Toda estimativa diz que é, ao lado do valor.
12. Números alinhados por coluna, com vírgula decimal.
13. Nenhum ícone decorativo ou com dois sentidos.
14. Nenhum texto menor que 12.
15. Em 1920 × 1032, o Registro mostra ≥ 11 linhas de tabela quando há dados.
16. Fronteiras visíveis no painel TN, olhando de cima e de baixo.
17. Curva, leitura e tabela com "Outros" fecham em ±1%.
18. Com o nome coberto, parece um gravador de tempo, não um painel genérico.

**Teste que pode derrubar a direção:** cinco quedas simuladas, mostradas na régua e em uma lista. Se a régua não levar à explicação mais rápido na maioria delas, a direção volta para a mesa antes da Fase 1.
