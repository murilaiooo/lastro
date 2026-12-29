# Política de privacidade

[In English](PRIVACY.md)

O Lastro grava tudo no seu próprio PC. Não há conta, telemetria nem propaganda, e o projeto não tem servidor.

## O que fica no seu PC

Temperaturas, rotações, uso, energia, totais de rede por programa, eventos do Windows e os seus ajustes. O histórico fica em `C:\ProgramData\Lastro`, ou na pasta configurada no seu PC. Você pode apagar ao desinstalar. O Lastro não grava título de janela, linha de comando nem endereço remoto. Gravar o nome dos sites com que cada programa fala é opcional e vem desligado.

## Quando o Lastro usa a internet

| Quando | Para onde vai | O que envia |
| --- | --- | --- |
| Ao abrir e de hora em hora, para ver se há versão nova. Dá para desligar nas Configurações | GitHub | Um pedido simples, sem nada sobre você ou o seu PC |
| Quando você clica para atualizar o Lastro | GitHub | O pedido do arquivo |
| Quando você procura atualizações de programas ou drivers, e uma vez por semana sozinho. Dá para mudar o intervalo ou desligar nas Configurações | Gerenciador de Pacotes do Windows e Windows Update, pelo próprio Windows | O que o Windows envia para eles |
| Na mesma procura, se houver placa NVIDIA | NVIDIA | O modelo da placa e a versão do Windows |
| Quando você clica para instalar o driver da NVIDIA | NVIDIA | O pedido do arquivo |
| Quando você aceita o driver PawnIO no instalador | Gerenciador de Pacotes do Windows, do endereço oficial do driver | O que o Windows envia para ele |

Como em qualquer acesso à internet, esses serviços veem o seu endereço IP. Valem as políticas deles: [GitHub](https://docs.github.com/pt/site-policy/privacy-policies/github-general-privacy-statement), [Microsoft](https://privacy.microsoft.com/pt-br/privacystatement), [NVIDIA](https://www.nvidia.com/pt-br/about-nvidia/privacy-policy/).

O relatório de compatibilidade é só um texto na sua tela. Nada é enviado, a não ser que você copie e publique.
