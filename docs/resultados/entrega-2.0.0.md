# Entrega 2.0.0

23/12/2026. MSI MAG B650 TOMAHAWK WIFI, Ryzen 9 9950X, RTX 5060, Windows 11 Pro 26200. Base: 1.6.4 instalada.

**Estado: instalada em 23/12/2026 por cima da 1.6.4.** Histórico e ajustes continuaram, os arquivos batem com o manifesto e todas as fontes estão lendo. Naquele dia as ventoinhas ainda ficaram com outro programa.

## Lastro já pode cuidar sozinho das ventoinhas deste PC?

**Ainda não.** O comando foi provado nas seis ventoinhas reais, e as cinco de gabinete e vídeo voltaram ao firmware quando o Lastro foi morto e congelado ([ventoinhas-fisico-2.0.md](ventoinhas-fisico-2.0.md)). Falta provar o que só acontece com ele instalado. O que veio depois está em [ventoinhas-fisico-2.0.md](ventoinhas-fisico-2.0.md).

Falta, com o dono presente:

- [x] instalar por cima da 1.6.4 e conferir histórico e ajustes
- [x] temperatura dos discos SATA: os dois respondem
- [ ] temperatura dos pentes de memória: nenhum apareceu na versão instalada; falta descobrir por quê
- [ ] ativar o perfil importado e comparar com o programa anterior
- [ ] "Finalizar tarefa" no Agendador com ventoinhas sob comando
- [ ] suspender, hibernar, reiniciar e desligar
- [ ] ventoinha do processador nas falhas provocadas
- [ ] `voltar.ps1` de verdade
- [ ] custo do componente novo parado e comandando

## O que foi conferido

| Prova | Resultado |
| --- | --- |
| Testes do núcleo | 189 passaram, 0 falhas |
| Testes do banco | 57 passaram, 0 falhas |
| Ensaio de quedas, placa simulada | sem falhas; o perfil voltou 22,0 s depois de matar o componente e 4,3 s depois de reabrir o serviço |
| Ensaio do instalador, pasta temporária, sistema imitado | 14 de 14 |
| Bancada física | 59 verificações, 0 falhas |
| Perfil real de outro programa, contra uma lista das peças deste PC | 6 ventoinhas, 28 peças de curva, nenhum impedimento. Fica de fora a temperatura do vídeo integrado |
| Telas | 14 principais em 1920 escuro, 980 claro e 750 escuro; todas as abas em 1280 claro |

## Antes e depois

| | 1.6.4 | 2.0.0 |
| --- | ---: | ---: |
| Gravador, % de um núcleo | 0,53 | 0,62 |
| Gravador, memória em uso / privada, MB | 77 / 42 | 82 / 44 |
| Gravador, escrita por minuto | 124 KB | 124 KB |
| Janela aberta, % de um núcleo | 2,60 | 2,73 |
| Janela aberta, memória em uso / privada, MB | 147 / 108 | 155 / 113 |
| Janela minimizada | 0 % | 0 % |
| Janela aparece em | 52 ms | 22 ms |

O consumo não caiu: ficou igual ou um pouco maior, com mais funções. O tempo de abertura pode ter ajuda da ordem das medições. Medido antes da leitura de memória e discos, que mora em outro processo. O banco e o histórico ficam no HDD, sem mudança de esquema, e a 1.6.4 abriu sem erro um banco usado pela 2.0.

## Limites do hardware

- Comando da placa-mãe só na MS-7D75, com NCT6687D. Em outra placa, nada é lido nem comandado.
- Com Windows congelado por inteiro, a última porcentagem fica até reiniciar.
- Outro programa de ventoinhas aberto bloqueia todo comando do Lastro. Outro programa de ajuste da placa de vídeo bloqueia só o dela.
- A entrada 5 do chip marca cerca de 82 °C com a placa a 37 °C. Parece pino solto; aparece como não confirmada.
- Temperatura do vídeo integrado não é lida.
- O sensor da memória só responde em DDR5 com SPD5118 e chipset AMD.

## Não testado

Jogos, a pedido do dono. Isso inclui quadros, overlay sobre jogo e tela cheia.

## Voltar

`Voltar para a anterior.cmd`, na pasta do pacote. Há uma cópia à parte da 1.6.4.
