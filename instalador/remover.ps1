# Remove o Lastro inteiro. As ventoinhas voltam para a placa. O histórico só sai se você escrever APAGAR.
[CmdletBinding()]
param([string]$Dono, [switch]$Elevado)
. (Join-Path $PSScriptRoot 'comum.ps1')
if (-not $Elevado) { Start-Elevado $PSCommandPath @() | Out-Null; return }
$codigo = 1
try {
    if (-not (Test-Administrador)) { throw 'Sem permissão de administrador.' }
    $dados = Get-Config 'Dados'
    if ((Read-Host '  Digite REMOVER para tirar o Lastro deste PC') -cne 'REMOVER') { throw 'Cancelado.' }
    Stop-Tudo
    if (Get-ScheduledTask $Tarefa -ErrorAction SilentlyContinue) { Unregister-ScheduledTask $Tarefa -Confirm:$false }
    if (Get-Service Lastro -ErrorAction SilentlyContinue) { Invoke-Sc delete Lastro }
    Remove-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' Lastro -ErrorAction SilentlyContinue
    foreach ($p in $Programa, $Sensores, $DadosSensores) { if (Test-Path -LiteralPath $p) { Assert-Pasta $p; Remove-Item -LiteralPath $p -Recurse -Force } }
    Remove-Item -LiteralPath $Atalho -ErrorAction SilentlyContinue
    if ($dados -and (Test-Path -LiteralPath (Join-Path $dados 'lastro.db')) -and (Read-Host "  Escreva APAGAR para apagar também o histórico em $dados. Enter mantém") -ceq 'APAGAR') {
        Assert-Pasta $dados; Remove-Item -LiteralPath $dados -Recurse -Force
    }
    Remove-Item -LiteralPath $Chave -Recurse -ErrorAction SilentlyContinue
    $codigo = 0
    Write-Host '  Removido.' -ForegroundColor Green
}
catch { Write-Host "  $_" -ForegroundColor Red }
Read-Host '  Enter para fechar' | Out-Null
exit $codigo
