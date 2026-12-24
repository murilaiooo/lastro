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
$SoAdministrador = 'O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)'
$Donos = 'S-1-5-32-544', 'S-1-5-18', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464' # administradores, sistema, TrustedInstaller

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
function Start-Tudo {
    if (Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) { Enable-ScheduledTask $Tarefa | Out-Null; Start-ScheduledTask $Tarefa }
    Start-Service Lastro
    (Get-Service Lastro).WaitForStatus('Running', '00:00:30')
    Start-Sleep -Seconds 8
    if ((Get-Service Lastro).Status -ne 'Running') { throw 'O gravador saiu logo depois de abrir.' }
    if ((Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) -and (Get-ScheduledTask $Tarefa).State -ne 'Running') { throw 'O componente de sensores saiu logo depois de abrir.' }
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
        Sensores = Get-Config 'Sensores'
        ControleVentoinhas = Get-Config 'ControleVentoinhas'
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Pasta 'estado.json') -Encoding UTF8
}
function Restore-Estado([string]$Pasta) {
    $e = Get-Content -LiteralPath (Join-Path $Pasta 'estado.json') -Raw -Encoding UTF8 | ConvertFrom-Json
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
