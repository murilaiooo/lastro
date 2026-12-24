# Fontes

Consultadas em 12/12/2026. **L** página lida. **T** só trecho de busca, tratar como pista. **R** relato de usuário, não estudo. Medições locais estão em [ENVIRONMENT.md](ENVIRONMENT.md).

## Energia e tempo

| Fonte | Sustenta |
| --- | --- |
| [Energy Meter Interface](https://learn.microsoft.com/en-us/windows-hardware/drivers/powermeter/energy-meter-interface), [IOCTL_EMI_GET_MEASUREMENT](https://learn.microsoft.com/en-us/windows/win32/api/emi/ni-emi-ioctl_emi_get_measurement) L | EMI, unidade, dependência de quem lê |
| [amd_energy no Linux](https://www.kernel.org/doc/Documentation/hwmon/amd_energy.rst) L | Registro de 32 bits |
| [RAPL em Zen 2](https://ar5iv.labs.arxiv.org/html/2108.00808) L | RAPL modelado, sem a maior parte da RAM |
| [NVML, energia total](https://docs.nvidia.com/deploy/archive/R470/nvml-api/group__nvmlDeviceQueries.html) L | mJ desde a carga do driver |
| [Exatidão do NVML](https://arxiv.org/html/2312.02741v3) L | ±5%, erro proporcional. Não testou o contador nem esta geração |
| [Fórum NVIDIA](https://forums.developer.nvidia.com/t/336318) R | Contador abaixo da potência em repouso |
| [Teste de fonte de 650 W](https://www.tomshardware.com/reviews/xpg-core-reactor-650w-power-supply-review/2) L | Perda fixa mais proporcional |
| [Comparação de medidores por processo](https://arxiv.org/html/2512.06806v1) L | Erro de atribuição por tempo |
| [Energia por app na Microsoft](https://devblogs.microsoft.com/sustainable-software/measuring-your-application-power-and-carbon-impact-part-1/) L | E3 pede bateria |
| [Tempo de interrupção](https://learn.microsoft.com/en-us/windows/win32/sysinfo/interrupt-time), [QPC](https://learn.microsoft.com/en-us/windows/win32/sysinfo/acquiring-high-resolution-time-stamps) L | O que inclui suspensão |
| [Evento 41](https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/event-id-41-restart) L | Código zero não separa causas |
| [GetLastInputInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getlastinputinfo) L, [Steam Input](https://steamcommunity.com/groups/SteamClientBeta/discussions/3/3887226156980206582) R | Presença |

### Tarifas usadas como caso de teste

| Plano | Regra em 12/2026 |
| --- | --- |

## Rede e processos

| Fonte | Sustenta |
| --- | --- |
| [StartTrace](https://learn.microsoft.com/en-us/windows/win32/api/evntrace/nf-evntrace-starttracew), [EnableTraceEx2](https://learn.microsoft.com/en-us/windows/win32/api/evntrace/nf-evntrace-enabletraceex2), [propriedades](https://learn.microsoft.com/en-us/windows/win32/api/evntrace/ns-evntrace-event_trace_properties) L | Contas permitidas, limites, buffers |
| [TcpIp ETW](https://learn.microsoft.com/en-us/windows/win32/etw/tcpip), [System Informer](https://github.com/winsiderss/systeminformer/blob/master/plugins/ExtendedTools/etwmon.c) L | PID do payload |
| [EStats](https://learn.microsoft.com/en-us/windows/win32/api/iphlpapi/nf-iphlpapi-setpertcpconnectionestats), [etl2pcapng](https://github.com/microsoft/etl2pcapng) L | Por que não |
| [MIB_IF_ROW2](https://learn.microsoft.com/en-us/windows/win32/api/netioapi/ns-netioapi-mib_if_row2), [notificação](https://learn.microsoft.com/en-us/windows/win32/api/netioapi/nf-netioapi-notifyipinterfacechange) L | Total físico |
| [NtQuerySystemInformation](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntquerysysteminformation), [phnt](https://github.com/winsiderss/systeminformer/blob/master/phnt/include/ntexapi.h) L | Enumeração e risco de mudança |
| [Contador de VRAM por processo](https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/gpu-process-memory-counters-report-wrong-value) L | Valor errado conhecido |

## Plataforma

| Fonte | Sustenta |
| --- | --- |
| [WAL](https://sqlite.org/wal.html), [pragmas](https://sqlite.org/pragma.html), [WITHOUT ROWID](https://sqlite.org/withoutrowid.html) L | Durabilidade, erro corrigido na 3.51.3, largura de linha |
| [Microsoft.Data.Sqlite 10.0.16](https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.16) L | Versão do SQLite embutida |
| [FlushFileBuffers e SATA](https://devblogs.microsoft.com/oldnewthing/20170510-00/?p=95505) L, [SSDs que perdem dado](https://www.tomshardware.com/news/sk-hynix-sabrent-rocket-ssds-data-loss) L | Nunca prometer perda zero |
| [TraceEvent e AOT](https://github.com/microsoft/perfview/pull/2251), [AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) L | Sem AOT |
| [Novidades do WPF](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100), [roteiro](https://github.com/dotnet/wpf/blob/main/roadmap.md) L | Fluent incompleto |
| [ScottPlot](https://scottplot.net/cookbook/5/) L | Oráculo |
| [WTSQueryUserToken](https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/nf-wtsapi32-wtsqueryusertoken), [serviços interativos](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services) L | Por que há agente |
| [Inno Setup](https://jrsoftware.org/isorder.php), [WiX OSMF](https://docs.firegiant.com/wix/osmf/), [MSIX com serviço](https://learn.microsoft.com/en-us/windows/msix/packaging-tool/convert-an-installer-with-services), [DuckDB](https://duckdb.org/docs/2.0/connect/concurrency.html) L | Escolhas e rejeições |

## Segurança e jogos

| Fonte | Sustenta |
| --- | --- |
| [Direitos de pipe](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights), [LocalService](https://learn.microsoft.com/en-us/windows/win32/services/localservice-account), [privilégios exigidos](https://learn.microsoft.com/en-us/windows/win32/api/winsvc/ns-winsvc-service_required_privileges_infow) L | SDDL e conta |
| [Abuso de exclusão arbitrária](https://www.zerodayinitiative.com/blog/2022/3/16/abusing-arbitrary-file-deletes-to-escalate-privilege-and-other-great-tricks), [DLLs](https://learn.microsoft.com/windows/win32/dlls/dynamic-link-library-security) L | Pastas e carregamento |
| [Alerta do WinRing0](https://support.microsoft.com/windows/security/threat-malware-protection/microsoft-defender-antivirus-alert-vulnerabledriver-winnt-winring0), [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases), [PawnIO](https://github.com/namazso/PawnIO.Setup/issues/1) L | Escada de sensores |
| [CVE-2019-16098](https://nvd.nist.gov/vuln/detail/CVE-2019-16098), [CVE-2023-20564](https://cveawg.mitre.org/api/cve/CVE-2023-20564), [MSI Ambient Link](https://www.coresecurity.com/core-labs/advisories/msi-ambient-link-multiple-vulnerabilities), [LOLDrivers](https://www.loldrivers.io/drivers/e32bc3da-4db1-4858-a62c-6fbe4db6afbd/), [lista da Microsoft](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/microsoft-recommended-driver-block-rules) L | Histórico dos drivers |
| [PresentMon](https://github.com/GameTechDev/PresentMon/releases) L | "1% low" tem várias definições |
| [Testes de equivalência](https://pmc.ncbi.nlm.nih.gov/articles/PMC5502906) L | Protocolo de jogo |
| [Assinatura](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options), [elegibilidade](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart) L | Custo e limites |

## Produto

| Fonte | Sustenta |
| --- | --- |
| [Monitor de confiabilidade em branco](https://techcommunity.microsoft.com/discussions/windows10space/reliability-monitor-is-blank-for-weeks/4505333) R | Ingestão própria |
| [ActivityWatch e vídeo](https://forum.activitywatch.net/t/theres-no-data-when-im-watching-a-video-on-youtube/863) R | Entrada não é presença |
| [Abandono de rastreadores](https://pmc.ncbi.nlm.nih.gov/articles/PMC5428074/) L | Zero manutenção |
| [below](https://developers.facebook.com/blog/post/2021/09/21/below-time-travelling-resource-monitoring-tool/), [Netdata](https://learn.netdata.cloud/docs/ml-and-troubleshooting/metric-correlations) L | Voltar no tempo e comparar janelas |

## Design

| Visto | Aproveitado | Rejeitado |
| --- | --- | --- |
| [Instruments](https://developer.apple.com/tutorials/instruments/identifying-a-hang) | Trilhas com cabeçalho e uma régua | Selos |
| [Ableton](https://www.ableton.com/en/live-manual/12/arrangement-view/) | Visão geral sobre a régua, fundo claro | Uma cor por trilha |
| [Little Snitch](https://help.obdev.at/littlesnitch5/lsm-traffic-diagram) | Rede espelhada, seleção que apaga o resto | Verde e vermelho |
| [WPA](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/introduction-to-the-wpa-user-interface) | Tabela presa ao intervalo | Painéis demais |
| [Tracy](https://github.com/wolfpld/tracy), [Grafana](https://grafana.com/docs/grafana/latest/visualizations/panels-visualizations/visualizations/state-timeline/), [Flight Log Analyzer](https://www.mathworks.com/help/uav/ref/flightloganalyzer-app.html) | Densidade, rótulo dentro do intervalo, faixa de estado | Janelas flutuantes |
| [System Informer](https://systeminformer.com/), [iStat](https://bjango.com/mac/istatmenus/), [Sublime Merge](https://www.sublimemerge.com/) | Valor direto na trilha, ação na seleção | Anéis, grade pesada |
| [Bahnschrift](https://learn.microsoft.com/en-us/typography/font-list/bahnschrift) | Números e régua | Redistribuir |

Não vistos: Bloomberg Terminal (bloqueou a página), osciloscópio e gravador de voo certificado.

## O que ninguém conseguiu verificar

Exatidão do contador em Zen 5. Volta do contador no Windows. Contador NVML depois de reinício do driver e em repouso. Consumo real em suspensão e desligado. Efeito de controle de jogo em `GetLastInputInfo`. ETW com LocalService e seu custo. Latência de gravação deste NVMe. Posição de EAC, BattlEye, VAC e Vanguard sobre PresentMon e PawnIO. Estado exato dos drivers da MSI.
