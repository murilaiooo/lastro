# Roda dentro do Windows descartável, aberto por abrir.ps1. Nunca no PC.
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'Só dentro da Área Restrita do Windows.' }
$s = 'C:\sai'; Copy-Item C:\entra C:\b -Recurse; $p = 'C:\b\proj'; $rem = "$env:ProgramFiles\Lastro\instalador\Lastro.Instalador.exe"
$atual = @(Get-Item 'C:\b\atual\*.exe')[0].FullName
function Diz([string]$t) { "$(Get-Date -Format HH:mm:ss) $t" | Add-Content "$s\resumo.txt" -Encoding utf8 }
function Vai($nome, $prog, $arg) { $t = Get-Date; & $prog @arg *> "$s\$nome.txt"; Diz "$nome`: código $LASTEXITCODE em $([int]((Get-Date) - $t).TotalSeconds) s" }
function Abre($exe, $arg) { (Start-Process $exe -ArgumentList $arg -Wait -PassThru).ExitCode }
function Tira { if (Test-Path $rem) { Abre $rem '--silencioso', '--remover', '--apagar-historico' | Out-Null; Start-Sleep 10 } }
$base = '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File'
Diz "$((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version)"
Vai 'atualizacao' 'C:\b\pwsh\pwsh.exe' ($base + "$p\tests\atualizacao.ps1", '-Velha', @(Get-Item 'C:\b\velha\*.exe')[0].FullName, '-Nova', @(Get-Item 'C:\b\nova\*.exe')[0].FullName, '-Descartavel')
Tira
# O caminho de quem já usa: cada versão publicada recebe a atual por cima
foreach ($e in Get-Item 'C:\b\publicadas\*.exe' -ErrorAction SilentlyContinue) {
    $c = Abre $e.FullName '--silencioso', '--ventoinhas'; Start-Sleep 20
    $d = Abre $atual '--silencioso', '--ventoinhas'
    Diz "$($e.BaseName) código $c, a atual por cima código $d, serviço $((Get-Service Lastro).Status), $((Get-Item "$env:ProgramFiles\Lastro\Lastro.Service.exe").VersionInfo.ProductVersion)"
    Tira
}
Vai 'limpa' 'powershell.exe' ($base + "$p\tests\instalacao-limpa.ps1", '-Exe', $atual, '-Descartavel')
Diz 'FIM'
