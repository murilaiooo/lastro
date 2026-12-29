# Como colaborar com o Lastro

Obrigado por querer ajudar. Há três jeitos, do mais simples ao mais técnico.

## 1. Testar e contar como foi

O Lastro foi feito em um PC só. Saber como ele se sai em outros é a ajuda que mais falta.

1. Abra o Lastro, vá em **Configurações, Sobre** e copie o relatório de compatibilidade. Pelo terminal: `Lastro.exe --compatibilidade`.
2. Leia o texto. Ele traz o modelo das peças e o que foi lido. Não traz nome de conta, nome do PC, pastas, números de série, programas nem rede.
3. [Abra uma issue](https://github.com/murilaiooo/lastro/issues/new/choose) e cole.

Antes de mandar uma captura de tela, confira se ela não mostra nomes de programas, de redes ou de pessoas.

**Falha de segurança, ou ventoinha que parou e não voltou?** Feche o Lastro, reinicie o PC e só depois escreva. Não publique detalhes que permitam atacar outras pessoas: diga só que encontrou uma falha, e combinamos como mandar o resto.

## 2. Sugerir uma ideia

Use o modelo de ideia. Diga o que você queria fazer e o que atrapalhou.

## 3. Mandar código

1. Para mudança grande, abra uma issue antes, para ninguém trabalhar à toa.
2. Faça um fork e um ramo a partir de `lastro-2.0`.
3. Rode `dotnet build Lastro.sln` e `dotnet test`. Aviso do compilador conta como erro.
4. Abra um pull request pequeno, com um assunto só, e preencha o modelo.

O que você envia entra sob a licença [Apache 2.0](LICENSE).

### Vai usar uma IA?

Pode. O arquivo [AGENTS.md](AGENTS.md) foi escrito para ela: aponte a sua ferramenta para ele. Você responde pelo que enviar, então:

- leia e entenda a mudança inteira antes de mandar;
- diga no pull request que usou IA e o que **você** conferiu;
- não aceite número, teste ou resultado que a IA diga ter obtido sem você ver;
- não deixe a IA rodar comandos de ventoinha, de luzes ou de driver sozinha no seu PC.

Um pedido que você pode colar na sua IA:

> Leia AGENTS.md e CONTRIBUTING.md inteiros antes de mudar qualquer coisa. Faça só o que a issue pede. Escreva primeiro o teste que falha. Não escreva em nenhum registro de hardware, não rode a bancada física e não invente medições. No fim, liste o que não foi testado.

## Regras de segurança das ventoinhas

Um erro aqui pode superaquecer o PC de alguém. Pull request que quebre uma destas regras não entra.

1. **Peça desconhecida não recebe comando.** Nem para experimentar. Chip conhecido em placa ainda não provada só segue a curva depois de a ventoinha mostrar que obedece, e o estado anterior vai ao disco antes.
2. **Na dúvida, devolver à placa.** Leitura que falta, valor absurdo, travamento ou fechamento terminam com o firmware no comando.
3. **Nada conta como feito sem reler** e ver que a peça aceitou.
4. **A ventoinha do processador e a bomba nunca param**, e têm um mínimo.
5. **O vigia fica.** Ele é o processo separado que devolve as ventoinhas se o resto morrer.
6. **Um programa de cada vez.** Com outro controlador aberto, o Lastro solta tudo. Ele nunca fecha o programa dos outros.
7. **Não contornar proteção** do Windows, do driver ou de anti-trapaça.
8. **Não dizer que funciona sem prova.** Teste com placa simulada prova a conta, não a peça.

### Incluir uma placa-mãe nova

**Chip que o Lastro já sabe comandar e devolver, em placa que ninguém provou:** não precisa ter a placa. Ela entra pela conferência (`ControlEngine.Probe`), que devolve a ventoinha se ela não obedecer, e o app diz que falta prova. Informe a fonte pública do modelo e do chip.

**Chip novo, ou jeito novo de comandar:** só com alguém que tenha a peça e aceite testar. Exceção, só com o sim do dono do projeto: jeito documentado de comandar e de devolver, como nos notebooks. Em etapas, uma por pull request:

1. **Identificar**: fabricante, modelo, chip e a fonte pública do mapa de registros. Não copie código de licença incompatível, como GPL.
2. **Ler**, sem escrever nada, e comparar rotação e temperatura com a BIOS.
3. **Devolver**: provar que a placa volta a comandar, antes de qualquer velocidade.
4. **Comandar** uma ventoinha de gabinete por vez, nunca abaixo de 40 %, com a pessoa ao lado e as temperaturas à vista.
5. **Provocar falhas**: matar o componente, congelar, fechar o serviço. As ventoinhas precisam voltar em cada caso.
6. Só então a do processador.

Guarde os números, inclusive os que deram errado, em `docs/resultados`. O exemplo é [ventoinhas-fisico-2.0.md](docs/resultados/ventoinhas-fisico-2.0.md).

## Privacidade e textos

- Nada de telemetria. Internet só no clique da pessoa, fora duas consultas que apenas avisam e podem ser desligadas: versão nova do Lastro, e versões novas de programas e drivers.
- Telas e textos nascem em português do Brasil, em palavras do dia a dia. Cada texto novo precisa da linha em inglês em `src/Lastro.Contracts/en.tsv`: um teste acusa o que faltar.
- Imagens do projeto usam só dados inventados: `--dev` com a placa simulada.
- Sem nomes de pessoas, pastas, redes ou números de série em código, testes, imagens ou commits.
