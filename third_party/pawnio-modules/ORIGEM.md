# Módulos do PawnIO

Quatro módulos assinados que o driver PawnIO executa. O driver recusa módulo sem a assinatura do autor, então estes arquivos não podem ser alterados.

| Arquivo | Para quê | SHA-256 |
|---|---|---|
| `LpcIO.bin` | Portas do chip da placa-mãe (NCT6687D) | `3dcf8b2bc80ff642d97c4608511a818642b5bf315ff53df3df393d043e71d101` |
| `AMDFamily17.bin` | Temperatura do processador AMD, só leitura | `099dc01d6db97ea997fec4a461e191cc64b9d7ce47c9d2153c451c56c2adcf50` |
| `IntelMSR.bin` | Temperatura do processador Intel. O módulo sabe escrever, o Lastro só chama a leitura | `ed41a0d0de082f4668a9caccb9681ebbad97a8ed3452c41918dda1eb454b77a9` |
| `SmbusPIIX4.bin` | Temperatura dos pentes DDR5. O módulo sabe escrever, o Lastro só chama a leitura | `3f8b44c93eb030d59fb68c6fdc6857c61313eab2b6aa0ed64595396d71bf3ea3` |

- Autor: namazso, projeto PawnIO.Modules. Licença: LGPL 2.1 ou posterior.
- Código-fonte: https://github.com/namazso/PawnIO.Modules
- Tirados do pacote NuGet LibreHardwareMonitorLib 0.9.6, onde vêm embutidos. O Lastro 2.0 não usa mais essa biblioteca, só estes quatro módulos.
- São 66 KB no total. Ficam embutidos no `Lastro.Sensores.exe`.
