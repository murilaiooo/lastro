# Instala o Lastro ou atualiza o que já existe, e guarda o anterior para voltar.ps1 repor.
#   .\instalar.ps1                 pergunta e instala
#   .\instalar.ps1 -Ventoinhas     sem perguntar, com o comando das ventoinhas liberado
#   .\instalar.ps1 -SoLeitura      sem perguntar, só lendo temperaturas e rotações
# O que muda no Windows, e nada além disso:
#   C:\Program Files\Lastro            programas
#   C:\Program Files\Lastro Sensores   o componente que roda como administrador
#   C:\ProgramData\Lastro-Sensores     diário e anotação do componente
#   Serviço "Lastro"                   conta LocalService, um privilégio, partida automática atrasada
#   Tarefa "Lastro Sensores"           abre o componente ao ligar o PC
#   HKLM\SOFTWARE\Lastro               dono, pastas e autorização das ventoinhas
#   HKLM\...\CurrentVersion\Run        ícone da bandeja ao entrar, só na primeira instalação
#   Menu Iniciar                       atalho Lastro
[CmdletBinding()]
param([switch]$Ventoinhas, [switch]$SoLeitura, [string]$Dono, [switch]$Elevado)
. (Join-Path $PSScriptRoot 'comum.ps1')
$manifesto = Join-Path $PSScriptRoot 'MANIFESTO.sha256'
if ($Ventoinhas -and $SoLeitura) { throw 'Escolha -Ventoinhas ou -SoLeitura.' }

if (-not $Elevado) {
    if (-not (Test-Path -LiteralPath $manifesto)) { throw 'Rode de dentro da pasta de entrega, feita por preparar.ps1.' }
    Assert-Pacote $PSScriptRoot $manifesto
    if ((Start-Elevado $PSCommandPath @($(if ($Ventoinhas) { '-Ventoinhas' }), $(if ($SoLeitura) { '-SoLeitura' }) | Where-Object { $_ })) -eq 0) {
        Start-Process explorer.exe "`"$Programa\Lastro.exe`"" # pelo Explorer: conta normal, e não fecha com este terminal. O Lastro abre o ícone da bandeja
    } else { Write-Warning 'A instalação não terminou. O que havia antes continua no lugar.' }
    return
}

$id = '{0:yyyyMMdd-HHmmss}' -f (Get-Date)
$preparo = Join-Path $Pai "Lastro.preparo-$id"
$guardado = Join-Path $Pai "Lastro.retorno-$id"
$parado = $false; $novo = $false; $codigo = 1
try {
    if (-not (Test-Administrador)) { throw 'Sem permissão de administrador.' }
    if (-not [Environment]::Is64BitProcess) { throw 'Use o PowerShell de 64 bits.' }
    $conta = [Security.Principal.SecurityIdentifier]::new($Dono).Translate([Security.Principal.NTAccount]).Value
    $servico = Get-CimInstance Win32_Service -Filter "Name='Lastro'"
    if ($servico -and $servico.PathName.Trim('"') -ine "$Programa\Lastro.Service.exe") { throw 'Já existe um serviço Lastro em outro lugar.' }
    $antes = Get-Versao "$Programa\Lastro.Service.exe"
    $agora = Get-Versao (Join-Path $PSScriptRoot 'app\Lastro.Service.exe')
    $dados = Get-Config 'Dados'
    if ($dados) {
        if (-not (Test-Path -LiteralPath (Join-Path $dados 'lastro.db') -PathType Leaf)) { throw "O histórico não está em $dados. Nada foi mudado, para não começar um histórico vazio." }
    } else { $dados = Join-Path $env:ProgramData 'Lastro' }
    foreach ($p in $dados, $DadosSensores, $Sensores) { Assert-Protegida $p }

    Write-Host ''
    Write-Host "  Lastro $agora, para a conta $conta"
    Write-Host $(if ($antes) { "  No lugar da $antes, que fica guardada. Histórico e ajustes continuam em $dados" } else { "  Primeira instalação. Histórico em $dados" })
    Write-Host ''
    if (-not (Test-Path -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO')) {
        Write-Host '  O driver PawnIO não está neste PC. Sem ele o Lastro funciona, mas não lê a temperatura do processador'
        Write-Host '  nem fala com as ventoinhas da placa-mãe. O Lastro não instala drivers: se quiser, pegue o oficial em'
        Write-Host '  https://pawnio.eu e depois rode esta instalação de novo.'
        Write-Host ''
    }
    if (-not ($Ventoinhas -or $SoLeitura)) {
        Write-Host '  1  Instalar, podendo comandar as ventoinhas. Nada muda até você ativar um perfil, e enquanto'
        Write-Host '     outro programa de ventoinhas estiver aberto o Lastro não toca nelas.'
        Write-Host '  2  Instalar só lendo temperaturas e rotações'
        Write-Host '  0  Cancelar'
        $r = Read-Host '  Escolha'
        if ($r -eq '1') { $Ventoinhas = $true } elseif ($r -ne '2') { throw 'Cancelado.' }
    }

    # Tudo o que pode falhar por cópia ou por arquivo trocado acontece antes de parar o que está rodando
    Write-Host '  Copiando e conferindo'
    New-Protegida $preparo
    foreach ($parte in 'app', 'sensores') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $parte) -Destination $preparo -Recurse }
    Assert-Pacote $preparo $manifesto
    New-Protegida $guardado
    Save-Estado $guardado

    Write-Host '  Parando o Lastro. As ventoinhas voltam para a placa'
    $parado = $true
    Stop-Tudo
    if ($antes -and (Test-Path -LiteralPath (Join-Path $dados 'lastro.db'))) {
        $copia = Join-Path $(if (Get-Config 'Backup') { Get-Config 'Backup' } else { "$dados\backup" }) "antes-da-$agora-$id"
        New-Item -ItemType Directory -Path $copia | Out-Null
        foreach ($nome in 'lastro.db', 'lastro.db-wal', 'chave.bin') {
            $de = Join-Path $dados $nome
            if (-not (Test-Path -LiteralPath $de)) { continue }
            Copy-Item -LiteralPath $de -Destination $copia
            if ((Get-FileHash -LiteralPath $de).Hash -ne (Get-FileHash -LiteralPath (Join-Path $copia $nome)).Hash) { throw "A cópia de $nome saiu diferente." }
        }
        Write-Host "  Histórico copiado e conferido em $copia"
    }

    $novo = $true
    if (Test-Path -LiteralPath $Programa) { Move-Pasta $Programa (Join-Path $guardado 'programa') }
    if (Test-Path -LiteralPath $Sensores) { Move-Pasta $Sensores (Join-Path $guardado 'sensores') }
    Move-Pasta (Join-Path $preparo 'app') $Programa
    # A pasta dos programas precisa ser lida por todos; a do componente, só por administradores
    New-Protegida $Programa "$SoAdministrador(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;SU)"
    Move-Pasta (Join-Path $preparo 'sensores') $Sensores
    New-Protegida $Sensores
    New-Protegida $DadosSensores

    if (-not $servico) { New-Service -Name Lastro -BinaryPathName "`"$Programa\Lastro.Service.exe`"" -DisplayName 'Lastro' -Description 'Grava energia, uso, rede, temperaturas e eventos deste PC. Só local.' -StartupType Automatic | Out-Null }
    Invoke-Sc config Lastro obj= 'NT AUTHORITY\LocalService' start= delayed-auto
    Invoke-Sc sidtype Lastro unrestricted
    Invoke-Sc privs Lastro SeChangeNotifyPrivilege
    Invoke-Sc failure Lastro reset= 86400 actions= restart/5000/restart/60000/restart/300000
    # Sistema e administradores: tudo. Dono: consultar e iniciar
    Invoke-Sc sdset Lastro "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPLOCRRC;;;$Dono)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)"
    if (-not $servico) {
        $sidServico = [Security.Principal.NTAccount]::new('NT SERVICE\Lastro').Translate([Security.Principal.SecurityIdentifier]).Value
        New-Protegida $dados "$SoAdministrador(A;OICI;0x1301bf;;;$sidServico)"
        Set-Config 'Backup' "$dados\backup"
        Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' Lastro "`"$Programa\Lastro.Agent.exe`""
    }
    Set-Config 'Dono' $Dono
    Set-Config 'Dados' $dados
    Set-Config 'Sensores' $DadosSensores
    Set-Config 'ControleVentoinhas' $(if ($Ventoinhas) { 1 } else { $null })
    Set-Config 'ControleAutorizado' $null # nome usado até a 1.5

    # Abre ao ligar o PC, antes de alguém entrar. O gatilho de minuto em minuto só age se o componente não estiver aberto:
    # é o que devolve as ventoinhas à placa se alguém finalizar a tarefa e levar o vigia junto
    $sempre = New-ScheduledTaskTrigger -Once -At (Get-Date).Date -RepetitionInterval (New-TimeSpan -Minutes 1)
    Register-ScheduledTask $Tarefa -Force -Description 'Lê temperaturas e comanda as ventoinhas para o Lastro.' `
        -Action (New-ScheduledTaskAction -Execute "$Sensores\Lastro.Sensores.exe" -WorkingDirectory $Sensores) `
        -Trigger @((New-ScheduledTaskTrigger -AtStartup), $sempre) `
        -Principal (New-ScheduledTaskPrincipal -UserId $conta -LogonType S4U -RunLevel Highest) `
        -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4 -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)) | Out-Null
    if (-not (Test-Path -LiteralPath $Atalho)) { $a = (New-Object -ComObject WScript.Shell).CreateShortcut($Atalho); $a.TargetPath = "$Programa\Lastro.exe"; $a.Save() }

    Write-Host '  Abrindo e conferindo'
    Start-Tudo
    $codigo = 0
    Write-Host ''
    Write-Host "  Pronto. O Lastro $agora está gravando." -ForegroundColor Green
    if ($antes) { Write-Host "  Para voltar à ${antes}: voltar.ps1, nesta mesma pasta." }

    # Cópias que instaladores antigos deixaram. A mais nova dessas e a de agora ficam
    $velhas = @(Get-ChildItem -LiteralPath $Pai -Directory | Where-Object { $_.Name -match '^Lastro\.(retorno|preparo)-\d{8}-\d{6}' -and $_.FullName -ne $guardado } | Sort-Object Name)
    $velhas = @($velhas | Where-Object Name -like 'Lastro.preparo-*') + @($velhas | Where-Object Name -like 'Lastro.retorno-*' | Select-Object -SkipLast 1)
    if ($velhas.Count -and [Environment]::UserInteractive) {
        $mb = [math]::Round(($velhas | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force } | Measure-Object Length -Sum).Sum / 1MB)
        Write-Host ''
        Write-Host "  Há $($velhas.Count) cópias de programas de versões anteriores, $mb MB. São só programas, sem histórico:"
        $velhas | ForEach-Object { Write-Host "    $($_.Name)" }
        if ((Read-Host '  Apagar essas cópias? (S/N)') -match '^[sS]$') { foreach ($v in $velhas) { Assert-Pasta $v.FullName; Remove-Item -LiteralPath $v.FullName -Recurse -Force } }
    }
}
catch {
    Write-Host "  Falhou: $_" -ForegroundColor Red
    if ($parado) {
        Write-Host '  Repondo o que havia antes'
        try {
            Stop-Tudo
            if ($novo) { Restore-Pastas $guardado (Join-Path $Pai "Lastro.interrompido-$id") }
            Restore-Estado $guardado
            if (Get-Service Lastro -ErrorAction SilentlyContinue) { Start-Tudo }
            Write-Host '  O que havia antes voltou a rodar.'
        } catch { Write-Host "  A volta também falhou: $_" -ForegroundColor Red; Write-Host "  A versão anterior está inteira em $guardado" }
    }
}
finally {
    if (Test-Path -LiteralPath $preparo) { Remove-Item -LiteralPath $preparo -Recurse -Force -ErrorAction SilentlyContinue }
    if (-not ($Ventoinhas -or $SoLeitura) -or $codigo) { Read-Host '  Enter para fechar' | Out-Null }
}
exit $codigo
