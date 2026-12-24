# Instala, confere, falha, desfaz e desinstala de verdade. SÓ em Windows descartável, como as máquinas do GitHub: mexe em serviço, tarefa e Arquivos de Programas.
#   .\tests\instalacao-limpa.ps1 -Exe <Instalar-Lastro-x.y.z.exe> -Descartavel
param([Parameter(Mandatory)][string]$Exe, [switch]$Descartavel, [switch]$Driver)
$ErrorActionPreference = 'Stop'
if (-not $Descartavel -or (Get-Service Lastro -ErrorAction SilentlyContinue)) { throw 'Este teste só roda num Windows descartável e sem o Lastro.' }
$falhas = 0; $registro = Join-Path ([IO.Path]::GetTempPath()) 'lastro-instalador.txt'
$programa = "$env:ProgramFiles\Lastro"; $sensores = "$env:ProgramFiles\Lastro Sensores"; $dados = "$env:ProgramData\Lastro"
$linha = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Lastro'
function Confere([bool]$Certo, [string]$O) { if (-not $Certo) { $script:falhas++ }; Write-Host $(if ($Certo) { "  OK    $O" } else { "  FALHA $O" }) }
function Roda([string]$Que, [string[]]$Mais) { $p = Start-Process -FilePath $Que -ArgumentList (@('--silencioso') + $Mais) -Wait -PassThru; Get-Content -LiteralPath $registro -Encoding UTF8 | ForEach-Object { Write-Host "        $_" }; $p.ExitCode }
function Limpo { -not (Get-Service Lastro -ErrorAction SilentlyContinue) -and -not (Get-ScheduledTask 'Lastro Sensores' -ErrorAction SilentlyContinue) -and -not (Test-Path $programa) -and -not (Test-Path $sensores) -and -not (Test-Path 'HKLM:\SOFTWARE\Lastro') -and -not (Test-Path $linha) -and -not @(Get-ChildItem $env:ProgramFiles -Directory -Filter 'Lastro.*' | Where-Object Name -notlike '*-pacote').Count }

Write-Host 'Primeira instalação que não dá certo'
# Uma pasta de sensores que pertence a outra conta é recusada antes de qualquer mudança
New-Item -ItemType Directory $dados | Out-Null; $a = Get-Acl $dados; $a.SetOwner([Security.Principal.WindowsIdentity]::GetCurrent().User); Set-Acl $dados $a
Confere ((Roda $Exe @()) -ne 0 -and -not (Get-Service Lastro -ErrorAction SilentlyContinue)) 'pasta de outra conta recusada'
Remove-Item $dados -Recurse -Force
# O gravador cai toda vez que abre: falha no fim, com tudo já copiado e registrado
$mata = Start-Job { while ($true) { Get-Process Lastro.Service -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 150 } }
Confere ((Roda $Exe @()) -ne 0) 'a falha no meio foi avisada'
Stop-Job $mata; Remove-Job $mata
Confere (Limpo) 'e o PC ficou como estava'
Confere (-not (Test-Path $dados)) 'sem pasta de histórico sobrando'

Write-Host 'Instalação limpa'
Confere ((Roda $Exe @('--ventoinhas'; if ($Driver) { '--driver' })) -eq 0) 'instalou'
Confere ((Get-Service Lastro).Status -eq 'Running') 'gravador aberto'
Confere ((Get-ScheduledTask 'Lastro Sensores').State -eq 'Running') 'componente de sensores aberto'
Confere ((Get-CimInstance Win32_Service -Filter "Name='Lastro'").StartName -eq 'NT AUTHORITY\LocalService') 'gravador em conta sem privilégio'
if ($Driver) { Confere (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO') 'driver PawnIO instalado' }
$velho = (Get-Item "$dados\lastro.db").Length; Start-Sleep 45
Confere ((Get-Item "$dados\lastro.db").Length + (Get-Item "$dados\lastro.db-wal" -ErrorAction SilentlyContinue).Length -gt 0) "histórico sendo gravado ($velho bytes no começo)"
Confere ((Get-ItemProperty $linha).UninstallString -like '*Lastro.Instalador.exe" --remover') 'linha em Aplicativos instalados'
$acl = (Get-Acl $programa).Access | Where-Object { $_.IdentityReference -like '*Users' -and $_.FileSystemRights -match 'Write|Modify|FullControl' }
Confere (-not $acl) 'conta comum não escreve na pasta dos programas'

Write-Host 'Por cima da mesma versão'
Confere ((Roda $Exe @('--ventoinhas')) -eq 0 -and (Get-Service Lastro).Status -eq 'Running') 'reparou e voltou a gravar'
Confere (@(Get-ChildItem "$dados\backup" -Recurse -Filter lastro.db).Count -ge 1) 'histórico copiado antes'

Write-Host 'Desinstalação'
$tirar = "$programa\instalador\Lastro.Instalador.exe"
Confere ((Roda $tirar @('--remover')) -eq 0) 'desinstalou'
Confere (Limpo) 'nada sobrou'
Confere (Test-Path "$dados\lastro.db") 'histórico mantido'
Confere ((Roda $Exe @()) -eq 0) 'instalou de novo, com o histórico antigo'
Confere ((Roda $tirar @('--remover', '--apagar-historico')) -eq 0 -and -not (Test-Path $dados)) 'desinstalou e apagou o histórico, a pedido'
Start-Sleep 8
Confere (-not @(Get-ChildItem $env:ProgramFiles -Directory -Filter 'Lastro*').Count) 'pasta de passagem apagada'

Write-Host 'Dono com conta comum, pelo mesmo aviso que a janela usa'
$senha = ConvertTo-SecureString ([guid]::NewGuid().ToString() + 'aA1!') -AsPlainText -Force
$sid = (New-LocalUser -Name 'comum' -Password $senha).SID.Value; Add-LocalGroupMember -SID 'S-1-5-32-545' -Member 'comum' -ErrorAction SilentlyContinue
Confere ((Roda $Exe @('--pelo-aviso', '--dono', $sid)) -eq 0) 'instalou'
$t = Get-ScheduledTask 'Lastro Sensores'
Confere ($t.State -eq 'Running' -and $t.Principal.UserId -in 'SYSTEM', 'S-1-5-18') 'componente de sensores aberto, sem depender da conta'
Confere ((Get-ItemProperty 'HKLM:\SOFTWARE\Lastro').Dono -eq $sid) 'o histórico é da conta comum'
Confere ((Roda $tirar @('--remover', '--apagar-historico', '--pelo-aviso')) -eq 0 -and (Limpo)) 'desinstalou'
Write-Host $(if ($falhas) { "$falhas falhas" } else { 'Sem falhas' })
exit $falhas
