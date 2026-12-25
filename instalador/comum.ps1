# Peças que instalar.ps1, voltar.ps1 e remover.ps1 dividem. Sozinho, este arquivo não faz nada.
# Aberto a partir do PowerShell 7, o 5.1 herda a lista de módulos do 7 e não carrega nem o Get-Acl
if ($PSVersionTable.PSVersion.Major -le 5) { $env:PSModulePath = [Environment]::GetEnvironmentVariable('PSModulePath', 'Machine') }
$ErrorActionPreference = 'Stop'
$Pai = [IO.Path]::GetFullPath($env:ProgramFiles)
$Programa = Join-Path $Pai 'Lastro'
$Sensores = Join-Path $Pai 'Lastro Sensores'
$DadosSensores = Join-Path $env:ProgramData 'Lastro-Sensores'
$Atalho = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Lastro.lnk'
$Chave = 'HKLM:\SOFTWARE\Lastro'
$Tarefa = 'Lastro Sensores'
$Entrada = 'Lastro Icone'
$SoAdministrador = 'O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)'
$Donos = 'S-1-5-32-544', 'S-1-5-18', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464' # administradores, sistema, TrustedInstaller

$Registrado = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Lastro' # o que aparece em Aplicativos instalados

# Com a janela do instalador na frente (-Tela), cada mensagem vai para ela numa linha: @passo|n|texto, @aviso|texto ou @erro|texto. Nada é perguntado aqui
if ($Tela) { [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) }
function Passo([int]$N, [string]$Texto) { if ($Tela) { [Console]::Out.WriteLine("@passo|$N|$Texto") } else { Write-Host "  $Texto" } }
function Aviso([string]$Texto) { if ($Tela) { [Console]::Out.WriteLine("@aviso|$Texto") } else { Write-Host "  $Texto" -ForegroundColor Yellow } }
function Erro([string]$Texto) { if ($Tela) { [Console]::Out.WriteLine("@erro|$Texto") } else { Write-Host "  $Texto" -ForegroundColor Red } }

function Get-Config([string]$Nome) { (Get-ItemProperty -LiteralPath $Chave -ErrorAction SilentlyContinue).$Nome }
function Set-Config([string]$Nome, $Valor) {
    if ($null -eq $Valor) { Remove-ItemProperty -LiteralPath $Chave -Name $Nome -ErrorAction SilentlyContinue; return }
    # -Force sobre uma chave que existe apagaria o resto da configuração
    if (-not (Test-Path -LiteralPath $Chave)) { New-Item -Path $Chave | Out-Null }
    if ($Valor -is [int]) { New-ItemProperty -LiteralPath $Chave -Name $Nome -Value $Valor -PropertyType DWord -Force | Out-Null }
    else { Set-ItemProperty -LiteralPath $Chave -Name $Nome -Value $Valor }
}
function Invoke-Sc { & "$env:SystemRoot\System32\sc.exe" @args | Out-Null; if ($LASTEXITCODE) { throw "sc.exe $($args[0]) falhou com código $LASTEXITCODE" } }
function Test-Administrador { [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) }
function Get-Versao([string]$Exe) { if (Test-Path -LiteralPath $Exe) { ([Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).ProductVersion -split '\+')[0] } }

function Assert-Pasta([string]$Pasta) {
    $i = Get-Item -LiteralPath $Pasta -Force
    if (-not $i.PSIsContainer -or ($i.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Pasta recusada, é um atalho: $Pasta" }
    if (Get-ChildItem -LiteralPath $Pasta -Recurse -Force -Attributes ReparsePoint | Select-Object -First 1) { throw "Há um atalho dentro de $Pasta" }
}
# Quem roda elevado não pode sair de uma pasta em que outra conta escreve
function Assert-Protegida([string]$Pasta) {
    if (-not (Test-Path -LiteralPath $Pasta)) { return }
    if ((Get-Item -LiteralPath $Pasta -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Pasta recusada, é um atalho: $Pasta" }
    $acl = Get-Acl -LiteralPath $Pasta
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $Donos) { throw "$Pasta pertence a outra conta. Instalação recusada." }
}
function New-Protegida([string]$Pasta, [string]$Sddl = $SoAdministrador) {
    if (-not (Test-Path -LiteralPath $Pasta)) { New-Item -ItemType Directory -Path $Pasta | Out-Null }
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetSecurityDescriptorSddlForm($Sddl)
    [IO.DirectoryInfo]::new($Pasta).SetAccessControl($acl)
}
# Todo arquivo do pacote está no manifesto, com a soma certa, e não há nenhum a mais
function Assert-Pacote([string]$Raiz, [string]$Manifesto) {
    Assert-Pasta $Raiz
    $base = [IO.Path]::GetFullPath($Raiz).TrimEnd('\') + '\'
    $vistos = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($linha in Get-Content -LiteralPath $Manifesto -Encoding UTF8) {
        if ($linha -notmatch '^([a-f0-9]{64})  ((?:app|sensores)/[^:]+)$') { throw 'Manifesto inválido.' }
        $soma = $Matches[1]
        $arquivo = [IO.Path]::GetFullPath((Join-Path $base $Matches[2].Replace('/', '\')))
        if (-not $arquivo.StartsWith($base, [StringComparison]::OrdinalIgnoreCase) -or -not $vistos.Add($arquivo)) { throw 'Caminho inválido no manifesto.' }
        if ((Get-FileHash -LiteralPath $arquivo -Algorithm SHA256).Hash -ine $soma) { throw "Arquivo diferente do original: $arquivo" }
    }
    foreach ($parte in 'app', 'sensores') {
        foreach ($f in Get-ChildItem -LiteralPath (Join-Path $Raiz $parte) -Recurse -Force -File) { if (-not $vistos.Contains($f.FullName)) { throw "Arquivo fora do manifesto: $($f.FullName)" } }
    }
    foreach ($f in 'app\Lastro.exe', 'app\Lastro.Service.exe', 'app\Lastro.Agent.exe', 'sensores\Lastro.Sensores.exe') { if (-not $vistos.Contains($base + $f)) { throw "Falta $f no pacote." } }
}

# O serviço sai primeiro: ao parar, ele devolve as ventoinhas à placa. A tarefa é desligada antes de parar, para não reabrir no meio
function Stop-Tudo {
    $s = Get-Service Lastro -ErrorAction SilentlyContinue
    if ($s -and $s.Status -ne 'Stopped') { Stop-Service Lastro; $s.WaitForStatus('Stopped', '00:00:45') }
    if (Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) {
        Disable-ScheduledTask $Tarefa | Out-Null
        Stop-ScheduledTask $Tarefa
    }
    $minhas = "$Programa\", "$Sensores\"
    foreach ($p in Get-Process Lastro, Lastro.Agent, Lastro.Overlay, Lastro.Sensores -ErrorAction SilentlyContinue) {
        $onde = $p.Path
        if ($onde -and ($minhas | Where-Object { $onde.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })) { Stop-Process -Id $p.Id -Force; $p.WaitForExit(5000) | Out-Null }
    }
}
# O que o Windows e o próprio Lastro anotaram desde que a instalação começou. Vai para "Copiar detalhes", porque a mensagem do
# Windows ("Falha ao iniciar o serviço") não diz a causa, e desfazer a instalação apaga o diário. Devolve a linha que mais explica
function Get-Motivo([datetime]$Desde, [string]$Dados) {
    $tudo = @()
    foreach ($canal in 'Application', 'System', 'Microsoft-Windows-CodeIntegrity/Operational') {
        try {
            $tudo += @(Get-WinEvent -FilterHashtable @{ LogName = $canal; StartTime = $Desde; Level = 1, 2, 3 } -ErrorAction Stop | Where-Object { $_.Message -match 'Lastro' } | Select-Object -First 4 |
                ForEach-Object { "$($_.ProviderName) $($_.Id)"; $_.Message -split '\r?\n' | Where-Object { $_.Trim() } | Select-Object -First 14 })
        } catch { } # sem eventos, ou canal que não existe neste Windows
    }
    try { $tudo += @(Get-Content -LiteralPath (Join-Path $Dados 'lastro.log') -Tail 15 -Encoding UTF8 -ErrorAction Stop) } catch { }
    # Só o que ajuda a consertar: sem o nome da pessoa e sem o do PC
    $tudo = @($tudo | ForEach-Object { $l = "$_".Trim() -replace '(?i)([a-z]:\\Users\\)[^\\]+', '$1...'; if ($env:COMPUTERNAME) { $l = $l.Replace($env:COMPUTERNAME, 'PC') }; if ($l.Length -gt 400) { $l.Substring(0, 400) } else { $l } })
    foreach ($l in $tudo) { if ($Tela) { [Console]::Out.WriteLine("@nota|$l") } else { Write-Host "    $l" } }
    foreach ($l in $tudo) { if ($l -match '^Exception Info: (?:[\w.]+\.)?(\w+: .+|\w+)$') { return $Matches[1] } }
}

# Quantas ventoinhas o Lastro consegue comandar agora. Nulo quando não dá para perguntar: só o dono do histórico tem resposta
function Get-Ventoinhas {
    $exe = "$Programa\Lastro.exe"
    if (-not (Test-Path -LiteralPath $exe)) { return $null }
    $linhas = @(& $exe --listar 2>$null | ForEach-Object { "$_" })
    if ($LASTEXITCODE) { return $null }
    @($linhas | Where-Object { $_ -match '^ventoinha\t' -and $_ -notmatch 'leitura$|Indispon' }).Count
}
# Numa atualização, as ventoinhas que respondiam antes têm de responder depois. Senão a versão anterior volta
function Assert-Ventoinhas($Antes) {
    if (-not $Antes) { return }
    for ($i = 0; $i -lt 45; $i++) { $agora = Get-Ventoinhas; if ($null -ne $agora -and $agora -ge $Antes) { return }; Start-Sleep 1 }
    throw "O Lastro comandava $Antes ventoinhas e agora achou $([int]$agora)."
}
# -SemSensores: na primeira instalação, um PC em que o componente não abre ainda ganha o resto do Lastro
function Start-Tudo([switch]$SemSensores) {
    if (Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) { Enable-ScheduledTask $Tarefa | Out-Null; Start-ScheduledTask $Tarefa }
    Start-Service Lastro
    (Get-Service Lastro).WaitForStatus('Running', '00:00:30')
    Start-Sleep -Seconds 8
    if ((Get-Service Lastro).Status -ne 'Running') { throw 'O gravador saiu logo depois de abrir.' }
    if ((Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) -and (Get-ScheduledTask $Tarefa).State -ne 'Running') {
        if (-not $SemSensores) { throw 'O componente de sensores saiu logo depois de abrir.' }
        Aviso 'O componente de sensores não abriu neste PC. O Lastro funciona, com menos temperaturas.'
    }
}

# A tarefa roda na conta do dono quando ela é de administrador. Conta comum não consegue abrir nada elevado: aí a tarefa roda como Sistema.
# O programa é o mesmo, sai da mesma pasta protegida e só conversa com o serviço do Lastro
function Test-DonoAdministrador([string]$Sid) {
    try {
        $grupo = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
        foreach ($m in @(([ADSI]"WinNT://./$grupo,group").Invoke('Members'))) {
            $b = $m.GetType().InvokeMember('objectSid', 'GetProperty', $null, $m, $null)
            if ([Security.Principal.SecurityIdentifier]::new([byte[]]$b, 0).Value -eq $Sid) { return $true }
        }
    } catch { }
    $false
}
function Register-Sensores([string]$Sid, [switch]$Sistema) {
    # Abre ao ligar o PC, antes de alguém entrar. O gatilho de minuto em minuto só age se o componente não estiver aberto:
    # é o que devolve as ventoinhas à placa se alguém finalizar a tarefa e levar o vigia junto
    $sempre = New-ScheduledTaskTrigger -Once -At (Get-Date).Date -RepetitionInterval (New-TimeSpan -Minutes 1)
    $quem = if (-not $Sistema -and (Test-DonoAdministrador $Sid)) { New-ScheduledTaskPrincipal -UserId $Sid -LogonType S4U -RunLevel Highest } else { New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest }
    Register-ScheduledTask $Tarefa -Force -Description 'Lê temperaturas e comanda as ventoinhas para o Lastro.' `
        -Action (New-ScheduledTaskAction -Execute "$Sensores\Lastro.Sensores.exe" -WorkingDirectory $Sensores) `
        -Trigger @((New-ScheduledTaskTrigger -AtStartup), $sempre) -Principal $quem `
        -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4 -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)) | Out-Null
    # O dono pode abrir a tarefa, e só isso: é assim que o componente volta na hora depois de "Fechar o Lastro por completo"
    try {
        $agenda = New-Object -ComObject Schedule.Service; $agenda.Connect()
        $agenda.GetFolder('\').GetTask($Tarefa).SetSecurityDescriptor("D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;$Sid)", 0)
    } catch { Aviso "Depois de fechado por completo, o componente de sensores pode levar um minuto para voltar: $_" }
    $quem.UserId
}

# O Windows segura a fila de inicialização por alguns segundos depois da entrada. Por tarefa, o ícone abre logo, sem elevação e na conta de quem entrou.
# A linha em Run continua: é por ela que a pessoa liga e desliga o Lastro em Aplicativos de inicialização, e o ícone obedece. Se a tarefa falhar, ela basta
function Register-Entrada {
    try {
        Register-ScheduledTask $Entrada -Force -Description 'Abre o ícone do Lastro logo que alguém entra no Windows.' `
            -Action (New-ScheduledTaskAction -Execute "$Programa\Lastro.Agent.exe" -Argument '--entrada' -WorkingDirectory $Programa) `
            -Trigger (New-ScheduledTaskTrigger -AtLogOn) -Principal (New-ScheduledTaskPrincipal -GroupId 'S-1-5-32-545' -RunLevel Limited) `
            -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances Parallel -Priority 4) | Out-Null
    } catch { Aviso "O ícone vai abrir um pouco depois da entrada no Windows: $_" }
}
function Unregister-Entrada { if (Get-ScheduledTask $Entrada -ErrorAction SilentlyContinue) { Unregister-ScheduledTask $Entrada -Confirm:$false } }

# Aplicativos instalados, do Windows: nome, versão e o botão de desinstalar
function Set-Registrado([string]$Versao) {
    $exe = "$Programa\instalador\Lastro.Instalador.exe"
    if (-not (Test-Path -LiteralPath $exe)) { return }
    if (-not (Test-Path -LiteralPath $Registrado)) { New-Item -Path $Registrado | Out-Null }
    $kb = [int]((Get-ChildItem -LiteralPath $Programa, $Sensores -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
    foreach ($par in @('DisplayName', 'Lastro'), @('DisplayVersion', $Versao), @('Publisher', 'Lastro (código aberto)'), @('DisplayIcon', "$Programa\Lastro.exe"), @('InstallLocation', $Programa), @('UninstallString', "`"$exe`" --remover"), @('URLInfoAbout', 'https://github.com/murilaiooo/lastro')) {
        Set-ItemProperty -LiteralPath $Registrado -Name $par[0] -Value $par[1]
    }
    foreach ($par in @('NoModify', 1), @('NoRepair', 1), @('EstimatedSize', $kb)) { New-ItemProperty -LiteralPath $Registrado -Name $par[0] -Value $par[1] -PropertyType DWord -Force | Out-Null }
}
# Tira tudo o que instalar.ps1 põe, menos o histórico
function Remove-Tudo {
    Stop-Tudo
    if (Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) { Unregister-ScheduledTask $Tarefa -Confirm:$false }
    Unregister-Entrada
    if (Get-Service Lastro -ErrorAction SilentlyContinue) { Invoke-Sc delete Lastro }
    Remove-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' Lastro -ErrorAction SilentlyContinue
    foreach ($p in $Programa, $Sensores, $DadosSensores) {
        if (-not (Test-Path -LiteralPath $p)) { continue }
        Assert-Pasta $p
        for ($i = 0; ; $i++) { try { Remove-Item -LiteralPath $p -Recurse -Force; break } catch { if ($i -ge 5) { throw }; Start-Sleep 1 } }
    }
    Remove-Item -LiteralPath $Atalho -ErrorAction SilentlyContinue
    foreach ($k in $Chave, $Registrado) { Remove-Item -LiteralPath $k -Recurse -ErrorAction SilentlyContinue }
}

# Driver de leitura, só quando a pessoa pede. Vem do endereço oficial dele, pelo winget do Windows, que confere a soma do arquivo.
# Procurado na pasta protegida do Windows, e não no atalho da conta, que qualquer programa da pessoa consegue trocar
function Install-PawnIO {
    $w = Get-ChildItem "$env:ProgramFiles\WindowsApps\Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe\winget.exe" -ErrorAction SilentlyContinue | Sort-Object { [version]($_.Directory.Name -split '_')[1] } | Select-Object -Last 1
    if (-not $w) { Aviso 'O winget do Windows não está neste PC, e o driver PawnIO ficou de fora. O Lastro funciona sem a temperatura do processador.'; return }
    & $w.FullName install --id namazso.PawnIO --exact --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity | Out-Null
    if (Test-Path -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO') { return }
    Aviso "O driver PawnIO não entrou (código $LASTEXITCODE). O Lastro funciona sem a temperatura do processador, e dá para tentar de novo abrindo o instalador."
}
function Move-Pasta([string]$De, [string]$Para) {
    foreach ($x in $De, $Para) { if (-not [IO.Path]::GetFullPath($x).StartsWith("$Pai\Lastro", [StringComparison]::OrdinalIgnoreCase)) { throw "Caminho inesperado: $x" } }
    for ($i = 0; ; $i++) { try { Move-Item -LiteralPath $De -Destination $Para; return } catch { if ($i -ge 5) { throw }; Start-Sleep 1 } } # antivírus ainda lendo
}

# O que voltar.ps1 precisa para repor tudo como estava
function Save-Estado([string]$Pasta) {
    $t = Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue
    [pscustomobject]@{
        Versao = Get-Versao "$Programa\Lastro.Service.exe"
        Tarefa = if ($t) { Export-ScheduledTask -TaskName $Tarefa } else { $null }
        TarefaLigada = [bool]($t -and $t.State -ne 'Disabled')
        Entrada = [bool](Get-ScheduledTask $Entrada -ErrorAction SilentlyContinue)
        Sensores = Get-Config 'Sensores'
        ControleVentoinhas = Get-Config 'ControleVentoinhas'
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Pasta 'estado.json') -Encoding UTF8
}
function Restore-Estado([string]$Pasta) {
    $e = Get-Content -LiteralPath (Join-Path $Pasta 'estado.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($e.Entrada) { Register-Entrada } else { Unregister-Entrada }
    Set-Config 'Sensores' $e.Sensores
    Set-Config 'ControleVentoinhas' $(if ($null -ne $e.ControleVentoinhas) { [int]$e.ControleVentoinhas })
    if ($e.Tarefa) {
        Register-ScheduledTask -TaskName $Tarefa -Xml $e.Tarefa -Force | Out-Null
        if (-not $e.TarefaLigada) { Disable-ScheduledTask $Tarefa | Out-Null }
    } elseif (Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) { Unregister-ScheduledTask $Tarefa -Confirm:$false }
}
# Troca as pastas pelas guardadas em $Guardado. O que estava no lugar vai para $Sobra
function Restore-Pastas([string]$Guardado, [string]$Sobra) {
    New-Protegida $Sobra
    foreach ($par in @($Programa, 'programa'), @($Sensores, 'sensores')) {
        $velho = Join-Path $Guardado $par[1]
        if (-not (Test-Path -LiteralPath $velho)) { continue }
        if (Test-Path -LiteralPath $par[0]) { Move-Pasta $par[0] (Join-Path $Sobra $par[1]) }
        Move-Pasta $velho $par[0]
    }
}

# Relança como administrador. Só a pessoa aceita o pedido do Windows
function Start-Elevado([string]$Script, [string[]]$Mais) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    (Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$Script`"", '-Elevado', '-Dono', $sid) + $Mais)).ExitCode
}
