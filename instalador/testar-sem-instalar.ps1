# Abre o Lastro em modo de teste. Não instala, não eleva e não muda nada no Windows.
# Os dados ficam em .local\dev. Para encerrar: .\testar-sem-instalar.ps1 -Parar
param([switch]$Parar)
$raiz = Split-Path $PSScriptRoot
$app = Join-Path $raiz '.local\app'
$dados = Join-Path $raiz '.local\dev'
function Rodando($nome) { Get-Process $nome -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($app + '\', 'OrdinalIgnoreCase') } }
if ($Parar) {
    if (Rodando 'Lastro.Service') { New-Item -ItemType File -Force (Join-Path $dados 'parar') | Out-Null }
    'Lastro', 'Lastro.Agent' | ForEach-Object { Rodando $_ | Stop-Process }
    'Lastro de teste encerrado. Os dados continuam em ' + $dados
    return
}
New-Item -ItemType Directory -Force $dados | Out-Null
if (-not (Rodando 'Lastro.Service')) { Start-Process "$app\Lastro.Service.exe" -ArgumentList '--dev', "`"$dados`"" -WindowStyle Hidden; Start-Sleep 3 }
if (-not (Rodando 'Lastro.Agent')) { Start-Process "$app\Lastro.Agent.exe" -ArgumentList '--dev' }
Start-Process "$app\Lastro.exe" -ArgumentList '--dev'
