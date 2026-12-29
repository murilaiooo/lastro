# Desenho do Lastro 2.0

Vale desde 23/12/2026 e substitui o `DESIGN.md` da raiz. Os valores de cor, letra e espaço moram em `src/Lastro.App/Theme.xaml`; este texto diz o porquê.

## Ideia

Um instrumento, não um painel de propaganda. O lastro é o peso que mantém o navio direito: a tela fica quieta e só chama quando algo sai do lugar.

## Estrutura

- **Doze assuntos no topo**: Painel, Refrigeração, Desempenho, Luzes, Rede, Drivers, Programas, Otimizar, Jogos, Uso, Histórico, Configurações. A lista que vale está em `src/Lastro.App/MainWindow.cs`. Sem barra lateral: a largura é dos gráficos e tabelas.
- **Régua de agora**, logo abaixo, igual em todas as telas: processador, placa de vídeo, ventoinhas (e quem as comanda), memória, rede e programa na frente.
- **Painel configurável**: cada pessoa escolhe os blocos e a ordem.
- **Refrigeração**: um cartão por ventoinha, com rotação, porcentagem e uma lista só: automático, velocidade fixa ou curva. Embaixo, um cartão por curva. O resto fica atrás dos três pontos ou dentro do cartão.

## Modo simples

É o que abre. Serve a quem nunca viu um monitor de PC.

- **Doze assuntos**: Início, Ventoinhas, Temperaturas, Peças, Luzes, Drivers, Internet, Programas, Otimizar, Jogos, Histórico, Configurações.
- Cada tela começa com a resposta em uma frase ("Temperaturas normais", "O próprio PC está cuidando das ventoinhas") e só depois mostra os números.
- **Ventoinhas é escolher um modo**: automático, silencioso, equilibrado, refrigerado ou um perfil da pessoa. A faixa diz o que o modo pediria agora e o que protege o PC, e o botão ao lado dela é a confirmação.
- Palavra técnica não entra: nada de curva, histerese, Tctl, VRM, firmware ou cobertura.
- O avançado fica em um botão no fim da tela e abre a tela completa, com "Voltar". Nada foi retirado.
- **A resposta mora em uma faixa escura com ondas**, na cor da área, nos dois temas. O seletor de período fica dentro dela. O nome da tela não se repete: a aba já diz. O véu escuro acompanha o texto, e nenhuma onda passa atrás de letra.
- **Início**: a frase, três números grandes, o modo das ventoinhas e as luzes em um clique, o calor e quem pesou nos últimos 10 minutos, e uma linha com memória, disco, internet, energia e tempo de uso. O fundo é a Maré ou a Aurora, com a cor das luzes ou da temperatura e o ritmo do uso do PC.
- **Busca no topo** (Ctrl+K ou Ctrl+F): a pessoa escreve o que sente, como "barulho" ou "disco cheio", e chega à tela. Nada do que ela digita é guardado.
- **A tela cresce com a janela**: letra, gráficos e espaços aumentam juntos em janelas grandes. Dá para escolher o tamanho em Configurações.
- "Mostrar tudo sempre", em Configurações, troca para o menu completo descrito acima.

## Cor por área

Desde 23/12/2026, cada área do PC tem uma cor, a mesma em todas as telas e no menu completo.

| Área | Clara | Escura |
| --- | --- | --- |
| Processador | `#257DE0` | `#4A94EA` |
| Placa de vídeo | `#1F8A2E` | `#3FAE4C` |
| Ventoinhas | `#D6498A` | `#E2508F` |
| Memória | `#7A4FD0` | `#9F80EE` |
| Disco | `#E0601C` | `#E8702E` |
| Internet | `#00A3A8` | `#19A9AD` |
| Energia | `#B98200` | `#C79210` |

- A ordem foi conferida com o verificador de paletas, nos dois temas, para visão comum e daltonismo entre vizinhas. Sete cores não se distinguem todas duas a duas para quem é daltônico: por isso o nome da área está sempre escrito.
- A cor fica no gráfico e no quadradinho ao lado do nome. O texto usa tinta. Verde, amarelo e vermelho de estado vêm sempre com a palavra.
- Tempo de uso e placa-mãe usam cinza azulado, neutro.
- Duas linhas da mesma área (baixar e enviar, ler e gravar) usam dois tons da cor dela.
- **Gráfico ao vivo**: os últimos 10 minutos, sem eixo, com a linha interrompida onde não houve leitura. O mouse diz o valor e a hora. Em temperatura, uma linha tracejada marca onde começa o quente.
- Os gráficos crescem até preencher a janela.
- **Linha suave que não mente**: a curva passa pelas leituras e nunca vai além da vizinha maior ou menor. Quando há leituras demais para a largura, cada trecho mantém no lugar o seu maior e o seu menor valor, e uma faixa clara mostra os dois. Falta de leitura continua interrompendo a linha.
- **A curva de comando das ventoinhas fica com retas**, porque é assim que a velocidade é calculada.

## Regras

1. Cartão só quando há algo para separar. O padrão é linha fina e espaço.
2. Cor é informação: séries de gráfico, atenção e erro. Degradê só no preenchimento dos gráficos, sempre na cor da área, e na faixa com ondas do modo simples.
3. Número grande só na régua e onde a pessoa vai para ler aquele número.
4. Ícone só onde a palavra não cabe ou para atenção.
5. Tabela perde colunas pela direita quando a janela encolhe. Nunca o nome, nunca a coluna que ordena.
6. Ausência aparece como traço, com o motivo. Nunca zero.
7. Janela mínima de 750 × 500. Tema claro e escuro com o mesmo cuidado. Tudo alcançável pelo teclado.
8. Movimento só responde a uma ação e respeita a preferência do Windows. Exceções: a tela Luzes, onde a luz em movimento é o conteúdo, e as ondas do modo simples. Nas duas valem palco escuro nos dois temas, degradê e movimento contínuo, com botão para parar em Configurações. Com a janela coberta ou minimizada, tudo para.

## Como conferir

`Lastro.exe --dev --captura <pasta>` com `--escuro` ou `--claro` e `--largo`, `--estreito` ou `--minimo`. `--simples` ou `--completo` escolhe o modo sem mudar a preferência. `--termica`, junto de `--completo`, percorre Refrigeração com a placa simulada.
