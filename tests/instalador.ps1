# Ensaia instalar.ps1 e voltar.ps1 numa pasta de mentira, sem administrador: serviço, tarefa, registro e permissões são imitados.
# As cópias, o manifesto, as trocas de pasta e a volta depois de falha são os de verdade.
#   .\tests\instalador.ps1 -Entrega <pasta de preparar.ps1> -Anterior <pasta com os programas de outra versão>
param([Parameter(Mandatory)][string]$Entrega, [Parameter(Mandatory)][string]$Anterior)
$ErrorActionPreference = 'Stop'
$raiz = Join-Path ([IO.Path]::GetTempPath()) "lastro-instalador-$PID"
$falhas = 0
function Confere([bool]$Certo, [string]$O) { if (-not $Certo) { $script:falhas++ }; Write-Host $(if ($Certo) { "  OK    $O" } else { "  FALHA $O" }) }

$imita = @'

function Estado { Get-Content -LiteralPath "$env:ENSAIO\estado.json" -Raw | ConvertFrom-Json }
function Grava($e) { $e | ConvertTo-Json | Set-Content -LiteralPath "$env:ENSAIO\estado.json" }
function Muda([string]$n, $v) { $e = Estado; $e.$n = $v; Grava $e }
function Get-Config([string]$Nome) { (Estado).Config.$Nome }
function Set-Config([string]$Nome, $Valor) { $e = Estado; if ($null -eq $Valor) { $e.Config.PSObject.Properties.Remove($Nome) } else { $e.Config | Add-Member $Nome $Valor -Force }; Grava $e }
function Test-Administrador { $true }
function Assert-Protegida { }
function Set-Registrado { }
function Test-DonoAdministrador { $true }
function Get-Ventoinhas { if ($env:ENSAIO_SEMVENTO -and (Get-Versao "$Programa\Lastro.Service.exe") -eq $env:ENSAIO_SEMVENTO) { 2 } else { 6 } }
function New-Protegida([string]$Pasta) { if (-not (Test-Path -LiteralPath $Pasta)) { New-Item -ItemType Directory -Path $Pasta | Out-Null } }
function Invoke-Sc { Add-Content "$env:ENSAIO\sc.txt" "$args" }
function Get-CimInstance { [pscustomobject]@{ PathName = "`"$Programa\Lastro.Service.exe`"" } }
function Get-Process { }
function Start-Sleep { }
function Read-Host { $env:ENSAIO_RESPOSTA }
function Get-Service { $s = [pscustomobject]@{ Status = (Estado).Servico }; $s | Add-Member ScriptMethod WaitForStatus { }; $s }
function Stop-Service { Muda 'Servico' 'Stopped' }
function Start-Service {
    if (-not (Test-Path "$Programa\Lastro.Service.exe") -or -not (Test-Path "$Sensores\Lastro.Sensores.exe")) { throw 'programas fora do lugar' }
    if ($env:ENSAIO_FALHA -and (Get-Versao "$Programa\Lastro.Service.exe") -eq $env:ENSAIO_FALHA) { return }
    Muda 'Servico' 'Running'
}
function Register-Entrada { Set-Content "$env:ENSAIO\entrada.txt" 'sim' }
function Unregister-Entrada { Remove-Item "$env:ENSAIO\entrada.txt" -ErrorAction SilentlyContinue }
function Get-ScheduledTask { if ($args[0] -eq $Entrada) { if (Test-Path "$env:ENSAIO\entrada.txt") { 'sim' }; return }; $e = Estado; if ($e.Tarefa) { [pscustomobject]@{ State = $e.TarefaEstado } } }
function Export-ScheduledTask { (Estado).Tarefa }
function Register-ScheduledTask { param([Parameter(Position = 0)]$TaskName, $Xml, $Action, $Trigger, $Principal, $Settings, $Description, [switch]$Force)
    Muda 'Tarefa' $(if ($Xml) { $Xml } else { "nova:$($Action.Execute):$(@($Trigger).Count)" }); Muda 'TarefaEstado' 'Ready' }
function Unregister-ScheduledTask { Muda 'Tarefa' $null }
function Disable-ScheduledTask { Muda 'TarefaEstado' 'Disabled' }
function Enable-ScheduledTask { Muda 'TarefaEstado' 'Ready' }
function Stop-ScheduledTask { }
function Start-ScheduledTask { Muda 'TarefaEstado' 'Running' }
'@

function Monta([string]$Nome) {
    $p = Join-Path $raiz $Nome
    New-Item -ItemType Directory -Path "$p\Programas\Lastro Sensores", "$p\Comum\Microsoft\Windows\Start Menu\Programs", "$p\Dados" | Out-Null
    Copy-Item -LiteralPath $Anterior -Destination "$p\Programas\Lastro" -Recurse
    Copy-Item -LiteralPath $Entrega -Destination "$p\Entrega" -Recurse
    foreach ($f in 'comum.ps1', 'instalar.ps1', 'voltar.ps1') { Copy-Item (Join-Path $PSScriptRoot "..\instalador\$f") "$p\Entrega" -Force }
    [IO.File]::AppendAllText("$p\Entrega\comum.ps1", $imita, [Text.UTF8Encoding]::new($true))
    'antigo' | Set-Content "$p\Programas\Lastro Sensores\Lastro.Sensores.exe"
    'atalho' | Set-Content "$p\Comum\Microsoft\Windows\Start Menu\Programs\Lastro.lnk"
    [IO.File]::WriteAllBytes("$p\Dados\lastro.db", [byte[]](1..200)); [IO.File]::WriteAllBytes("$p\Dados\chave.bin", [byte[]](1..32))
    foreach ($v in 'Lastro.retorno-20260101-000000-aa', 'Lastro.retorno-20260102-000000-bb', 'Lastro.preparo-20260103-000000-cc') { New-Item -ItemType Directory "$p\Programas\$v" | Out-Null; 'x' | Set-Content "$p\Programas\$v\a.txt" }
    [pscustomobject]@{ Servico = 'Running'; Tarefa = '<antiga/>'; TarefaEstado = 'Running'; Config = @{ Dados = "$p\Dados"; Backup = "$p\Dados\backup"; Dono = 'x'; Sensores = 'antes' } } | ConvertTo-Json | Set-Content "$p\estado.json"
    $p
}
function Roda([string]$P, [string]$Script, [string[]]$Mais, [string]$Falha = '', [string]$Resposta = 'N') {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $velho = $env:ProgramFiles, $env:ProgramData
    ($env:ProgramFiles, $env:ProgramData, $env:ENSAIO, $env:ENSAIO_FALHA, $env:ENSAIO_RESPOSTA) = ("$P\Programas", "$P\Comum", $P, $Falha, $Resposta)
    # ProgramFiles é refeita pelo Windows em cada processo novo: vai de novo por dentro
    $linha = "`$env:ProgramFiles='$P\Programas'; `$env:ProgramData='$P\Comum'; & '$P\Entrega\$Script' -Elevado -Dono $sid $Mais; exit `$LASTEXITCODE"
    try { & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $linha *> "$P\saida.txt"; $LASTEXITCODE } finally { ($env:ProgramFiles, $env:ProgramData) = $velho }
}
function Versao([string]$P) { ([Diagnostics.FileVersionInfo]::GetVersionInfo("$P\Programas\Lastro\Lastro.Service.exe").ProductVersion -split '\+')[0] }
function Le([string]$P) { Get-Content "$P\estado.json" -Raw | ConvertFrom-Json }

try {
    $nova = ([Diagnostics.FileVersionInfo]::GetVersionInfo("$Entrega\app\Lastro.Service.exe").ProductVersion -split '\+')[0]
    $antiga = ([Diagnostics.FileVersionInfo]::GetVersionInfo("$Anterior\Lastro.Service.exe").ProductVersion -split '\+')[0]

    Write-Host "Da $antiga para a $nova"
    $p = Monta 'subir'
    Confere ((Roda $p 'instalar.ps1' '-Ventoinhas' -Resposta 'S') -eq 0) 'instalou'
    $e = Le $p
    Confere ((Versao $p) -eq $nova) 'programas novos no lugar'
    Confere ($e.Servico -eq 'Running' -and $e.TarefaEstado -eq 'Running' -and $e.Tarefa -like 'nova:*Lastro.Sensores.exe:2') 'serviço e componente abertos'
    Confere ((Test-Path "$p\entrada.txt") -and (Get-Content "$p\sc.txt" -Raw) -match 'start= auto depend' -and (Get-Content "$p\sc.txt" -Raw) -notmatch 'delayed') 'serviço sem atraso e ícone na entrada'
    Confere ($e.Config.ControleVentoinhas -eq 1 -and $e.Config.Dados -eq "$p\Dados") 'autorização gravada e pasta de dados mantida'
    Confere (@(Get-ChildItem "$p\Dados\backup" -Recurse -File).Count -eq 2) 'histórico copiado'
    $n = @(Get-ChildItem "$p\Programas" -Directory).Name
    Confere ($n -contains 'Lastro.retorno-20260102-000000-bb' -and $n -notcontains 'Lastro.retorno-20260101-000000-aa' -and -not ($n -like 'Lastro.preparo*')) 'cópias antigas apagadas, a mais nova ficou'

    Write-Host "De volta à $antiga"
    Confere ((Roda $p 'voltar.ps1' '-SemPerguntar') -eq 0) 'voltou'
    $e = Le $p
    Confere ((Versao $p) -eq $antiga -and (Get-Content "$p\Programas\Lastro Sensores\Lastro.Sensores.exe") -eq 'antigo') 'programas e componente antigos no lugar'
    Confere ($e.Tarefa -eq '<antiga/>' -and $e.Servico -eq 'Running' -and $e.Config.Sensores -eq 'antes' -and $null -eq $e.Config.ControleVentoinhas) 'tarefa e autorização como eram'
    Confere (-not (Test-Path "$p\entrada.txt")) 'a tarefa do ícone saiu junto'
    Confere ((Roda $p 'voltar.ps1' '-SemPerguntar') -eq 0 -and (Versao $p) -eq $nova) "e de novo para a $nova"

    Write-Host 'Versão nova que não fica de pé'
    $p = Monta 'falha'
    'O gravador anotou isto antes de cair' | Set-Content "$p\Dados\lastro.log" -Encoding UTF8
    Confere ((Roda $p 'instalar.ps1' '-Ventoinhas' -Falha $nova) -ne 0) 'avisou que falhou'
    $e = Le $p
    Confere ((Versao $p) -eq $antiga -and $e.Servico -eq 'Running' -and $e.Tarefa -eq '<antiga/>' -and $null -eq $e.Config.ControleVentoinhas) 'repôs a antiga sozinho, rodando'

    Confere ((Get-Content "$p\saida.txt" -Raw) -match 'O gravador anotou isto antes de cair') 'os detalhes trazem o que o gravador anotou'

    Write-Host 'Versão nova que perde ventoinhas'
    $p = Monta 'vento'
    $env:ENSAIO_SEMVENTO = $nova
    Confere ((Roda $p 'instalar.ps1' '-Ventoinhas') -ne 0) 'avisou que falhou'
    $env:ENSAIO_SEMVENTO = $null
    Confere ((Versao $p) -eq $antiga -and (Le $p).Servico -eq 'Running' -and (Get-Content "$p\saida.txt" -Raw) -match 'comandava 6 ventoinhas') 'repôs a antiga e disse por quê'

    Write-Host 'Pacote adulterado'
    $p = Monta 'trocado'
    Add-Content "$p\Entrega\app\Lastro.dll" 'x'
    Confere ((Roda $p 'instalar.ps1' '-Ventoinhas') -ne 0) 'recusou'
    Confere ((Versao $p) -eq $antiga -and (Le $p).Servico -eq 'Running' -and -not (Test-Path "$p\Dados\backup")) 'não parou nem trocou nada'
}
finally { if ($falhas) { Write-Host "$falhas falhas. Pastas em $raiz" } else { Write-Host 'Sem falhas'; Remove-Item -LiteralPath $raiz -Recurse -Force -ErrorAction SilentlyContinue } }
exit $falhas
