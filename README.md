# Lastro

Monitor e histórico de hardware para PCs com Windows 11, em português do Brasil. Grava temperaturas, ventoinhas, energia, rede e uso dos programas, e pode comandar as ventoinhas. Os dados ficam no próprio PC. A internet só é usada quando você clica para procurar ou instalar atualizações.

![Início do Lastro: uma frase diz se está tudo certo, e oito cartões mostram o resto](docs/imagens/simples-inicio.png)

*Todas as telas desta página usam dados inventados e uma placa simulada. Nenhum número é de um PC real.*

## Estado da 2.4.0

As ventoinhas foram provadas com o programa instalado: seis ventoinhas reais obedeceram e voltaram ao firmware quando o programa foi morto de propósito. **Ainda não troque seu controle de ventoinhas por ele**: faltam suspensão, hibernação e vários dias de uso. Os números estão em [docs/resultados](docs/resultados/ventoinhas-fisico-2.0.md).

## Funciona no meu PC?

O Lastro foi feito e provado em **um PC só**: Ryzen 9000, GeForce RTX 5060, placa-mãe MSI MAG B650 TOMAHAWK WIFI e Windows 11. Nos outros ele procura o que existe e explica o que falta, mas **ninguém provou ainda**. Se você testar, [conte como foi](https://github.com/murilaiooo/lastro/issues/new/choose).

| Recurso | Provado | Deve funcionar, sem prova | Ainda não |
| --- | --- | --- | --- |
| Uso, programas, internet, histórico, discos | O PC acima | Qualquer PC com Windows 11 de 64 bits | Windows 10 e ARM não foram tentados |
| Temperatura do processador | Ryzen 9000 | Ryzen e Threadripper de famílias próximas; Intel com sensor do conjunto | AMD antigos |
| Consumo do processador | Ryzen 9000 | Onde o Windows mostrar o contador de energia | |
| Temperatura, potência e ventoinhas da placa de vídeo | GeForce RTX 5060 | Outras GeForce | Radeon e Intel: só uso, nome e driver |
| Ventoinhas e tensões da placa-mãe | MSI MAG B650 TOMAHAWK WIFI (MS-7D75) | | Qualquer outra: nada é lido nem comandado |
| Luzes da placa-mãe | A mesma MSI | | Qualquer outra |
| Temperatura da memória | DDR5 em plataforma AMD | | Intel e DDR4 |

Peça que o Lastro não conhece nunca recebe comando: quem cuida dela continua sendo a própria placa. Em **Configurações, Sobre** há um relatório de compatibilidade, sem dados pessoais, para copiar e colar na página do projeto.

## Tudo o que ele faz

Vale para a versão 2.4.0. O sinal 🧪 marca o que está pronto, mas **ainda falta provar em uso real**.

**Vá direto para:** [Ventoinhas](#ventoinhas) · [Temperaturas](#temperaturas) · [Peças e discos](#peças-e-discos) · [Drivers e atualizações](#drivers-e-atualizações) · [Energia](#energia) · [Internet](#internet) · [Programas e uso](#programas-e-uso) · [Jogos](#jogos) · [Histórico](#histórico-e-problemas) · [Avisos](#avisos-e-ícone-ao-lado-do-relógio) · [Aparência](#aparência-e-facilidade) · [Dados](#seus-dados) · [Automação](#automação) · [**O que vem por aí**](#o-que-vem-por-aí)

### Ventoinhas

- Rotação de cada ventoinha ao vivo, com gráfico e histórico
- Modos prontos: Automático do PC, Silencioso, Equilibrado e Refrigerado
- Velocidade fixa ou curva para cada ventoinha
- 🧪 Curvas de vários tipos: gráfico com pontos, linear, gatilho, automática, combinada e a que acompanha outra ventoinha
- 🧪 Sensores criados por você: o maior, a média, a diferença, com ajuste em graus ou lido de um arquivo
- 🧪 Resposta suave, para a ventoinha não ficar acelerando e freando
- 🧪 Calibração e detecção de qual medidor é de qual ventoinha
- Perfis: salvar, trocar, exportar e importar curvas de outro programa
- Proteção: leitura que falha ou temperatura alta demais acelera a ventoinha ou a devolve ao automático

O comando passou em seis ventoinhas reais, com falhas provocadas de propósito ([resultado](docs/resultados/ventoinhas-fisico-2.0.md)). Reiniciar passou uma vez: as curvas voltaram sozinhas. Ainda faltam suspender, hibernar e o uso por vários dias. **Não troque seu controle de ventoinhas por ele ainda.** Só uma placa-mãe é aceita para comandar: veja [Funciona no meu PC?](#funciona-no-meu-pc).

### Temperaturas

- Processador, placa de vídeo, placa-mãe, SSD e HD, conforme o que cada peça informa
- Uma palavra para cada peça: normal, quente ou muito quente
- Gráfico ao vivo e histórico, com mínima, média e máxima
- Comparação com outro período, ou junto com potência, uso e ventoinhas
- Alertas por sensor: acima, abaixo, parado ou sem leitura
- Temperatura dos pentes de memória DDR5

### Peças e discos

- Uso do processador, da placa de vídeo e da memória, com histórico
- Velocidade (clock) do processador e da placa de vídeo, e o uso de cada núcleo
- Espaço livre e quem mais leu e gravou em cada período
- Ficha do processador, da placa de vídeo, dos pentes de memória e da placa-mãe
- Saúde de todos os discos, NVMe e SATA, com nota simples: bom, atenção ou ruim
- Lista das peças, da BIOS e dos drivers, com o que mudou
- 🧪 Tensões medidas pela placa-mãe, ao vivo: 12 V, 5 V, 3,3 V, processador e memória. Sem histórico, e só na placa conferida

### Luzes

- 21 desenhos que usam todas as ventoinhas como uma tela só, cada uma com o seu papel. No eclipse, a de cima é o Sol, a de baixo é o horizonte e as de trás são o céu com estrelas. No prisma, a luz branca vem de trás e se abre em cores na frente. Tem também lâmpada de lava, buraco negro, maré, vaga-lumes, seda, aurora e outros
- Cada desenho tem as suas próprias cores. Em 16 deles dá para trocar pela sua, e o Lastro cria sombra, vizinha e brilho a partir dela
- 🧪 A temperatura do processador vira um termômetro que sobe de uma ventoinha para a outra, e o volume do som, um medidor
- Movimento suave: nenhuma luz muda mais que um quinto da escala de um quadro para o outro, e um teste confere isso em cada desenho, menos no que segue o som
- 🧪 Você diz onde ficam as suas: o Lastro acende cada ventoinha de uma cor, e você aponta o lugar. De uma a oito
- As ventoinhas aparecem no lugar que têm no PC, com a mesma conta que vai para as luzes de verdade
- Os efeitos originais da placa continuam lá. Eles funcionam com o Lastro fechado e, 🧪 se você quiser, ficam gravados para quando o PC liga
- Cor, velocidade, brilho, três perfis, roda de cores e a volta às luzes de antes do Lastro

Os desenhos precisam do ícone do Lastro aberto.

Funciona na MSI MAG B650 TOMAHAWK WIFI. A placa aceitou e confirmou os efeitos testados. Não precisa do programa do fabricante: se ele estiver aberto, manda nas mesmas luzes, e vale a última mudança. Outra placa-mãe ainda não tem luzes no Lastro. Luzes de memória, teclado e mouse ficam de fora.

### Ajustes

- 🧪 Limite de potência de placas GeForce, na faixa que a placa aceita, com volta ao padrão em um clique. Some ao reiniciar e não funciona com outro programa de ajuste da placa aberto
- 🧪 Velocidade máxima (clock) de placas GeForce, com as mesmas regras. Acima da velocidade de fábrica o Lastro não vai
- 🧪 Regras por programa: plano de energia, prioridade e metade dos núcleos. O plano volta quando o programa fecha, com aviso se ele apagar a tela ou suspender o PC

### Drivers e atualizações

- Uma tela só de drivers: situação, versão instalada, data e versão mais nova que se conhece
- Procura no Windows Update e, para placas GeForce, na própria NVIDIA
- Botão para o site do fabricante. A BIOS aparece com a versão instalada, e o Lastro nunca a instala
- 🧪 Instalar um driver do Windows Update pelo Lastro, um por vez, com ponto de restauração quando o Windows permite
- 🧪 Instalar o driver GeForce pelo Lastro: baixa do site da NVIDIA e só abre se a assinatura dela estiver certa
- Programas com versão nova, pelo catálogo oficial do winget: atualizar um, todos ou ignorar
- Lista do que foi atualizado, com a versão anterior

Nada se atualiza sozinho. Quando não dá para saber a versão mais nova, a tela diz onde procurou. A atualização de um programa foi testada de verdade; a instalação de drivers ainda não.

### Energia

- Consumo medido do processador e da placa de vídeo, que não é o do PC inteiro
- Custo na conta de luz, com o seu preço do kWh
- Estimativa do PC inteiro, se você informar o resto do consumo

### Internet

- Velocidade de agora, baixando e enviando
- Quanto cada programa usou, com histórico
- 🧪 Bloquear a internet de um programa, pelo Firewall do Windows, e liberar em um clique
- 🧪 Aviso quando um programa usa a internet pela primeira vez: opcional, desligado de fábrica
- Domínios com que cada programa falou: opcional, desligado de fábrica e guardado só no PC

### Programas e uso

- Tempo com cada programa na frente
- Quanto cada um exigiu de processador, placa de vídeo, memória e disco
- Tempo de PC ligado, em uso e sem ninguém
- Mapa de uso por hora e linha do tempo do dia

### Jogos

- Lista de partidas, com duração, temperatura e potência
- 🧪 Quadros por segundo (FPS), 1 % mais baixo e engasgos
- 🧪 Números por cima do jogo, com 23 itens para escolher, sem injetar nada nele
- 🧪 Medição de um trecho e comparação de antes e depois
- 🧪 Texto entregue a um programa de sobreposição que você já use, para tela cheia exclusiva

### Histórico e problemas

- Desligamentos inesperados, travamentos e erros do Windows
- O que acontecia no PC antes e depois de cada problema, sem afirmar a causa
- Cada vez que o PC ficou ligado e como terminou
- Atualizações, drivers e peças que mudaram
- Relatório do período e dia a dia, para copiar ou salvar em planilha (CSV)
- Falta de leitura aparece como falta, nunca como zero

### Avisos e ícone ao lado do relógio

- Peça quente, ventoinha parada, disco enchendo, disco com a saúde pior, PC que desligou sozinho e gravação parada
- Temperaturas em ícones ao lado do relógio
- Pausar a gravação por 1 hora
- 🧪 Trocar o perfil das ventoinhas ou devolvê-las ao automático pelo ícone

### Aparência e facilidade

- Modo simples, com nove telas, e modo completo, com tudo no menu
- Gráficos ao vivo, com uma cor fixa para cada área
- Tema claro, escuro ou igual ao do Windows
- Celsius ou Fahrenheit

### Seus dados

- Tudo fica no PC: sem conta, sem nuvem e sem envio
- Limite de espaço e prazo, com previsão de quanto vai ocupar
- Cópia de segurança automática, conferida antes de trocar a antiga

### Automação

- Comandos no terminal para ver leituras, trocar de perfil e controlar a janela
- Consultas em JSON ou CSV, só leitura
- 🧪 Relatório de compatibilidade sem dados pessoais, para contar como foi no seu PC
- Servidor MCP local e só leitura, para um assistente de IA consultar os dados

## O que vem por aí

**Nada desta lista existe ainda.** São planos, sem data, e a ordem pode mudar.

| Área | O que está planejado |
| --- | --- |
| **Mais placas-mãe** | Ventoinhas, tensões e luzes em outros modelos, um de cada vez e com prova em cada um |
| **Histórico das tensões** | Guardar e comparar, como nas temperaturas |

E falta terminar o que está marcado com 🧪, começando pelas ventoinhas no dia a dia.

## Telas

### Modo simples

É o que abre. Cada tela começa com a resposta em uma frase, e o principal fica à vista.

Cada área tem a sua cor, em todas as telas, e um gráfico ao vivo dos últimos 10 minutos.

**Ventoinhas:** escolha um modo, veja o que ele pediria agora e clique em Usar este modo.

![Ventoinhas no modo simples, com o modo Silencioso escolhido](docs/imagens/simples-ventoinhas.png)

**Temperaturas:** cada peça com uma palavra, normal, quente ou muito quente.

![Temperaturas no modo simples](docs/imagens/simples-temperaturas.png)

| Internet | Programas |
| --- | --- |
| ![Internet: velocidade de agora e quem usou](docs/imagens/simples-internet.png) | ![Programas: os mais usados e os que mais exigiram do PC](docs/imagens/simples-programas.png) |
| **Histórico** | **Configurações** |
| ![Histórico: resumo do período e problemas registrados](docs/imagens/simples-historico.png) | ![Configurações principais](docs/imagens/simples-configuracoes.png) |
| **Peças** | **Drivers** |
| ![Peças: a ficha de cada uma e a saúde dos discos](docs/imagens/simples-pecas.png) | ![Drivers: situação, versão instalada e versão mais nova](docs/imagens/simples-drivers.png) |
| **Luzes** | **Regras por programa** |
| ![Luzes: ventoinhas desenhadas com o efeito em movimento e uma miniatura de cada efeito](docs/imagens/simples-luzes.png) | ![Regras: plano de energia, prioridade e núcleos para cada programa](docs/imagens/simples-regras.png) |
| **Onde ficam as suas ventoinhas** | **Bloquear a internet de um programa** |
| ![Minhas ventoinhas: quantas há em cada conector e o lugar de cada uma](docs/imagens/simples-luzes-lugares.png) | ![Programas bloqueados e botão Liberar](docs/imagens/simples-bloquear.png) |
| **Atualizar programas** | **Início no tema claro** |
| ![Programas com versão nova e botão Atualizar](docs/imagens/simples-atualizar.png) | ![Início no tema claro](docs/imagens/simples-inicio-claro.png) |

### Opções avançadas e menu completo

Curvas, sensores, limites, gráficos e tabelas abrem pelo botão **Opções avançadas** de cada tela. Quem prefere tudo sempre no menu liga **Mostrar tudo sempre** em Configurações.

<details>
<summary>Ver as telas completas</summary>

![Painel do Lastro, com temperaturas, potência, ventoinhas e aplicativos](docs/imagens/painel.png)

#### Refrigeração

Um cartão por ventoinha: automático, velocidade fixa ou curva. Embaixo, as curvas, com o ponto de agora.

![Ventoinhas sob o comando do Lastro](docs/imagens/ventoinhas-comando.png)

Na primeira vez, a tela pergunta o que você quer, com três modelos prontos e a opção de trazer as curvas de outro programa.

![Escolha inicial das ventoinhas](docs/imagens/ventoinhas-inicio.png)

| Curva editável, com o ponto de agora | Temperaturas de cada sensor |
| --- | --- |
| ![Editor de curva](docs/imagens/ventoinhas-curvas.png) | ![Temperaturas](docs/imagens/temperaturas.png) |
| **Ajustes de uma ventoinha** | **Perfis e versões guardadas** |
| ![Ajustes de uma ventoinha: teste, limites e resposta](docs/imagens/ventoinhas-detalhe.png) | ![Perfis guardados](docs/imagens/ventoinhas-perfis.png) |
| **Calibração em etapas** | **Alertas de temperatura** |
| ![Primeira etapa da calibração](docs/imagens/ventoinhas-calibracao.png) | ![Alertas por sensor](docs/imagens/temperaturas-alertas.png) |

#### Desempenho e rede

| Energia medida e custo | Tráfego por aplicativo |
| --- | --- |
| ![Energia](docs/imagens/energia.png) | ![Rede](docs/imagens/rede.png) |
| **Resumo das peças** | **Processador** |
| ![Temperatura e uso das peças](docs/imagens/hardware.png) | ![Uso e potência do processador](docs/imagens/hardware-processador.png) |
| **Placa de vídeo** | **Memória** |
| ![Uso e memória da placa de vídeo](docs/imagens/hardware-video.png) | ![Memória em uso](docs/imagens/hardware-memoria.png) |
| **Discos** | **Espaço e saúde dos discos** |
| ![Leitura, gravação e temperatura dos discos](docs/imagens/hardware-discos.png) | ![Espaço livre e desgaste dos discos](docs/imagens/armazenamento.png) |
| **Destinos da rede, opcional** | **Todos os efeitos de luz** |
| ![Domínios por aplicativo](docs/imagens/rede-destinos.png) | ![Lista aberta com os efeitos de luz](docs/imagens/luzes-avancado.png) |

#### Uso e jogos

| Aplicativos | Atividade por hora |
| --- | --- |
| ![Aplicativos](docs/imagens/aplicativos.png) | ![Atividade](docs/imagens/atividade.png) |
| **Partidas** | **Comparação de duas medições** |
| ![Partidas](docs/imagens/jogos.png) | ![Comparação de medições](docs/imagens/jogos-comparar.png) |

#### Histórico

O que acontecia no PC antes e depois de cada evento.

![Saúde do sistema, com o instante de um evento](docs/imagens/saude.png)

| Cada vez que o PC ficou ligado | Relatório do período |
| --- | --- |
| ![Sessões](docs/imagens/sessoes.png) | ![Relatório](docs/imagens/relatorios.png) |

#### Sobreposição e tema claro

| Ajustes da sobreposição | Painel no tema claro |
| --- | --- |
| ![Ajustes da sobreposição](docs/imagens/sobreposicao.png) | ![Painel claro](docs/imagens/painel-claro.png) |

#### Configurações

| Geral | Energia e custo |
| --- | --- |
| ![Configurações gerais](docs/imagens/config-geral.png) | ![Tarifa e estimativa do PC inteiro](docs/imagens/config-energia.png) |
| **Gravação** | **Avisos** |
| ![O que o Lastro grava](docs/imagens/config-gravacao.png) | ![Notificações e ícone](docs/imagens/config-avisos.png) |
| **Dados e cópias** | **Sobre, com o relatório de compatibilidade** |
| ![Prazos e cópias de segurança](docs/imagens/config-dados.png) | ![Sobre e relatório de compatibilidade](docs/imagens/config-sobre.png) |

</details>

Clique em uma imagem para ampliar.

## Limites

- O comando das ventoinhas da placa-mãe só é liberado na MSI MAG B650 TOMAHAWK WIFI (MS-7D75), com chip NCT6687D. Em outra placa, o Lastro não lê nem comanda essas ventoinhas.
- A temperatura do processador e as ventoinhas da placa-mãe dependem do driver [PawnIO](https://pawnio.eu). O Lastro não instala drivers. Sem ele, o resto funciona.
- Com o Windows inteiro congelado, a última velocidade fica até reiniciar.
- Com outro programa de ventoinhas conhecido aberto, o Lastro não comanda as dele.

Controlar ventoinhas pode superaquecer o PC. Use por sua conta e risco.

## Colaborar

Você pode testar, contar um problema, pedir uma ideia ou mandar código, inclusive com a ajuda de uma IA. Comece por [CONTRIBUTING.md](CONTRIBUTING.md). Ali também estão as regras de segurança das ventoinhas, que valem para todo mundo.

## Compilar

Windows 11 de 64 bits e SDK do .NET 10. O componente de sensores usa NativeAOT e precisa das ferramentas de C++ do Visual Studio.

```powershell
dotnet build Lastro.sln
dotnet test
.\instalador\preparar.ps1
```

O último comando monta o pacote em `.local/entrega-<versão>`. Dentro dele, `Instalar.cmd` instala e `Voltar para a anterior.cmd` desfaz.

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
