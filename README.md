<p align="center"><img src="docs/images/banner.png" alt="Lastro banner: temperature curves over time beside the project name" width="100%"></p>

<p align="center"><b>English</b> · <a href="README.pt-BR.md">Português</a></p>

<p align="center"><a href="https://murilaiooo.github.io/lastro/#en"><b>See the Lastro website</b></a></p>

<p align="center"><a href="https://murilaiooo.github.io/lastro/#video-en"><img src="docs/imagens/en/video.webp" alt="Lastro presentation video: a single line becomes the tide, the temperature chart, the lit fans and, at the end, the whole drawing" width="800"></a><br><a href="https://murilaiooo.github.io/lastro/#video-en"><b>Watch the video, with sound</b></a></p>

# Lastro

Hardware monitor and history for Windows 11 PCs. It records temperatures, fans, energy, network and program usage, and it can control the fans. The data stays on the PC. When it opens, and once an hour, it asks this page whether there is a new version, and you can turn that off. Apart from that, it only uses the internet when you click to look for or install something.

The app and the installer speak English and Brazilian Portuguese. They follow the Windows language, and you can switch in Settings.

![Lastro's live home screen: one sentence says whether everything is fine, with fan modes and lights one click away](docs/imagens/en/inicio.gif)

*Every screen on this page uses made-up data and a simulated board. No number comes from a real PC.*

## Download and install

**[Download the installer](https://github.com/murilaiooo/lastro/releases/latest)**: on the page that opens, under **Assets**, click `Instalar-Lastro-2.12.0.exe`. It is for 64-bit Windows 11. The file is 62 MB and nothing else has to be downloaded first.

![The installer: it explains each permission, installs, and says when it is ready](docs/imagens/en/instalador.gif)

1. Open the downloaded file and click **Get started**.
2. Read what Lastro needs. Each permission says what it is for, and the optional ones have a switch.
3. Click **Install**. Windows asks once for permission: answer **Yes**.
4. In about a minute you see **All set**. Lastro finds the parts by itself and hides what your PC does not have.

**Windows may show "Windows protected your PC".** The installer does not have a paid digital signature yet, so Windows does not know the author. Do not turn off any protection. If you downloaded it from this page and want to continue, click **More info** and then **Run anyway**. If in doubt, do not open it.

**With Smart App Control on, Lastro does not install yet.** This Windows 11 protection comes turned on in some new PCs and refuses programs without a recognized digital signature. The installer notices, explains and stops before changing anything. Do not turn the protection off because of it: signing is being looked into.

<details>
<summary>Check that the file is the one that was published</summary>

Open Terminal in the file's folder and compare the result with the `.sha256` file on the same page:

```powershell
Get-FileHash .\Instalar-Lastro-2.12.0.exe
```

</details>

**After that, new versions arrive inside Lastro**: the version button in the top bar turns into **Update**, you click it, accept the Windows prompt, and it reopens already updated. If the new version does not work, the previous one comes back by itself. Lastro only accepts files signed by the project. If you have 2.5.1 or earlier, you need to download it here one more time.

**If something fails halfway**, the installer undoes what it did and leaves the PC as it was. **To remove it**, use Windows Settings, Installed apps, Lastro. The fans go back to the PC's own control, and you choose whether to delete the history.

### What the installer asks for, and why

| Permission | What for | Can you refuse? |
| --- | --- | --- |
| Run in the background | A service records the history while the window is closed | No |
| Read the parts as administrator | Several temperatures only answer that way | No |
| Start with Windows | The icon next to the clock, with the alerts | Yes, in Windows, under Startup apps |
| [PawnIO](https://pawnio.eu) driver | Reading the processor temperature. It is by another author, free, and downloaded from their official address | Yes |
| Be able to take care of the fans | Starts in Standard mode, which suits most PCs, and goes back to automatic with one click | Yes |

## On a laptop

![Home on a laptop: battery in place of the fans](docs/imagens/en/notebook-inicio.gif)

- Shows the battery: charge, how long it should last, how much it is using, health and full cycles, depending on what it reports
- Integrated graphics, dedicated graphics, or both. A dedicated card that Windows switched off to save battery appears as asleep, and Lastro does not wake it
- Fans: speed, live chart and the same ready-made modes as on a desktop, on the models Lastro knows how to control. On the others, the screen shows what can be read and says why there is no control
- Lights disappear from the menu when Lastro cannot reach them
- A temperature the laptop does not report is shown as missing, with the reason

**No real laptop has been tested yet.** The calculations were proven with simulated data, and the installer on clean, disposable Windows installations. If yours is the first, [tell us how it went](https://github.com/murilaiooo/lastro/issues/new/choose).

<details>
<summary>More laptop screens</summary>

| | |
| --- | --- |
| **Parts, with the battery**<br>![Parts, with the battery](docs/imagens/en/notebook-simples-pecas.gif) | **Temperatures**<br>![Temperatures](docs/imagens/en/notebook-temperaturas-simples.gif) |

</details>

## State of 2.12.0

Fan control was proven with the installed program: six real fans obeyed, and returned to the firmware when the program was killed on purpose. **Do not replace your fan control with it yet**: sleep, hibernation and several days of use are still missing. From a cold start, the service opened in 18 seconds and the fans followed their curves in about 24, in a single measurement. The numbers are in [docs/resultados](docs/resultados/ventoinhas-fisico-2.0.md).

## Does it work on my PC?

Lastro was made and proven on **a single PC**: Ryzen 9000, GeForce RTX 5060, MSI MAG B650 TOMAHAWK WIFI motherboard and Windows 11. On others it looks for what exists and explains what is missing, but **nobody has proven it yet**. If you test it, [tell us how it went](https://github.com/murilaiooo/lastro/issues/new/choose).

| Feature | Proven | Should work, not proven | Not yet |
| --- | --- | --- | --- |
| Usage, programs, internet, history, drives | The PC above | Any PC with 64-bit Windows 11 | Windows 10 and ARM have not been tried |
| Processor temperature | Ryzen 9000 | Ryzen and Threadripper from nearby families; Intel with a package sensor | Older AMD |
| Processor power | Ryzen 9000 | Where Windows exposes the energy counter | |
| Graphics card temperature, power and fans | GeForce RTX 5060 | Other GeForce cards | Radeon and Intel: usage and, where Windows reports it, temperature. No power or fans |
| Motherboard fans | MSI MAG B650 TOMAHAWK WIFI (MS-7D75) | Other MSI boards with the NCT6687D chip; ASUS and ASRock with a Nuvoton NCT6779D to NCT6799D chip; Gigabyte with an ITE IT8620E to IT8696E chip | NCT6683D, NCT6686D and the NCT6687D outside MSI: read-only. Other chips: nothing is read or controlled |
| Motherboard voltages | The same MSI board | | Any other |
| Motherboard lights | The same MSI board | | Any other |
| Laptop fans | | Control: Lenovo ThinkPad, Legion and LOQ; ASUS ROG and TUF; Acer Predator and Nitro; HP OMEN and Victus; Alienware and Dell G; some Dell Latitude and Precision; MSI. Only on models whose firmware answers as expected | Control on other laptops: there is no known safe way. Where the manufacturer offers it, the speed is shown |
| Battery | | Laptops with Windows 11, depending on what the battery reports | |
| Memory temperature | DDR5 on an AMD platform | | Intel and DDR4 |

**On a board not proven yet, the fan has to show that it obeys.** Lastro asks for more speed and watches the fan. If it does not follow, if the reading disappears or if the PC gets hot before that, the fan goes back to the board. A header that looks like a water pump is not touched, and no fan stays below 30%. What Lastro does not know never receives commands. Under **Settings, About** there is a compatibility report, without personal data, to copy and paste on the project page.

## Everything it does

This applies to version 2.12.0. The 🧪 sign marks what is ready but **still has to be proven in real use**.

**Jump to:** [Install](#download-and-install) · [Laptop](#on-a-laptop) · [Fans](#fans) · [Temperatures](#temperatures) · [Parts and drives](#parts-and-drives) · [Drivers and updates](#drivers-and-updates) · [Energy](#energy) · [Internet](#internet) · [Programs and usage](#programs-and-usage) · [Optimize Windows](#optimize-windows) · [Games](#games) · [History](#history-and-problems) · [Alerts](#alerts-and-the-icon-next-to-the-clock) · [Appearance](#appearance-and-ease-of-use) · [Data](#your-data) · [Automation](#automation) · [**What is coming**](#what-is-coming)

### Fans

![Fans in Quiet mode: the speed rises when the PC gets warmer](docs/imagens/en/ventoinhas-modos.gif)

- Live speed of each fan, with chart and history
- Ready-made modes: PC automatic, Quiet, Balanced and Cool
- Fixed speed or a curve for each fan
- 🧪 Several types of curve: graph with points, linear, trigger, automatic, combined, and one that follows another fan
- 🧪 Sensors you create: the highest, the average, the difference, with an offset in degrees or read from a file
- 🧪 Smooth response, so the fan does not keep speeding up and slowing down
- 🧪 Calibration, and detection of which reading belongs to which fan
- Profiles: save, switch, export, and import curves from another program
- Protection: a failed reading or a temperature that is too high speeds the fan up or returns it to automatic

Control passed on six real fans, with failures caused on purpose ([result](docs/resultados/ventoinhas-fisico-2.0.md)). Restarting passed once: the curves came back by themselves. Sleep, hibernation and several days of use are still missing. **Do not replace your fan control with it yet.** Only one motherboard has been proven: see [Does it work on my PC?](#does-it-work-on-my-pc).

<details>
<summary>More fan screens</summary>

| | |
| --- | --- |
| **One card per fan**<br>![One card per fan](docs/imagens/en/ventoinhas-comando.gif) | **Dragging the curve**<br>![A point of the curve being dragged](docs/imagens/en/ventoinhas-curvas.gif) |
| **First choice**<br>![First choice](docs/imagens/en/ventoinhas-inicio.gif) | **Settings of one fan**<br>![Settings of one fan](docs/imagens/en/ventoinhas-detalhe.gif) |
| **Starting a profile**<br>![Starting a profile](docs/imagens/en/ventoinhas-perfis.gif) | **Step by step calibration**<br>![Step by step calibration](docs/imagens/en/ventoinhas-calibracao.gif) |

</details>

### Temperatures

![Live temperatures: one word and one chart for each part](docs/imagens/en/temperaturas-simples.gif)

- Processor, graphics card, motherboard, SSD and hard drive, depending on what each part reports
- One word for each part: normal, hot or very hot
- Live chart and history, with minimum, average and maximum
- Comparison with another period, or together with power, usage and fans
- Alerts per sensor: above, below, stuck or without a reading
- Temperature of DDR5 memory modules

<details>
<summary>More temperature screens</summary>

| | |
| --- | --- |
| **All sensors**<br>![All sensors](docs/imagens/en/temperaturas.gif) | **Alerts per sensor**<br>![Alerts per sensor](docs/imagens/en/temperaturas-alertas.gif) |

</details>

### Parts and drives

![Parts: the details of each one and the health of the drives](docs/imagens/en/simples-pecas.gif)

- Processor, graphics card and memory usage, with history
- Processor and graphics card clock speed, and the usage of each core
- Free space, and who read and wrote the most in each period
- Details of the processor, graphics card, memory modules and motherboard
- Health of every drive, NVMe and SATA, with a simple grade: good, attention or bad
- List of parts, BIOS and drivers, with what changed
- 🧪 Voltages measured by the motherboard, live: 12 V, 5 V, 3.3 V, processor and memory. No history, and only on the proven MSI board

<details>
<summary>More screens of parts and drives</summary>

| | |
| --- | --- |
| **Summary**<br>![Summary](docs/imagens/en/hardware.gif) | **Processor**<br>![Processor](docs/imagens/en/hardware-processador.gif) |
| **Graphics card**<br>![Graphics card](docs/imagens/en/hardware-video.gif) | **Memory**<br>![Memory](docs/imagens/en/hardware-memoria.gif) |
| **Drives**<br>![Drives](docs/imagens/en/hardware-discos.gif) | **Drive space and health**<br>![Drive space and health](docs/imagens/en/armazenamento.gif) |

</details>

### Lights

![Lights: the pattern moves between the fans, the same way it goes to the PC](docs/imagens/en/luzes.gif)

- 26 patterns that use all the fans as a single screen, each fan with its own role. In the eclipse, the top one is the Sun, the bottom one is the horizon and the rear ones are the starry sky. In the prism, white light comes from behind and opens into colors at the front. There are also lava lamp, black hole, tide, fireflies, silk, aurora and others
- Each pattern has its own colors. In 16 of them you can pick your own, and Lastro creates shadow, neighboring color and glow from it
- 🧪 The processor temperature becomes a thermometer that climbs from one fan to the next
- 🧪 Five effects follow the music that is playing: beat, equalizer, comet, fireworks and dancing fire. Party mode shuffles all five and switches on the beat. The sound is only heard live, inside the PC: nothing is recorded or sent, and the microphone is not used
- Smooth movement: no light changes by more than a fifth of the scale from one frame to the next, and a test checks that in every pattern except the ones that follow sound
- 🧪 You say where yours are: Lastro lights each fan in a color and you point to its place. From one to eight
- Fans appear where they are in the PC, using the same calculation that goes to the real lights
- The board's original effects are still there. They work with Lastro closed and, 🧪 if you want, are stored for when the PC turns on
- Color, speed, brightness, three profiles, a color wheel, and a way back to the lights you had before Lastro

The patterns need the Lastro icon to be running.

It works on the MSI MAG B650 TOMAHAWK WIFI. The board accepted and confirmed the effects tested. It does not need the manufacturer's program: if that is open, it controls the same lights, and the last change wins. Other motherboards do not have lights in Lastro yet. Memory, keyboard and mouse lights are not included.

<details>
<summary>More light screens</summary>

| | |
| --- | --- |
| **All effects**<br>![All effects](docs/imagens/en/luzes-avancado.gif) | **Where your fans are**<br>![Where your fans are](docs/imagens/en/simples-luzes-lugares.gif) |

</details>

### Tuning

![Rules: power plan, priority and cores for each program](docs/imagens/en/simples-regras.gif)

- 🧪 Power limit for GeForce cards, within the range the card accepts, with a one-click return to default. It resets on restart and does not work while another card tuning program is open
- 🧪 Maximum clock speed for GeForce cards, with the same rules. Lastro does not go above the factory speed
- 🧪 Rules per program: power plan, priority and half the cores. The plan returns when the program closes, with a warning if it would turn off the screen or suspend the PC

### Drivers and updates

![Drivers: status, installed version and newest version](docs/imagens/en/simples-drivers.gif)

- One screen just for drivers: status, installed version, date and the newest known version
- Searches Windows Update and, for GeForce cards, NVIDIA itself
- Button to the manufacturer's site. The BIOS appears with its installed version, and Lastro never installs it
- 🧪 Install Windows Update drivers from Lastro, one or all of them in line, with a progress bar and a restore point when Windows allows it
- 🧪 Install the GeForce driver from Lastro: it downloads from NVIDIA's site and only opens if NVIDIA's signature is correct
- Every installed program in one list, with search, its version, size and maker
- Uninstall a program from there: Lastro opens the program's own uninstaller and checks that it is really gone
- Which ones have a new version in the official winget catalog: update one, several or all of them in line, with progress and the result of each one, or ignore
- What the catalog does not know shows as "Not in the catalog", never as "Up to date"
- List of what was updated, with the previous version
- Looks for program and driver updates by itself, once a week. Change the interval or turn it off in Settings

Nothing updates by itself, not even Lastro: it tells you, and you decide. When the newest version cannot be known, the screen says where it looked. Updating a program was tested for real; installing drivers was not yet.

<details>
<summary>More update screens</summary>

| | |
| --- | --- |
| **Installed programs and new versions**<br>![Installed programs and new versions](docs/imagens/en/simples-atualizar.gif) | |

</details>

### Energy

![Measured energy and cost](docs/imagens/en/energia.gif)

- Measured consumption of the processor and graphics card, which is not that of the whole PC
- Cost on the electricity bill, with your price per kWh
- Estimate for the whole PC, if you enter the rest of the consumption

### Internet

![Live internet: current speed and who used it](docs/imagens/en/internet-simples.gif)

- Current speed, download and upload
- How much each program used, with history
- 🧪 Block a program's internet access through the Windows Firewall, and unblock it in one click
- 🧪 Alert when a program uses the internet for the first time: optional, off by default
- Domains each program talked to: optional, off by default and stored only on the PC

<details>
<summary>More internet screens</summary>

| | |
| --- | --- |
| **Traffic per app**<br>![Traffic per app](docs/imagens/en/rede.gif) | **Blocking a program**<br>![Blocking a program](docs/imagens/en/simples-bloquear.gif) |
| **Destinations, optional**<br>![Destinations, optional](docs/imagens/en/rede-destinos.gif) | |

</details>

### Programs and usage

![Programs: the most used and the ones that demanded the most from the PC](docs/imagens/en/simples-programas.gif)

- Time with each program in front
- How much each one demanded from processor, graphics card, memory and drive
- Time with the PC on, in use, and with nobody there
- Usage map by hour and timeline of the day

<details>
<summary>More usage screens</summary>

| | |
| --- | --- |
| **Details of each app**<br>![Details of each app](docs/imagens/en/aplicativos.gif) | **Usage by hour and timeline**<br>![Usage by hour and timeline](docs/imagens/en/atividade.gif) |

</details>

### Optimize Windows

![Optimize the PC with one click](docs/imagens/en/simples-otimizar.gif)

- **One button** applies the recommended tweaks: it removes ads, suggestions and data collection. It shows everything before starting, and **Undo all** puts each value back to what it was
- One switch for each tweak, which says what happens when it is on and when it is off, and shows how it is now
- Remove apps that come with Windows, only the ones you select
- Choose what opens with Windows
- Delete temporary files and empty the Recycle Bin, with the size shown first
- Antivirus, firewall and updates stay as they are. The full list and what is left out are in [Optimizations](docs/OTIMIZACOES.md) (in Portuguese)

### Taskbar

![Temperatures and batteries on the taskbar, with the color following the value](docs/imagens/barra-de-tarefas.gif)

- Live download and upload next to the clock, followed by the processor and graphics card temperature
- Battery of wireless mice, keyboards, headsets and controllers, which appear and disappear on their own
- A ring with a gradient: blue to red for heat, green to red for battery
- It hides in full screen and when there is no room. Right-click to choose what it shows
- Proven with a Logitech mouse, an Xbox controller over Bluetooth and AirPods Pro. 🧪 Other Bluetooth devices whose battery Windows shows. 🧪 Mice with their own receiver: Kysona, VXE, ATK, Pulsar, Redragon, Razer, SteelSeries, ASUS ROG, Glorious, LAMZU, HyperX and Attack Shark, on models with a known format. A wireless mouse that does not report its battery appears with a dash and the reason, never with an invented number
- Shows when it is charging, if the device says so, and tells you once at 15% and once when full

### Games

![Games panel](docs/imagens/en/simples-jogos.gif)

![Game controller test](docs/imagens/en/simples-controle.gif)

![Comparison of two measurements of a game](docs/imagens/en/jogos-comparar.gif)

- A panel just for games: tells you if the monitor is below the refresh rate it supports, turns on the Windows game tweaks and undoes them whenever you want
- Controller test: buttons, sticks and triggers live on the drawing, stick drift and vibration. 🧪 Controllers that do not follow the Xbox standard
- List of sessions, with duration, temperature and power
- 🧪 Frames per second (FPS), 1% lows and stutters
- 🧪 Numbers on top of the game, with 23 items to choose from, without injecting anything into it
- 🧪 Measuring a section and comparing before and after
- 🧪 Text handed to an overlay program you already use, for exclusive full screen

<details>
<summary>More game screens</summary>

| | |
| --- | --- |
| **Sessions**<br>![Sessions](docs/imagens/en/jogos.gif) | **Settings of the numbers on top of the game**<br>![Settings of the numbers on top of the game](docs/imagens/en/sobreposicao.gif) |

</details>

### History and problems

![History: summary of the period and recorded problems](docs/imagens/en/simples-historico.gif)

- Unexpected shutdowns, freezes and Windows errors
- What was happening on the PC before and after each problem, without claiming the cause
- Each time the PC was on and how it ended
- Updates, drivers and parts that changed
- Report for the period and day by day, to copy or save as a spreadsheet (CSV)
- A missing reading appears as missing, never as zero

<details>
<summary>More history screens</summary>

| | |
| --- | --- |
| **Before and after a problem**<br>![Before and after a problem](docs/imagens/en/saude.gif) | **Each time the PC was on**<br>![Each time the PC was on](docs/imagens/en/sessoes.gif) |
| **Report for the period**<br>![Report for the period](docs/imagens/en/relatorios.gif) | |

</details>

### Alerts and the icon next to the clock

![Choosing the alerts and the icon](docs/imagens/en/config-avisos.gif)

- Hot part, stopped fan, drive filling up, drive health getting worse, PC that shut down by itself, and recording stopped
- Temperatures in icons next to the clock
- Pause recording for 1 hour
- 🧪 Close Lastro completely with a right click on the icon. The fans go back to the board's control first, and everything returns when you open it or sign in to Windows
- 🧪 Alert for a new version of Lastro, with a one-click update
- 🧪 Switch the fan profile, or return the fans to automatic, from the icon

### Appearance and ease of use

![Home in the light theme](docs/imagens/en/simples-inicio-claro.gif)

![First-run setup](docs/imagens/en/simples-configuracao-inicial.gif)

- Simple mode, with twelve screens, and full mode, with everything in the menu
- Search at the top: type "noise" or "drive full" and get to the right screen
- Live background on the home screen, Tide or Aurora, in the color of the lights or of the temperature, with a switch to turn the motion off
- Text and charts that grow with the window
- Smooth, live charts, with a fixed color for each area, without hiding spikes or missing readings
- Light theme, dark theme or the same as Windows
- Celsius or Fahrenheit
- English or Portuguese, always in the language of Windows, or fixed if you choose
- A short first-run setup, which you can skip and repeat whenever you want

<details>
<summary>More appearance screens</summary>

| | |
| --- | --- |
| **Main settings**<br>![Main settings](docs/imagens/en/simples-configuracoes.gif) | **Full mode dashboard**<br>![Full mode dashboard](docs/imagens/en/painel.gif) |
| **Dashboard in the light theme**<br>![Dashboard in the light theme](docs/imagens/en/painel-claro.gif) | **Full mode settings**<br>![Full mode settings](docs/imagens/en/config-geral.gif) |

</details>

### Your data

![Retention and backups](docs/imagens/en/config-dados.gif)

- Everything stays on the PC: no account, no cloud and no uploads
- Space limit and retention period, with an estimate of how much it will take
- Automatic backup, checked before it replaces the old one

<details>
<summary>More data screens</summary>

| | |
| --- | --- |
| **What Lastro records**<br>![What Lastro records](docs/imagens/en/config-gravacao.gif) | **Energy price**<br>![Energy price](docs/imagens/en/config-energia.gif) |

</details>

### Automation

![About, with the compatibility report to copy](docs/imagens/en/config-sobre.gif)

- Terminal commands to see readings, switch profiles and control the window
- Queries in JSON or CSV, read-only
- 🧪 Compatibility report without personal data, to say how it went on your PC
- Local, read-only MCP server, so an AI assistant can query the data

## What is coming

**Nothing on this list is ready yet.** These are plans, without dates, and the order may change. You can follow and comment on [each request](https://github.com/murilaiooo/lastro/issues).

| Area | What is planned |
| --- | --- |
| **More motherboards** | Fans, voltages and lights on other models, one at a time and proven on each |
| **Voltage history** | Store and compare, as with temperatures |

What is marked with 🧪 also has to be finished, starting with day-to-day fan control.

## Limits

- The installer and the programs do not have a digital signature yet, which is why Windows shows the warning.
- Motherboard fan control was only proven on the MSI MAG B650 TOMAHAWK WIFI (MS-7D75). On other boards with a known chip it works with the check described above, and the name of each header is not known. Newer Gigabyte boards have a second controller that may undo the command; in that case, the fan stays with the board.
- Laptop fan control has not been proven on any real laptop. Each fan has to show that it obeys, and goes back to the laptop if it does not. Alienware and Dell G models only accept more speed than the laptop would use, never less.
- Fans start in Standard mode, which follows the temperature limit of the processor and the graphics card. **Back to automatic**, on the Fans screen, turns it off.
- Processor temperature and motherboard fans depend on the [PawnIO](https://pawnio.eu) driver. The installer offers to download it from the official address, and you can refuse. Without it, the rest works.
- If Windows freezes completely, the last speed stays until you restart.
- While another known fan program is open, Lastro does not control that program's fans.

Controlling fans can overheat the PC. Use it at your own risk.

## Code signing policy

Releases are not code signed yet. The project is preparing an application to the free signing program for open source of the [SignPath Foundation](https://signpath.org). Until it is approved, check the file with the published `.sha256`.

- Author, reviewer and approver: [murilaiooo](https://github.com/murilaiooo). Code from other people is reviewed before it goes in, and every release is approved by hand.
- Privacy: [privacy policy](docs/PRIVACY.md), with every case in which Lastro uses the internet.

## Contributing

You can test, report a problem, suggest an idea or send code, including with the help of an AI. Start with [CONTRIBUTING.md](CONTRIBUTING.md) (in Portuguese). It also has the fan safety rules, which apply to everyone.

## Building

You need 64-bit Windows 11 and the .NET 10 SDK. The sensor component uses NativeAOT and needs the Visual Studio C++ tools.

```powershell
dotnet build Lastro.sln
dotnet test
.\instalador\preparar.ps1 -Instalador
```

The last command builds the package in `.local/entrega-<version>` and the installer next to it.

## Inside the project

| Subject | Where |
| --- | --- |
| Processes and projects | [plan-v2/ARCHITECTURE.md](plan-v2/ARCHITECTURE.md) |
| Permissions and security | [plan-v2/SECURITY_MODEL.md](plan-v2/SECURITY_MODEL.md) |
| What each number means | [plan-v2/METRICS_CATALOG.md](plan-v2/METRICS_CATALOG.md) |
| Interface design | [docs/DESENHO-2.0.md](docs/DESENHO-2.0.md) |
| Decisions | [plan-v2/DECISION_LOG.md](plan-v2/DECISION_LOG.md) |

These documents are in Portuguese. Some of them mention older plans, drawings and reports that are not part of this repository.

## Credits

Lastro includes modules from [PawnIO](https://github.com/namazso/PawnIO.Modules) (LGPL 2.1) and [PresentMon](https://github.com/GameTechDev/PresentMon) (MIT). The full list is in [third_party/licencas/LEIA-ME.txt](third_party/licencas/LEIA-ME.txt).

## License

[Apache 2.0](LICENSE). You can use, copy, change and distribute it, as long as you keep the license and the credits in the [NOTICE](NOTICE) file. Third-party components follow their own licenses.
