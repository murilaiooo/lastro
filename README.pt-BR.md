<p align="center"><img src="docs/images/banner.pt-BR.png" alt="Banner do Lastro: curvas de temperatura ao longo do tempo ao lado do nome do projeto" width="100%"></p>

<p align="center"><a href="README.md">English</a> · <b>Português</b></p>

<p align="center"><a href="https://murilaiooo.github.io/lastro/#pt"><b>Conheça o site do Lastro</b></a></p>

<p align="center"><a href="https://murilaiooo.github.io/lastro/#video-pt"><img src="docs/imagens/video.webp" alt="Vídeo de apresentação do Lastro: uma linha só vira a maré, o gráfico de temperatura, as ventoinhas com luzes e, no fim, o desenho inteiro" width="800"></a><br><a href="https://murilaiooo.github.io/lastro/#video-pt"><b>Assista ao vídeo em 4K, com som</b></a></p>

# Lastro

Monitor e histórico de hardware para PCs com Windows 11, em português do Brasil e em inglês. Grava temperaturas, ventoinhas, energia, rede e uso dos programas, e pode comandar as ventoinhas. Os dados ficam no próprio PC. Ao abrir e de hora em hora ele pergunta a esta página se saiu versão nova, e dá para desligar. Fora isso, a internet só é usada quando você clica para procurar ou instalar alguma coisa.

![Início do Lastro ao vivo: uma frase diz se está tudo certo, e os modos das ventoinhas e as luzes ficam a um clique](docs/imagens/inicio.gif)

*Todas as telas desta página usam dados inventados e uma placa simulada. Nenhum número é de um PC real.*

## Baixar e instalar

**[Baixar o instalador](https://github.com/murilaiooo/lastro/releases/latest)**: na página que abre, em **Assets**, clique em `Instalar-Lastro-2.12.0.exe`. Para Windows 11 de 64 bits. São 62 MB e não precisa baixar mais nada antes.

![O instalador: explica cada permissão, instala e avisa quando está pronto](docs/imagens/instalador.gif)

1. Abra o arquivo baixado e clique em **Começar**.
2. Leia o que o Lastro precisa. Cada permissão diz para que serve, e as opcionais têm uma chave.
3. Clique em **Instalar**. O Windows pergunta uma vez se você permite: responda **Sim**.
4. Em cerca de um minuto aparece **Tudo pronto**. O Lastro procura as peças sozinho e esconde o que o seu PC não tem.

**O Windows pode mostrar "O Windows protegeu o computador".** Isso acontece porque o instalador ainda não tem assinatura digital paga, então o Windows não conhece o autor. Não desligue nenhuma proteção. Se você baixou desta página e quer continuar, clique em **Mais informações** e em **Executar assim mesmo**. Na dúvida, não abra.

**Com o Controle Inteligente de Aplicativos ligado, o Lastro ainda não instala.** Essa proteção do Windows 11 vem ligada em alguns PCs novos e recusa programas sem assinatura digital reconhecida. O instalador percebe, explica e para antes de mudar qualquer coisa. Não desligue a proteção por causa dele: a assinatura está sendo estudada.

<details>
<summary>Conferir se o arquivo é o mesmo que foi publicado</summary>

Abra o Terminal na pasta do arquivo e compare o resultado com o que está no `.sha256` da mesma página:

```powershell
Get-FileHash .\Instalar-Lastro-2.12.0.exe
```

</details>

**Depois disso, as versões novas chegam por dentro do Lastro**: o botão da versão, na barra de cima, vira **Atualizar**, você clica, aceita o aviso do Windows, e ele abre de novo já atualizado. Se a versão nova não funcionar, a anterior volta sozinha. O Lastro só aceita arquivo com a assinatura do projeto. Quem tem a 2.5.1 ou anterior precisa baixar por aqui mais esta vez.

**Se algo falhar no meio**, o instalador desfaz o que fez e deixa o PC como estava. **Para tirar**, use Configurações do Windows, Aplicativos instalados, Lastro. As ventoinhas voltam para o controle do próprio PC, e você escolhe se apaga o histórico.

### O que o instalador pede, e por quê

| Permissão | Para quê | Dá para recusar? |
| --- | --- | --- |
| Funcionar em segundo plano | Um serviço grava o histórico com a janela fechada | Não |
| Ler as peças como administrador | Várias temperaturas só respondem assim | Não |
| Abrir junto com o Windows | O ícone ao lado do relógio, com os avisos | Sim, no Windows, em Aplicativos de inicialização |
| Driver [PawnIO](https://pawnio.eu) | Ler a temperatura do processador. É de outro autor, gratuito, e baixado do endereço oficial dele | Sim |
| Poder cuidar das ventoinhas | Já começa no modo Padrão, que serve para a maioria dos PCs, e volta ao automático com um clique | Sim |

## Em notebook

![O Início num notebook: bateria no lugar das ventoinhas](docs/imagens/notebook-inicio.gif)

- Mostra a bateria: carga, quanto deve durar, quanto está gastando, saúde e cargas completas, conforme o que ela informa
- Placa de vídeo integrada, dedicada ou as duas. A dedicada que o Windows desligou para poupar bateria aparece como dormindo, e o Lastro não a acorda
- Ventoinhas: rotação, gráfico ao vivo e os mesmos modos prontos do PC de mesa, nos modelos que o Lastro sabe comandar. Nos outros, a tela mostra o que dá para ler e diz por que não há comando
- As luzes somem do menu quando o Lastro não as alcança
- Temperatura que o notebook não informa aparece como falta, com o motivo

**Nenhum notebook de verdade foi testado ainda.** As contas foram provadas com dados simulados, e o instalador, em Windows limpos e descartáveis. Se o seu for o primeiro, [conte como foi](https://github.com/murilaiooo/lastro/issues/new/choose).

<details>
<summary>Mais telas em notebook</summary>

| | |
| --- | --- |
| **Peças, com a bateria**<br>![Peças, com a bateria](docs/imagens/notebook-simples-pecas.gif) | **Temperaturas**<br>![Temperaturas](docs/imagens/notebook-temperaturas-simples.gif) |

</details>

## Estado da 2.12.0

As ventoinhas foram provadas com o programa instalado: seis ventoinhas reais obedeceram e voltaram ao firmware quando o programa foi morto de propósito. **Ainda não troque seu controle de ventoinhas por ele**: faltam suspensão, hibernação e vários dias de uso. Ligando o PC do zero, o serviço abriu em 18 segundos e as ventoinhas entraram nas curvas em cerca de 24, numa medição só. Os números estão em [docs/resultados](docs/resultados/ventoinhas-fisico-2.0.md).

## Funciona no meu PC?

O Lastro foi feito e provado em **um PC só**: Ryzen 9000, GeForce RTX 5060, placa-mãe MSI MAG B650 TOMAHAWK WIFI e Windows 11. Nos outros ele procura o que existe e explica o que falta, mas **ninguém provou ainda**. Se você testar, [conte como foi](https://github.com/murilaiooo/lastro/issues/new/choose).

| Recurso | Provado | Deve funcionar, sem prova | Ainda não |
| --- | --- | --- | --- |
| Uso, programas, internet, histórico, discos | O PC acima | Qualquer PC com Windows 11 de 64 bits | Windows 10 e ARM não foram tentados |
| Temperatura do processador | Ryzen 9000 | Ryzen e Threadripper de famílias próximas; Intel com sensor do conjunto | AMD antigos |
| Consumo do processador | Ryzen 9000 | Onde o Windows mostrar o contador de energia | |
| Temperatura, potência e ventoinhas da placa de vídeo | GeForce RTX 5060 | Outras GeForce | Radeon e Intel: uso e, onde o Windows informar, temperatura. Sem potência nem ventoinhas |
| Ventoinhas da placa-mãe | MSI MAG B650 TOMAHAWK WIFI (MS-7D75) | Outras MSI com chip NCT6687D; ASUS e ASRock com chip Nuvoton NCT6779D a NCT6799D; Gigabyte com chip ITE IT8620E a IT8696E | NCT6683D, NCT6686D e o NCT6687D fora da MSI: só leitura. Outros chips: nada é lido nem comandado |
| Tensões da placa-mãe | A mesma MSI | | Qualquer outra |
| Luzes da placa-mãe | A mesma MSI | | Qualquer outra |
| Ventoinhas de notebook | | Comandar: Lenovo ThinkPad, Legion e LOQ; ASUS ROG e TUF; Acer Predator e Nitro; HP OMEN e Victus; Alienware e Dell G; alguns Dell Latitude e Precision; MSI. Só nos modelos em que o firmware responde como esperado | Comandar outros notebooks: não se conhece um jeito seguro. Onde o fabricante oferece, a rotação aparece |
| Bateria | | Notebooks com Windows 11, conforme o que a bateria informa | |
| Temperatura da memória | DDR5 em plataforma AMD | | Intel e DDR4 |

**Em placa ainda não provada, a ventoinha precisa mostrar que obedece.** O Lastro pede mais velocidade e olha a rotação. Se ela não acompanha, se a leitura some ou se o PC esquenta antes disso, a ventoinha volta para a placa. Conector que parece bomba de água não é tocado, e nenhuma ventoinha fica abaixo de 30 %. O que o Lastro não conhece nunca recebe comando. Em **Configurações, Sobre** há um relatório de compatibilidade, sem dados pessoais, para copiar e colar na página do projeto.

## Tudo o que ele faz

Vale para a versão 2.12.0. O sinal 🧪 marca o que está pronto, mas **ainda falta provar em uso real**.

**Vá direto para:** [Instalar](#baixar-e-instalar) · [Notebook](#em-notebook) · [Ventoinhas](#ventoinhas) · [Temperaturas](#temperaturas) · [Peças e discos](#peças-e-discos) · [Drivers e atualizações](#drivers-e-atualizações) · [Energia](#energia) · [Internet](#internet) · [Programas e uso](#programas-e-uso) · [Otimizar o Windows](#otimizar-o-windows) · [Jogos](#jogos) · [Histórico](#histórico-e-problemas) · [Avisos](#avisos-e-ícone-ao-lado-do-relógio) · [Aparência](#aparência-e-facilidade) · [Dados](#seus-dados) · [Automação](#automação) · [**O que vem por aí**](#o-que-vem-por-aí)

### Ventoinhas

![Ventoinhas com o modo Silencioso ligado: a rotação sobe quando o PC esquenta](docs/imagens/ventoinhas-modos.gif)

- Rotação de cada ventoinha ao vivo, com gráfico e histórico
- Modos prontos: Automático do PC, Silencioso, Equilibrado e Refrigerado
- Velocidade fixa ou curva para cada ventoinha
- 🧪 Curvas de vários tipos: gráfico com pontos, linear, gatilho, automática, combinada e a que acompanha outra ventoinha
- 🧪 Sensores criados por você: o maior, a média, a diferença, com ajuste em graus ou lido de um arquivo
- 🧪 Resposta suave, para a ventoinha não ficar acelerando e freando
- 🧪 Calibração e detecção de qual medidor é de qual ventoinha
- Perfis: salvar, trocar, exportar e importar curvas de outro programa
- Proteção: leitura que falha ou temperatura alta demais acelera a ventoinha ou a devolve ao automático

O comando passou em seis ventoinhas reais, com falhas provocadas de propósito ([resultado](docs/resultados/ventoinhas-fisico-2.0.md)). Reiniciar passou uma vez: as curvas voltaram sozinhas. Ainda faltam suspender, hibernar e o uso por vários dias. **Não troque seu controle de ventoinhas por ele ainda.** Só uma placa-mãe foi provada: veja [Funciona no meu PC?](#funciona-no-meu-pc).

<details>
<summary>Mais telas de ventoinhas</summary>

| | |
| --- | --- |
| **Um cartão por ventoinha**<br>![Um cartão por ventoinha](docs/imagens/ventoinhas-comando.gif) | **Arrastar a curva**<br>![Um ponto da curva é arrastado](docs/imagens/ventoinhas-curvas.gif) |
| **Escolha inicial**<br>![Escolha inicial](docs/imagens/ventoinhas-inicio.gif) | **Ajustes de uma ventoinha**<br>![Ajustes de uma ventoinha](docs/imagens/ventoinhas-detalhe.gif) |
| **Começar um perfil**<br>![Começar um perfil](docs/imagens/ventoinhas-perfis.gif) | **Calibração em etapas**<br>![Calibração em etapas](docs/imagens/ventoinhas-calibracao.gif) |

</details>

### Temperaturas

![Temperaturas ao vivo: cada peça com uma palavra e um gráfico](docs/imagens/temperaturas-simples.gif)

- Processador, placa de vídeo, placa-mãe, SSD e HD, conforme o que cada peça informa
- Uma palavra para cada peça: normal, quente ou muito quente
- Gráfico ao vivo e histórico, com mínima, média e máxima
- Comparação com outro período, ou junto com potência, uso e ventoinhas
- Alertas por sensor: acima, abaixo, parado ou sem leitura
- Temperatura dos pentes de memória DDR5

<details>
<summary>Mais telas de temperaturas</summary>

| | |
| --- | --- |
| **Todos os sensores**<br>![Todos os sensores](docs/imagens/temperaturas.gif) | **Alertas por sensor**<br>![Alertas por sensor](docs/imagens/temperaturas-alertas.gif) |

</details>

### Peças e discos

![Peças: a ficha de cada uma e a saúde dos discos](docs/imagens/simples-pecas.gif)

- Uso do processador, da placa de vídeo e da memória, com histórico
- Velocidade (clock) do processador e da placa de vídeo, e o uso de cada núcleo
- Espaço livre e quem mais leu e gravou em cada período
- Ficha do processador, da placa de vídeo, dos pentes de memória e da placa-mãe
- Saúde de todos os discos, NVMe e SATA, com nota simples: bom, atenção ou ruim
- Lista das peças, da BIOS e dos drivers, com o que mudou
- 🧪 Tensões medidas pela placa-mãe, ao vivo: 12 V, 5 V, 3,3 V, processador e memória. Sem histórico, e só na MSI provada

<details>
<summary>Mais telas de peças e discos</summary>

| | |
| --- | --- |
| **Resumo**<br>![Resumo](docs/imagens/hardware.gif) | **Processador**<br>![Processador](docs/imagens/hardware-processador.gif) |
| **Placa de vídeo**<br>![Placa de vídeo](docs/imagens/hardware-video.gif) | **Memória**<br>![Memória](docs/imagens/hardware-memoria.gif) |
| **Discos**<br>![Discos](docs/imagens/hardware-discos.gif) | **Espaço e saúde dos discos**<br>![Espaço e saúde dos discos](docs/imagens/armazenamento.gif) |

</details>

### Luzes

![Luzes: o desenho se move entre as ventoinhas, igual ao que vai para o PC](docs/imagens/luzes.gif)

- 26 desenhos que usam todas as ventoinhas como uma tela só, cada uma com o seu papel. No eclipse, a de cima é o Sol, a de baixo é o horizonte e as de trás são o céu com estrelas. No prisma, a luz branca vem de trás e se abre em cores na frente. Tem também lâmpada de lava, buraco negro, maré, vaga-lumes, seda, aurora e outros
- Cada desenho tem as suas próprias cores. Em 16 deles dá para trocar pela sua, e o Lastro cria sombra, vizinha e brilho a partir dela
- 🧪 A temperatura do processador vira um termômetro que sobe de uma ventoinha para a outra
- 🧪 Cinco efeitos seguem a música que está tocando: batida, equalizador, cometa, fogos e fogo dançante. A Balada sorteia entre os cinco e troca junto com a batida. O som é ouvido só na hora, dentro do PC: nada é gravado nem enviado, e o microfone não é usado
- Movimento suave: nenhuma luz muda mais que um quinto da escala de um quadro para o outro, e um teste confere isso em cada desenho, menos nos que seguem o som
- 🧪 Você diz onde ficam as suas: o Lastro acende cada ventoinha de uma cor, e você aponta o lugar. De uma a oito
- As ventoinhas aparecem no lugar que têm no PC, com a mesma conta que vai para as luzes de verdade
- Os efeitos originais da placa continuam lá. Eles funcionam com o Lastro fechado e, 🧪 se você quiser, ficam gravados para quando o PC liga
- Cor, velocidade, brilho, três perfis, roda de cores e a volta às luzes de antes do Lastro

Os desenhos precisam do ícone do Lastro aberto.

Funciona na MSI MAG B650 TOMAHAWK WIFI. A placa aceitou e confirmou os efeitos testados. Não precisa do programa do fabricante: se ele estiver aberto, manda nas mesmas luzes, e vale a última mudança. Outra placa-mãe ainda não tem luzes no Lastro. Luzes de memória, teclado e mouse ficam de fora.

<details>
<summary>Mais telas de luzes</summary>

| | |
| --- | --- |
| **Todos os efeitos**<br>![Todos os efeitos](docs/imagens/luzes-avancado.gif) | **Onde ficam as suas ventoinhas**<br>![Onde ficam as suas ventoinhas](docs/imagens/simples-luzes-lugares.gif) |

</details>

### Ajustes

![Regras: plano de energia, prioridade e núcleos para cada programa](docs/imagens/simples-regras.gif)

- 🧪 Limite de potência de placas GeForce, na faixa que a placa aceita, com volta ao padrão em um clique. Some ao reiniciar e não funciona com outro programa de ajuste da placa aberto
- 🧪 Velocidade máxima (clock) de placas GeForce, com as mesmas regras. Acima da velocidade de fábrica o Lastro não vai
- 🧪 Regras por programa: plano de energia, prioridade e metade dos núcleos. O plano volta quando o programa fecha, com aviso se ele apagar a tela ou suspender o PC

### Drivers e atualizações

![Drivers: situação, versão instalada e versão mais nova](docs/imagens/simples-drivers.gif)

- Uma tela só de drivers: situação, versão instalada, data e versão mais nova que se conhece
- Procura no Windows Update e, para placas GeForce, na própria NVIDIA
- Botão para o site do fabricante. A BIOS aparece com a versão instalada, e o Lastro nunca a instala
- 🧪 Instalar drivers do Windows Update pelo Lastro, um ou todos em fila, com barra de andamento e ponto de restauração quando o Windows permite
- 🧪 Instalar o driver GeForce pelo Lastro: baixa do site da NVIDIA e só abre se a assinatura dela estiver certa
- Todos os programas instalados numa lista, com busca, a versão, o tamanho e quem fez
- Desinstalar um programa por ali: o Lastro abre o desinstalador do próprio programa e confere se ele saiu mesmo
- Quais têm versão nova no catálogo oficial do winget: atualizar um, vários ou todos em fila, com andamento e o resultado de cada um, ou ignorar
- O que o catálogo não conhece aparece como "Fora do catálogo", nunca como "Em dia"
- Lista do que foi atualizado, com a versão anterior
- Procura de programas e drivers sozinha, uma vez por semana. Dá para mudar o intervalo ou desligar em Configurações

Nada se atualiza sozinho, nem o próprio Lastro: ele avisa, e você decide. Quando não dá para saber a versão mais nova, a tela diz onde procurou. A atualização de um programa foi testada de verdade; a instalação de drivers ainda não.

<details>
<summary>Mais telas de atualizações</summary>

| | |
| --- | --- |
| **Programas instalados e versões novas**<br>![Programas instalados e versões novas](docs/imagens/simples-atualizar.gif) | |

</details>

### Energia

![Energia medida e custo](docs/imagens/energia.gif)

- Consumo medido do processador e da placa de vídeo, que não é o do PC inteiro
- Custo na conta de luz, com o seu preço do kWh
- Estimativa do PC inteiro, se você informar o resto do consumo

### Internet

![Internet ao vivo: velocidade de agora e quem usou](docs/imagens/internet-simples.gif)

- Velocidade de agora, baixando e enviando
- Quanto cada programa usou, com histórico
- 🧪 Bloquear a internet de um programa, pelo Firewall do Windows, e liberar em um clique
- 🧪 Aviso quando um programa usa a internet pela primeira vez: opcional, desligado de fábrica
- Domínios com que cada programa falou: opcional, desligado de fábrica e guardado só no PC

<details>
<summary>Mais telas de internet</summary>

| | |
| --- | --- |
| **Tráfego por aplicativo**<br>![Tráfego por aplicativo](docs/imagens/rede.gif) | **Bloquear um programa**<br>![Bloquear um programa](docs/imagens/simples-bloquear.gif) |
| **Destinos, opcional**<br>![Destinos, opcional](docs/imagens/rede-destinos.gif) | |

</details>

### Programas e uso

![Programas: os mais usados e os que mais exigiram do PC](docs/imagens/simples-programas.gif)

- Tempo com cada programa na frente
- Quanto cada um exigiu de processador, placa de vídeo, memória e disco
- Tempo de PC ligado, em uso e sem ninguém
- Mapa de uso por hora e linha do tempo do dia

<details>
<summary>Mais telas de uso</summary>

| | |
| --- | --- |
| **Detalhe de cada aplicativo**<br>![Detalhe de cada aplicativo](docs/imagens/aplicativos.gif) | **Uso por hora e linha do tempo**<br>![Uso por hora e linha do tempo](docs/imagens/atividade.gif) |

</details>

### Otimizar o Windows

![Otimizar o PC com um clique](docs/imagens/simples-otimizar.gif)

- **Um botão** faz os ajustes recomendados: tira propaganda, sugestões e coleta de dados. Mostra tudo antes de começar, e **Desfazer tudo** devolve cada valor ao que era
- Uma chave para cada ajuste, que diz o que acontece ligada e o que acontece desligada, e mostra como está agora
- Remover aplicativos que vêm com o Windows, só os que você marcar
- Escolher o que abre junto com o Windows
- Apagar arquivos temporários e esvaziar a Lixeira, com o tamanho à vista antes
- Antivírus, firewall e atualizações ficam como estão. A lista completa e o que fica de fora estão em [Otimizações](docs/OTIMIZACOES.md)

### Barra de tarefas

![Temperaturas e baterias na barra de tarefas, com a cor acompanhando o valor](docs/imagens/barra-de-tarefas.gif)

- Download e upload ao vivo ao lado do relógio, seguidos da temperatura do processador e da placa de vídeo
- Bateria do mouse, teclado, fone e controle sem fio, que aparecem e somem sozinhos
- Anel com a cor em degradê: do azul ao vermelho no calor, do verde ao vermelho na bateria
- Some com tela cheia e quando não há espaço. O botão direito escolhe o que aparece
- Provado com um mouse Logitech, um controle do Xbox por Bluetooth e fones AirPods Pro. 🧪 Outros aparelhos Bluetooth que mostram a bateria no Windows. 🧪 Mouse com receptor próprio: Kysona, VXE, ATK, Pulsar, Redragon, Razer, SteelSeries, ASUS ROG, Glorious, LAMZU, HyperX e Attack Shark, nos modelos de formato conhecido. Mouse sem fio que não informa a bateria aparece com um traço e o motivo, nunca com um número inventado
- Mostra quando está carregando, se o aparelho disser, e avisa uma vez com 15 % e uma vez quando enche

### Jogos

![Painel de jogos](docs/imagens/simples-jogos.gif)

![Teste do controle de videogame](docs/imagens/simples-controle.gif)

![Comparação de duas medições de um jogo](docs/imagens/jogos-comparar.gif)

- Painel só de jogos: avisa se o monitor está abaixo dos hertz que aceita, liga os ajustes de jogo do Windows e desfaz quando você quiser
- Teste do controle: botões, alavancas e gatilhos ao vivo no desenho, folga das alavancas e vibração. 🧪 Controles que não são do padrão Xbox
- Lista de partidas, com duração, temperatura e potência
- 🧪 Quadros por segundo (FPS), 1 % mais baixo e engasgos
- 🧪 Números por cima do jogo, com 23 itens para escolher, sem injetar nada nele
- 🧪 Medição de um trecho e comparação de antes e depois
- 🧪 Texto entregue a um programa de sobreposição que você já use, para tela cheia exclusiva

<details>
<summary>Mais telas de jogos</summary>

| | |
| --- | --- |
| **Partidas**<br>![Partidas](docs/imagens/jogos.gif) | **Ajustes dos números por cima do jogo**<br>![Ajustes dos números por cima do jogo](docs/imagens/sobreposicao.gif) |

</details>

### Histórico e problemas

![Histórico: resumo do período e problemas registrados](docs/imagens/simples-historico.gif)

- Desligamentos inesperados, travamentos e erros do Windows
- O que acontecia no PC antes e depois de cada problema, sem afirmar a causa
- Cada vez que o PC ficou ligado e como terminou
- Atualizações, drivers e peças que mudaram
- Relatório do período e dia a dia, para copiar ou salvar em planilha (CSV)
- Falta de leitura aparece como falta, nunca como zero

<details>
<summary>Mais telas de histórico</summary>

| | |
| --- | --- |
| **Antes e depois de um problema**<br>![Antes e depois de um problema](docs/imagens/saude.gif) | **Cada vez que o PC ficou ligado**<br>![Cada vez que o PC ficou ligado](docs/imagens/sessoes.gif) |
| **Relatório do período**<br>![Relatório do período](docs/imagens/relatorios.gif) | |

</details>

### Avisos e ícone ao lado do relógio

![Escolha dos avisos e do ícone](docs/imagens/config-avisos.gif)

- Peça quente, ventoinha parada, disco enchendo, disco com a saúde pior, PC que desligou sozinho e gravação parada
- Temperaturas em ícones ao lado do relógio
- Pausar a gravação por 1 hora
- 🧪 Fechar o Lastro por completo, com o botão direito no ícone. As ventoinhas voltam antes para o controle da placa, e ele volta inteiro quando você o abre ou entra no Windows
- 🧪 Aviso de versão nova do Lastro, com atualização em um clique
- 🧪 Trocar o perfil das ventoinhas ou devolvê-las ao automático pelo ícone

### Aparência e facilidade

![Início no tema claro](docs/imagens/simples-inicio-claro.gif)

![Configuração inicial](docs/imagens/simples-configuracao-inicial.gif)

- Modo simples, com doze telas, e modo completo, com tudo no menu
- Busca no topo: escreva "barulho" ou "disco cheio" e chegue à tela certa
- Fundo vivo no Início, Maré ou Aurora, na cor das luzes ou da temperatura, com chave para desligar o movimento
- Letra e gráficos que crescem com a janela
- Gráficos suaves e ao vivo, com uma cor fixa para cada área, sem esconder picos nem falhas de leitura
- Tema claro, escuro ou igual ao do Windows
- Celsius ou Fahrenheit
- Português ou inglês, sempre no idioma do Windows, ou fixo se você escolher
- Configuração inicial em poucos passos na primeira vez, que dá para pular e refazer quando quiser

<details>
<summary>Mais telas de aparência</summary>

| | |
| --- | --- |
| **Configurações principais**<br>![Configurações principais](docs/imagens/simples-configuracoes.gif) | **Painel do modo completo**<br>![Painel do modo completo](docs/imagens/painel.gif) |
| **Painel no tema claro**<br>![Painel no tema claro](docs/imagens/painel-claro.gif) | **Configurações do modo completo**<br>![Configurações do modo completo](docs/imagens/config-geral.gif) |

</details>

### Seus dados

![Prazos e cópias de segurança](docs/imagens/config-dados.gif)

- Tudo fica no PC: sem conta, sem nuvem e sem envio
- Limite de espaço e prazo, com previsão de quanto vai ocupar
- Cópia de segurança automática, conferida antes de trocar a antiga

<details>
<summary>Mais telas de dados</summary>

| | |
| --- | --- |
| **O que o Lastro grava**<br>![O que o Lastro grava](docs/imagens/config-gravacao.gif) | **Preço da energia**<br>![Preço da energia](docs/imagens/config-energia.gif) |

</details>

### Automação

![Sobre, com o relatório de compatibilidade para copiar](docs/imagens/config-sobre.gif)

- Comandos no terminal para ver leituras, trocar de perfil e controlar a janela
- Consultas em JSON ou CSV, só leitura
- 🧪 Relatório de compatibilidade sem dados pessoais, para contar como foi no seu PC
- Servidor MCP local e só leitura, para um assistente de IA consultar os dados

## O que vem por aí

**Nada desta lista está pronto ainda.** São planos, sem data, e a ordem pode mudar. Dá para acompanhar e opinar em [cada pedido](https://github.com/murilaiooo/lastro/issues).

| Área | O que está planejado |
| --- | --- |
| **Mais placas-mãe** | Ventoinhas, tensões e luzes em outros modelos, um de cada vez e com prova em cada um |
| **Histórico das tensões** | Guardar e comparar, como nas temperaturas |

E falta terminar o que está marcado com 🧪, começando pelas ventoinhas no dia a dia.

## Limites

- O instalador e os programas ainda não têm assinatura digital, por isso o aviso do Windows ao abrir.
- O comando das ventoinhas da placa-mãe só foi provado na MSI MAG B650 TOMAHAWK WIFI (MS-7D75). Nas outras com chip conhecido ele funciona com a conferência descrita acima, e o nome de cada conector não é conhecido. Placas Gigabyte mais novas têm um segundo controlador que pode desfazer o comando; nesse caso, a ventoinha fica com a placa.
- O comando das ventoinhas de notebook ainda não foi provado em nenhum notebook de verdade. Cada ventoinha precisa mostrar que obedece, e volta para o notebook se não obedecer. Nos Alienware e Dell G só dá para pedir mais velocidade do que o notebook usaria, nunca menos.
- As ventoinhas já começam no modo Padrão, que segue o limite de temperatura do processador e da placa de vídeo. **Voltar ao automático**, na tela Ventoinhas, desliga.
- A temperatura do processador e as ventoinhas da placa-mãe dependem do driver [PawnIO](https://pawnio.eu). O instalador oferece baixá-lo do endereço oficial, e você pode recusar. Sem ele, o resto funciona.
- Com o Windows inteiro congelado, a última velocidade fica até reiniciar.
- Com outro programa de ventoinhas conhecido aberto, o Lastro não comanda as dele.

Controlar ventoinhas pode superaquecer o PC. Use por sua conta e risco.

## Política de assinatura de código

As versões ainda não têm assinatura digital. O projeto está preparando a inscrição no programa gratuito de assinatura para código aberto da [SignPath Foundation](https://signpath.org). Até a aprovação, confira o arquivo pelo `.sha256` publicado.

- Autor, revisor e aprovador: [murilaiooo](https://github.com/murilaiooo). Código de outras pessoas é revisado antes de entrar, e cada versão é aprovada à mão.
- Privacidade: [política de privacidade](docs/PRIVACIDADE.md), com todos os casos em que o Lastro usa a internet.

## Colaborar

Você pode testar, contar um problema, pedir uma ideia ou mandar código, inclusive com a ajuda de uma IA. Comece por [CONTRIBUTING.md](CONTRIBUTING.md). Ali também estão as regras de segurança das ventoinhas, que valem para todo mundo.

## Compilar

Windows 11 de 64 bits e SDK do .NET 10. O componente de sensores usa NativeAOT e precisa das ferramentas de C++ do Visual Studio.

```powershell
dotnet build Lastro.sln
dotnet test
.\instalador\preparar.ps1 -Instalador
```

O último comando monta o pacote em `.local/entrega-<versão>` e o instalador ao lado.

## Por dentro

| Assunto | Onde |
| --- | --- |
| Processos e projetos | [plan-v2/ARCHITECTURE.md](plan-v2/ARCHITECTURE.md) |
| Permissões e segurança | [plan-v2/SECURITY_MODEL.md](plan-v2/SECURITY_MODEL.md) |
| O que cada número significa | [plan-v2/METRICS_CATALOG.md](plan-v2/METRICS_CATALOG.md) |
| Desenho da interface | [docs/DESENHO-2.0.md](docs/DESENHO-2.0.md) |
| Decisões | [plan-v2/DECISION_LOG.md](plan-v2/DECISION_LOG.md) |

Alguns documentos citam planos, pranchas e relatórios antigos que não fazem parte deste repositório.

## Créditos

O Lastro inclui módulos do [PawnIO](https://github.com/namazso/PawnIO.Modules) (LGPL 2.1) e o [PresentMon](https://github.com/GameTechDev/PresentMon) (MIT). A lista completa está em [third_party/licencas/LEIA-ME.txt](third_party/licencas/LEIA-ME.txt).

## Licença

[Apache 2.0](LICENSE). Você pode usar, copiar, mudar e distribuir, desde que mantenha a licença e os créditos do arquivo [NOTICE](NOTICE). Os componentes de terceiros seguem as próprias licenças.
