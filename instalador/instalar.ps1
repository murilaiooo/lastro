# Instala o Lastro ou atualiza o que já existe, e guarda o anterior para voltar.ps1 repor.
#   .\instalar.ps1                 pergunta e instala
#   .\instalar.ps1 -Ventoinhas     sem perguntar, com o comando das ventoinhas liberado
#   .\instalar.ps1 -SoLeitura      sem perguntar, só lendo temperaturas e rotações
#   -PawnIO                        também instala o driver PawnIO, se ele não estiver no PC
#   -Tela                          quem chama é a janela do instalador: sem perguntas, mensagens para ela
# O que muda no Windows, e nada além disso:
#   C:\Program Files\Lastro            programas
#   C:\Program Files\Lastro Sensores   o componente que roda como administrador
#   C:\ProgramData\Lastro-Sensores     diário e anotação do componente
#   Serviço "Lastro"                   conta LocalService, um privilégio, partida automática, sem atraso
#   Tarefa "Lastro Sensores"           abre o componente ao ligar o PC
#   Tarefa "Lastro Icone"              abre o ícone logo na entrada, sem elevação
#   HKLM\SOFTWARE\Lastro               dono, pastas e autorização das ventoinhas
#   HKLM\...\CurrentVersion\Run        ícone da bandeja ao entrar, só na primeira instalação
#   HKLM\...\Uninstall\Lastro          a linha em Aplicativos instalados
#   Menu Iniciar                       atalho Lastro
[CmdletBinding()]
param([switch]$Ventoinhas, [switch]$SoLeitura, [switch]$PawnIO, [string]$Dono, [switch]$Elevado, [switch]$Tela)
. (Join-Path $PSScriptRoot 'comum.ps1')
$manifesto = Join-Path $PSScriptRoot 'MANIFESTO.sha256'
if ($Ventoinhas -and $SoLeitura) { throw 'Escolha -Ventoinhas ou -SoLeitura.' }

if (-not $Elevado) {
    if (-not (Test-Path -LiteralPath $manifesto)) { throw 'Rode de dentro da pasta de entrega, feita por preparar.ps1.' }
    Assert-Pacote $PSScriptRoot $manifesto
    if ((Start-Elevado $PSCommandPath @($(if ($Ventoinhas) { '-Ventoinhas' }), $(if ($SoLeitura) { '-SoLeitura' }), $(if ($PawnIO) { '-PawnIO' }) | Where-Object { $_ })) -eq 0) {
        Start-Process explorer.exe "`"$Programa\Lastro.exe`"" # pelo Explorer: conta normal, e não fecha com este terminal. O Lastro abre o ícone da bandeja
    } else { Write-Warning 'A instalação não terminou. O que havia antes continua no lugar.' }
    return
}

$id = '{0:yyyyMMdd-HHmmss}' -f (Get-Date)
$preparo = Join-Path $Pai "Lastro.preparo-$id"
$guardado = Join-Path $Pai "Lastro.retorno-$id"
$comeco = (Get-Date).AddSeconds(-2)
$parado = $false; $novo = $false; $primeira = $false; $criou = $false; $pawn = $false; $codigo = 1
try {
    if (-not (Test-Administrador)) { throw 'Sem permissão de administrador.' }
    if (-not [Environment]::Is64BitProcess) { throw 'Use o PowerShell de 64 bits.' }
    if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64' -or (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment').PROCESSOR_ARCHITECTURE -eq 'ARM64') { throw 'O Lastro ainda não funciona em PC com processador ARM.' }
    $sid = [Security.Principal.SecurityIdentifier]::new($Dono)
    $conta = try { $sid.Translate([Security.Principal.NTAccount]).Value } catch { $Dono }
    $servico = Get-CimInstance Win32_Service -Filter "Name='Lastro'"
    if ($servico -and $servico.PathName.Trim('"') -ine "$Programa\Lastro.Service.exe") { throw 'Já existe um serviço Lastro em outro lugar.' }
    $antes = Get-Versao "$Programa\Lastro.Service.exe"
    $primeira = -not $servico
    $agora = Get-Versao (Join-Path $PSScriptRoot 'app\Lastro.Service.exe')
    $dados = Get-Config 'Dados'
    if ($dados) {
        if (-not (Test-Path -LiteralPath (Join-Path $dados 'lastro.db') -PathType Leaf)) { throw "O histórico não está em $dados. Nada foi mudado, para não começar um histórico vazio." }
    } else { $dados = Join-Path $env:ProgramData 'Lastro' }
    foreach ($p in $dados, $DadosSensores, $Sensores) { Assert-Protegida $p }

    if (-not $Tela) {
    Write-Host ''
    Write-Host "  Lastro $agora, para a conta $conta"
    Write-Host $(if ($antes) { "  No lugar da $antes, que fica guardada. Histórico e ajustes continuam em $dados" } else { "  Primeira instalação. Histórico em $dados" })
    Write-Host ''
    if (-not $PawnIO -and -not (Test-Path -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO')) {
        Write-Host '  O driver PawnIO não está neste PC. Sem ele o Lastro funciona, mas não lê a temperatura do processador'
        Write-Host '  nem fala com as ventoinhas da placa-mãe. Para instalar o oficial junto, use -PawnIO.'
        Write-Host ''
    }
    }
    if ($Tela -and -not $Ventoinhas) { $SoLeitura = $true }
    if (-not ($Ventoinhas -or $SoLeitura)) {
        Write-Host '  1  Instalar, podendo comandar as ventoinhas. Nada muda até você ativar um perfil, e enquanto'
        Write-Host '     outro programa de ventoinhas estiver aberto o Lastro não toca nelas.'
        Write-Host '  2  Instalar só lendo temperaturas e rotações'
        Write-Host '  0  Cancelar'
        $r = Read-Host '  Escolha'
        if ($r -eq '1') { $Ventoinhas = $true } elseif ($r -ne '2') { throw 'Cancelado.' }
    }

    # Tudo o que pode falhar por cópia ou por arquivo trocado acontece antes de parar o que está rodando
    Passo 1 'Copiando e conferindo os arquivos'
    New-Protegida $preparo
    foreach ($parte in 'app', 'sensores') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $parte) -Destination $preparo -Recurse }
    Assert-Pacote $preparo $manifesto
    New-Protegida $guardado
    Save-Estado $guardado

    if (-not $primeira) { Passo 2 'Parando o Lastro. As ventoinhas voltam para a placa' }
    $comandava = if (-not $primeira -and $Ventoinhas) { Get-Ventoinhas }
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
        Passo 2 "Histórico copiado e conferido em $copia"
    }

    Passo 3 'Colocando os programas no lugar'
    $novo = $true
    if (Test-Path -LiteralPath $Programa) { Move-Pasta $Programa (Join-Path $guardado 'programa') }
    if (Test-Path -LiteralPath $Sensores) { Move-Pasta $Sensores (Join-Path $guardado 'sensores') }
    Move-Pasta (Join-Path $preparo 'app') $Programa
    # A pasta dos programas precisa ser lida por todos; a do componente, só por administradores
    New-Protegida $Programa "$SoAdministrador(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;SU)"
    Move-Pasta (Join-Path $preparo 'sensores') $Sensores
    New-Protegida $Sensores
    New-Protegida $DadosSensores

    Passo 4 'Criando o serviço que grava o histórico'
    if (-not $servico) { New-Service -Name Lastro -BinaryPathName "`"$Programa\Lastro.Service.exe`"" -DisplayName 'Lastro' -Description 'Grava energia, uso, rede, temperaturas e eventos deste PC. Só local.' -StartupType Automatic | Out-Null }
    Invoke-Sc config Lastro obj= 'NT AUTHORITY\LocalService' start= auto depend= EventLog # sem atraso: até o serviço abrir, quem cuida das ventoinhas é a placa
    Invoke-Sc sidtype Lastro unrestricted
    Invoke-Sc privs Lastro SeChangeNotifyPrivilege
    Invoke-Sc failure Lastro reset= 86400 actions= restart/5000/restart/60000/restart/300000
    # Sistema e administradores: tudo. Dono: consultar e iniciar
    Invoke-Sc sdset Lastro "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPLOCRRC;;;$Dono)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)"
    if (-not $servico) {
        $sidServico = [Security.Principal.NTAccount]::new('NT SERVICE\Lastro').Translate([Security.Principal.SecurityIdentifier]).Value
        $criou = -not (Test-Path -LiteralPath $dados)
        New-Protegida $dados "$SoAdministrador(A;OICI;0x1301bf;;;$sidServico)"
        Set-Config 'Backup' "$dados\backup"
        Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' Lastro "`"$Programa\Lastro.Agent.exe`""
    }
    Set-Config 'Dono' $Dono
    Set-Config 'Dados' $dados
    Set-Config 'Sensores' $DadosSensores
    Set-Config 'ControleVentoinhas' $(if ($Ventoinhas) { 1 } else { $null })
    Set-Config 'ControleAutorizado' $null # nome usado até a 1.5

    if ($PawnIO -and -not (Test-Path -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO')) { $pawn = $true; Passo 5 'Instalando o driver PawnIO, do endereço oficial dele'; Install-PawnIO }
    $quem = try { Register-Sensores $Dono } catch { Register-Sensores $Dono -Sistema }
    Register-Entrada
    if (-not (Test-Path -LiteralPath $Atalho)) { $a = (New-Object -ComObject WScript.Shell).CreateShortcut($Atalho); $a.TargetPath = "$Programa\Lastro.exe"; $a.Save() }

    # O Windows guarda os ícones antigos: pede para ler de novo
    try { Start-Process "$env:SystemRoot\System32\ie4uinit.exe" -ArgumentList '-show' -WindowStyle Hidden } catch { }

    Passo 6 'Abrindo o Lastro e conferindo'
    try { Start-Tudo } catch {
        # Há contas que o agendador não consegue usar sem a senha. Como Sistema, o componente não depende delas
        if ($quem -eq 'S-1-5-18' -or "$_" -notlike '*componente de sensores*') { throw }
        Stop-Tudo; Register-Sensores $Dono -Sistema | Out-Null; Start-Tudo -SemSensores:$primeira
    }
    Assert-Ventoinhas $comandava
    Set-Registrado $agora
    if ($primeira -and -not (Get-ChildItem -LiteralPath $guardado -Directory)) { Remove-Item -LiteralPath $guardado -Recurse -Force } # não havia versão anterior
    $codigo = 0
    Passo 7 "Pronto. O Lastro $agora está gravando"
    if ($antes -and -not $Tela) { Write-Host "  Para voltar à ${antes}: voltar.ps1, nesta mesma pasta." }

    # Cópias que instaladores antigos deixaram. A mais nova dessas e a de agora ficam
    $velhas = @(Get-ChildItem -LiteralPath $Pai -Directory | Where-Object { $_.Name -match '^Lastro\.(retorno|preparo)-\d{8}-\d{6}(?!.*-pacote$)' -and $_.FullName -ne $guardado } | Sort-Object Name)
    $velhas = @($velhas | Where-Object Name -like 'Lastro.preparo-*') + @($velhas | Where-Object Name -like 'Lastro.retorno-*' | Select-Object -SkipLast 1)
    if ($velhas.Count -and $Tela) { foreach ($v in $velhas) { try { Assert-Pasta $v.FullName; Remove-Item -LiteralPath $v.FullName -Recurse -Force } catch { } } }
    elseif ($velhas.Count -and [Environment]::UserInteractive) {
        $mb = [math]::Round(($velhas | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force } | Measure-Object Length -Sum).Sum / 1MB)
        Write-Host ''
        Write-Host "  Há $($velhas.Count) cópias de programas de versões anteriores, $mb MB. São só programas, sem histórico:"
        $velhas | ForEach-Object { Write-Host "    $($_.Name)" }
        if ((Read-Host '  Apagar essas cópias? (S/N)') -match '^[sS]$') { foreach ($v in $velhas) { Assert-Pasta $v.FullName; Remove-Item -LiteralPath $v.FullName -Recurse -Force } }
    }
}
catch {
    $falha = "$_"
    # Lido antes de desfazer, que apaga o diário. Só depois de mexer no serviço há o que ler
    $motivo = if ($novo) { try { Get-Motivo $comeco $dados } catch { } }
    if ($motivo) { Erro "Falhou: $falha O gravador fechou com: $motivo" } else { Erro "Falhou: $falha" }
    if ($parado -and $primeira) {
        # Não havia nada antes: o PC volta a ficar como estava
        Aviso 'Desfazendo a instalação'
        try {
            Remove-Tudo
            if ($criou -and (Test-Path -LiteralPath $dados)) { Assert-Pasta $dados; Remove-Item -LiteralPath $dados -Recurse -Force }
            if (Test-Path -LiteralPath $guardado) { Assert-Pasta $guardado; Remove-Item -LiteralPath $guardado -Recurse -Force }
            Aviso $(if ($pawn -and (Test-Path -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO')) { 'O Lastro saiu deste PC. O driver PawnIO, instalado agora, ficou: para tirar, use Aplicativos instalados, do Windows.' } else { 'Tudo foi desfeito. Este PC ficou como estava.' })
        } catch { Erro "Não deu para desfazer tudo: $_" }
    } elseif ($parado) {
        Aviso 'Repondo o que havia antes'
        try {
            Stop-Tudo
            if ($novo) { Restore-Pastas $guardado (Join-Path $Pai "Lastro.interrompido-$id") }
            Restore-Estado $guardado
            if (Get-Service Lastro -ErrorAction SilentlyContinue) { Start-Tudo }
            Aviso 'O que havia antes voltou a rodar.'
        } catch { Erro "A volta também falhou: $_"; Aviso "A versão anterior está inteira em $guardado" }
    }
}
finally {
    if (Test-Path -LiteralPath $preparo) { Remove-Item -LiteralPath $preparo -Recurse -Force -ErrorAction SilentlyContinue }
    if (-not $Tela -and (-not ($Ventoinhas -or $SoLeitura) -or $codigo)) { Read-Host '  Enter para fechar' | Out-Null }
}
exit $codigo
