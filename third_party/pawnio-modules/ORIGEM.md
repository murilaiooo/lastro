# Módulos do PawnIO

Sete módulos assinados que o driver PawnIO executa. O driver recusa módulo sem a assinatura do autor, então estes arquivos não podem ser alterados.

| Arquivo | Para quê | SHA-256 |
|---|---|---|
| `LpcIO.bin` | Portas do chip da placa-mãe (NCT6687D) | `3dcf8b2bc80ff642d97c4608511a818642b5bf315ff53df3df393d043e71d101` |
| `AMDFamily17.bin` | Temperatura do processador AMD, só leitura | `099dc01d6db97ea997fec4a461e191cc64b9d7ce47c9d2153c451c56c2adcf50` |
| `IntelMSR.bin` | Temperatura do processador Intel. O módulo sabe escrever, o Lastro só chama a leitura | `ed41a0d0de082f4668a9caccb9681ebbad97a8ed3452c41918dda1eb454b77a9` |
| `SmbusPIIX4.bin` | Temperatura dos pentes DDR5. O módulo sabe escrever, o Lastro só chama a leitura | `3f8b44c93eb030d59fb68c6fdc6857c61313eab2b6aa0ed64595396d71bf3ea3` |
| `LpcThinkpadEC.bin` | Ventoinha dos Lenovo ThinkPad. O módulo confere se o notebook é um ThinkPad | `54bbf7f10d3511abfff167597485926ddf1587045f6ae849671cfaa85f97a1db` |
| `LpcACPIEC.bin` | A mesma ventoinha, nos ThinkPad sem a segunda porta | `c38fd116e7aff4d1fdb0a494e296be0a6708e5a22fc72f14587442fb7f8f7906` |
| `DellSMM.bin` | Ventoinhas de alguns Dell Latitude, Precision e G5. O módulo confere se é um Dell | `15c32962fdef19258546ae4c232088d80957eeaa87996e9c2c1e6f85c04ca155` |

- Autor: namazso, projeto PawnIO.Modules. Licença: LGPL 2.1 ou posterior.
- Código-fonte: https://github.com/namazso/PawnIO.Modules
- Os quatro primeiros saíram do pacote NuGet LibreHardwareMonitorLib 0.9.6, onde vêm embutidos. O Lastro 2.0 não usa mais essa biblioteca. Os três últimos são do pacote PawnIO.Modules 0.2.12.
- Ficam embutidos no `Lastro.Sensores.exe`.
