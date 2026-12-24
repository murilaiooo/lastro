# Repõe a versão que instalar.ps1 guardou: programas, componente de sensores, tarefa e autorização. O histórico fica como está.
#   .\voltar.ps1                       a guardada mais nova
#   .\voltar.ps1 -Guardado <pasta>     uma pasta Lastro.retorno-... de C:\Program Files
[CmdletBinding()]
param([string]$Guardado, [string]$Dono, [switch]$Elevado, [switch]$SemPerguntar)
. (Join-Path $PSScriptRoot 'comum.ps1')
if (-not $Elevado) {
    $codigo = Start-Elevado $PSCommandPath @($(if ($Guardado) { '-Guardado', "`"$Guardado`"" }), $(if ($SemPerguntar) { '-SemPerguntar' }) | Where-Object { $_ })
    if ($codigo -eq 0) { Start-Process explorer.exe "`"$Programa\Lastro.exe`"" } else { Write-Warning 'A volta não terminou.' }
    return
}
$codigo = 1
try {
    if (-not (Test-Administrador)) { throw 'Sem permissão de administrador.' }
    $pasta = if ($Guardado) { Join-Path $Pai (Split-Path $Guardado -Leaf) } else {
        Get-ChildItem -LiteralPath $Pai -Directory -Filter 'Lastro.retorno-*' | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'estado.json') } | Sort-Object Name | Select-Object -Last 1 -ExpandProperty FullName
    }
    if (-not $pasta -or -not (Test-Path -LiteralPath (Join-Path $pasta 'programa\Lastro.Service.exe'))) { throw 'Não há versão guardada para repor.' }
    Assert-Pasta $pasta; Assert-Protegida $pasta
    $de = Get-Versao "$Programa\Lastro.Service.exe"; $para = Get-Versao (Join-Path $pasta 'programa\Lastro.Service.exe')
    Write-Host ''
    Write-Host "  Do Lastro $de para o $para. O histórico e os ajustes continuam."
    if (-not $SemPerguntar -and (Read-Host '  Digite VOLTAR') -cne 'VOLTAR') { throw 'Cancelado.' }
    $sobra = Join-Path $Pai ('Lastro.retorno-{0:yyyyMMdd-HHmmss}' -f (Get-Date))
    New-Protegida $sobra
    Save-Estado $sobra
    try {
        Stop-Tudo
        Restore-Pastas $pasta $sobra
        Restore-Estado $pasta
        Start-Tudo
    } catch {
        $falha = $_
        Write-Host "  Falhou: $falha. Repondo a $de" -ForegroundColor Red
        Stop-Tudo; Restore-Pastas $sobra $pasta; Restore-Estado $sobra; Start-Tudo
        throw $falha
    }
    Remove-Item -LiteralPath $pasta -Recurse -Force # vazia: o que tinha voltou para o lugar
    $codigo = 0
    Write-Host "  Pronto. O Lastro $para está gravando. A $de ficou guardada em $sobra" -ForegroundColor Green
}
catch { Write-Host "  $_" -ForegroundColor Red }
if (-not $SemPerguntar -or $codigo) { Read-Host '  Enter para fechar' | Out-Null }
exit $codigo
