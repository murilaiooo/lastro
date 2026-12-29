# Segurança, privacidade e convivência

Fonte de verdade sobre permissões, ameaças e o que nunca se faz.

## O que nunca se faz

1. Trazer driver de kernel no pacote, ou usar outro além do PawnIO e, em notebook, do driver do fabricante que já está nele (DECISION_LOG, 28/12/2026). O PawnIO é opcional, vem pelo winget com a escolha da pessoa, e só o componente de sensores o usa.
2. Desligar ou enfraquecer proteção do Windows, criar exclusão no Defender ou instalar certificado raiz.
3. Injetar código ou ler memória de outro processo. Os números por cima do jogo ficam em janela própria do Lastro. SMBus e controlador da placa só pelo componente de sensores, em peça conhecida, com as travas e a devolução descritas em [ARCHITECTURE.md](ARCHITECTURE.md).
4. Parar sessão ETW, serviço, driver ou programa de terceiros.
5. Abrir porta de rede, enviar dados, ou pedir conta. Sem clique, só duas consultas, cada uma com chave para desligar: a versão nova do Lastro, ao abrir e de hora em hora, e versões novas de programas e drivers, uma vez por semana. Nenhuma instala nada.
6. Gravar título de janela, URL, endereço remoto, linha de comando, texto digitado ou conteúdo de tela. Exceção: domínio de destino por aplicativo, opcional, desligado por padrão e só local (DECISION_LOG, 17/12/2026); nunca URL, conteúdo ou endereço cru.

## O que protegemos e de quem

| Ativo | Ameaça | Defesa | O que resta |
| --- | --- | --- | --- |
| Conta do serviço | Programa do usuário tenta subir privilégio pelo serviço | Conta mínima, comandos tipados, nenhum caminho vindo do cliente | Falha no .NET ou no SQLite |
| Pasta de dados | Alguém cria a pasta antes ou troca por junção | Instalador confere dono e recusa ponto de reanálise | Administrador pode tudo |
| Pipe | Programa finge ser o servidor ou o cliente | Primeira instância, ACL sem criar instância, conferência do PID | Programa do mesmo usuário pode **ler** o histórico e **pedir** pausa ou exclusão. Exclusão de mais de 1 dia, restauração e corte de retenção esperam 24 h, visíveis e canceláveis. Pausa tem prazo e vira lacuna |
| Gravação contínua | Programa ocupa o nome do pipe ou todas as vagas | A coleta não depende do pipe. Vaga reservada ao agente e limite por PID | Interface indisponível, com aviso |
| Histórico | Outra conta do PC lê seus hábitos | ACL só para o dono | Backup copiado para fora sem cifra |
| Dados do agente | Programa falsifica foco ou entrada | Dado nunca concede permissão | Estatística de uso pode ser forjada |
| Atualização | Instalador trocado antes do UAC | Compilar, copiar para pasta só de administradores, conferir o hash e executar de lá | **Quem consegue escrever na pasta de compilação vira administrador na próxima atualização.** Não há defesa contra isso em um PC só. Recusar versão antiga é proteção contra engano, não contra ataque |
| Elevação do instalador | Serviço comprometido planta junção na pasta de dados | O instalador elevado nunca lê, copia ou apaga dentro dela. Manutenção roda com a conta do serviço | Remoção dos dados usa exclusão por handle, sem seguir junção |
| Dependências | Pacote adulterado | Versões e hashes travados, origem única, lista de componentes | Autor original comprometido |

Malware que roda como o próprio usuário vê o que o usuário vê. O produto diz isso em Privacidade e não promete o contrário.

## Conta do serviço

- `NT AUTHORITY\LocalService`, processo próprio, SID de serviço irrestrito. LocalService pode abrir sessões ETW e habilitar provedores [V em documentação, operação H]. Os canais System e Application já dão leitura a serviços [V].
- `SERVICE_CONFIG_REQUIRED_PRIVILEGES_INFO` só com `SeChangeNotifyPrivilege`. Isso remove `SeImpersonatePrivilege`, um caminho conhecido de escalada.
- Com esse token o serviço **não abre** processos do usuário nem lê a pasta de programas dele [V]. Caminho, pacote e assinante vêm do agente, como rótulo não confiável. Sem rótulo do agente, o programa do dono é gravado como "Não identificado", sem nome, até o rótulo chegar. `SeDebugPrivilege` nunca é adicionado.
- ACL do serviço: o dono consulta e inicia. Não para, não reconfigura.
- O SID de LocalService é compartilhado por outros serviços. Por isso as ACLs citam o **SID do serviço**.
- LocalSystem está fora do serviço. O componente de sensores só o usa quando a conta do dono não pode abrir nada elevado (DECISION_LOG, 24/12/2026). Se a Fase 0 mostrar que uma fonte não funciona com LocalService, tenta-se o SID do serviço no grupo Performance Log Users. Se nem assim, a fonte fica de fora e a decisão volta ao dono.
- `LiveKernelReports` e `sru` ficam de fora.

Estado da prova: permissões lidas em documentação. A operação de ponta a ponta na sessão 0 é o portão 0B do [roteiro](IMPLEMENTATION_ROADMAP.md).

## Pipe

- `D:P(D;;FA;;;NU)(A;;FA;;;<SID do serviço>)(A;;0x12019b;;;<SID do dono>)`. A máscara é leitura e escrita **sem** `FILE_CREATE_PIPE_INSTANCE`. `FILE_GENERIC_WRITE` incluiria esse direito e deixaria o usuário se passar pelo servidor [V].
- `FILE_FLAG_FIRST_PIPE_INSTANCE` e `PIPE_REJECT_REMOTE_CLIENTS`. Nome ocupado: a coleta continua, o pipe tenta de novo a cada 30 s e a falha aparece na bandeja.
- O cliente conecta em nível Identification e confere se o PID do servidor é o do serviço no SCM.
- Pedido de até 64 KB, resposta de até 16 MB, tempo limite de leitura, no máximo 8 clientes e 3 por PID, uma vaga reservada ao agente.
- O SID do dono é mostrado e confirmado na instalação, porque quem aprova o UAC pode ser outra conta.

## Arquivos

- Dados em `C:\ProgramData\Lastro`, criados pelo instalador: `D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;<SID do serviço>)`. Se a pasta já existir com outro dono ou como ponto de reanálise, a instalação para.
- Antes de abrir o banco, o serviço abre a pasta sem seguir junção, confere dono, ACL e caminho final e mantém esse handle aberto. Temporários ficam dentro dela.
- O caminho dos dados e o GUID do volume de backup ficam em chave `HKLM` que só administrador altera.
- Binários só em `Program Files`. Caminho do serviço entre aspas, `SetDefaultDllDirectories`, DLL nativa por caminho absoluto.
- Exportação é escrita pela interface, como usuário.

## Privacidade

| Guarda | Não guarda |
| --- | --- |
| Nome do produto e hash com chave do caminho | Caminho com nome de usuário |
| Tempo por app e por estado | Título, documento, página |
| Bytes por app e alcance | Endereço, porta. Domínio só com a opção ligada pela pessoa |
| Campos técnicos de eventos, por lista do que é permitido em cada ID | Mensagem, usuário, comentário e caminho. No 1074 ficam motivo, tipo e o app já filtrado |
| Identidade de dispositivo em hash | Número de série |

Bloqueio, primeiro uso e tempo por app revelam sono e ausência. Por isso:

- Regra "Aplicativo privado" vale **antes** de gravar, em tudo: tempo, mudanças, contexto de incidente, sessões e frases. O total do PC continua certo.
- Marcar como privado um app que já tem história oferece apagar o passado. O nome fica só no perfil do dono, para a lista em Configurações.
- Cada regra privada guarda também o hash com chave do nome da imagem. Nome igual já conta como privado, mesmo sem agente. Esconder demais é aceitável.
- A chave do hash fica fora do banco e das exportações, e entra no conjunto de backup.
- O detalhe por minuto de app dura 90 dias e pode cair para 30 em Configurações.
- Apagar alcança todas as cópias conhecidas e é reaplicado depois de restaurar. Limites ditos na tela. Ver [DATABASE_DESIGN.md](DATABASE_DESIGN.md).
- Exportação de diagnóstico sai sem nomes de app por padrão, e a pessoa vê o arquivo antes.
- Cópia para fora do PC oferece senha (AES-256 com derivação lenta).

## Outras contas do PC

O PC pode ter mais de uma conta. O agente encerra se não estiver na conta do dono. Programas de outras sessões entram em "Outra conta", sem nome. A sessão 0 é "Serviços do Windows". O total do PC inclui todos.

## Escada de sensores

| Nível | O que é | Estado |
| --- | --- | --- |
| L0 | EMI, NVML, IOCTL de NVMe | Padrão |
| L1 | Ler a memória compartilhada que outro programa já publica, com a origem marcada | Opt-in, Fase 5. Permissão e presença da temperatura da CPU ainda não confirmadas |
| L2 | Processo separado e elevado, com três módulos assinados do PawnIO embutidos (desde a 2.0, sem LibreHardwareMonitor), sobre o PawnIO, que a pessoa já tinha ou aceitou no instalador. Sai quando um anticheat listado inicia | Em uso desde a 2.0, opcional |
| L3 | Distribuir driver, SDK do Ryzen Master, WinRing0 | Rejeitado |

## Anticheat

Com L0 o Lastro não injeta, não abre processo de jogo com direito de memória e não carrega driver. Nenhum fabricante de anticheat deu aval a este desenho, e a ausência de relato de bloqueio não é aval. A FACEIT já bloqueou o PawnIO por causa de um certificado, e o autor diz que resolveu na versão 2.1.0 [V]. Se um jogo reclamar, a pessoa pausa a coleta pela bandeja, e o jogo entra em uma lista que pausa sozinha.


## Distribuição

O app é público, e os arquivos ainda não têm assinatura que o Windows reconheça. O Smart App Control, quando ligado, pode bloquear o programa (DECISION_LOG, 25/12/2026). Nunca aconselhar a desligar essa proteção. O atualizador existe desde a 2.6.0 e está descrito abaixo.

Uma opção estudada: Azure Artifact Signing, cerca de US$ 9,99 por mês, pessoas físicas só nos EUA e Canadá [V], e isso exige decisão do dono. A assinatura não elimina o aviso do SmartScreen para arquivo novo.

### Atualização por dentro do Lastro (2.6.0)

O Lastro lê `atualizacao.txt` da versão mais recente na página do projeto. O arquivo traz versão, tamanho, SHA-256 e novidades, com assinatura ECDSA P-256. As chaves públicas, a de uso e a reserva, vêm dentro do programa. As privadas não ficam no repositório nem no GitHub.

| Risco | Defesa |
| --- | --- |
| Conta do GitHub invadida, ou resposta trocada na rede | Sem assinatura certa o aviso é ignorado |
| Volta forçada para uma versão antiga | Só versão maior que a instalada |
| Arquivo trocado entre conferir e abrir | O arquivo fica aberto sem permitir escrita, troca nem exclusão, primeiro pelo Lastro e depois pelo próprio instalador |
| Programa comum ganhar administrador | Nenhuma tarefa ou serviço instala sozinho. Quem eleva é o pedido do Windows, aceito pela pessoa |
| Versão nova que não funciona | A mesma volta automática do instalador, com a conta das ventoinhas |

O que fica de fora: quem já controla a conta da pessoa neste PC, e quem tiver uma chave privada. Perder as duas chaves obriga todos a baixar pela página outra vez.

### Fechar por completo (2.6.0)

O serviço para a si mesmo a pedido do dono, pelo canal que só o dono abre. Antes de parar, devolve as ventoinhas; o componente de sensores devolve o que faltar e sai. Uma anotação em pasta de administrador o mantém fechado até o serviço voltar ou o PC ligar. O dono ganhou um direito a mais, abrir a tarefa do componente, sem poder mudar o programa nem os argumentos dela.

## Verificações de segurança

ACL de pasta, pipe e serviço lidas e comparadas com o esperado. Pasta criada antes por usuário comum. Junção no lugar da pasta. Segundo servidor com o mesmo nome de pipe. 1 milhão de quadros aleatórios. Cliente remoto. Outra conta local. Privilégios do token do serviço. Nenhuma conexão de rede além das atualizações descritas acima. Busca no banco, WAL e backups por caminho de usuário, título, endereço e nome de app marcado privado depois de usado. Nome do pipe ocupado por outro programa com a coleta seguindo. Junção plantada antes de atualizar e de remover. Troca rápida de usuário.

## Componente de sensores

Realiza o degrau L2, em uso desde a 2.0. Placa e notebook não provados passam pela conferência antes de seguir a curva (DECISION_LOG, 28/12/2026).

| Ameaça | Barreira |
| --- | --- |
| Programa comum comandar ventoinha | Canal só para a conta do serviço, dono Administradores, rede negada |
| Impostor no lugar do componente | O serviço confere o dono do canal antes de falar |
| Serviço com defeito pedir valor perigoso | Piso e teto da peça conferidos também no componente |
| Serviço morrer | Empréstimo de 5 s vence, e o componente devolve |
| Componente travar | O vigia encerra o processo, e o agendamento abre outro, que leva a 100 % o que ficou |
| Componente morto à força | O vigia, em outro processo, devolve as ventoinhas. Se os dois morrerem juntos, a tarefa agendada reabre o componente em até 1 minuto, e ele devolve |
| BIOS ou placa trocada | A autorização deixa de valer |
| Dois programas no comando | O serviço recusa com outro programa de ventoinhas aberto, e sai se perceber outro |
