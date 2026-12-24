# Mede a janela do Lastro contra o serviço instalado: abertura, processador e memória, aberta e minimizada. Só fecha o que abriu.
param([Parameter(Mandatory)][string[]]$Exe, [int]$Segundos = 12, [string]$Prefs)
$ErrorActionPreference = 'Stop'
if (Get-Process Lastro -ErrorAction SilentlyContinue) { throw 'Já há um Lastro aberto.' }
if ($Prefs) { $env:LASTRO_TELA = $Prefs }
foreach ($e in $Exe) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process $e -ArgumentList '--sem-bandeja' -PassThru
    while (-not $p.MainWindowHandle -and $t.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 20; $p.Refresh() }
    $abre = $t.ElapsedMilliseconds
    Start-Sleep 6
    $r = [ordered]@{ Versao = ($p.MainModule.FileVersionInfo.ProductVersion -split '\+')[0]; AbreMs = $abre }
    foreach ($modo in 'Aberta', 'Minimizada') {
        if ($modo -eq 'Minimizada') { Start-Process $e '--minimizar' -Wait; Start-Sleep 5 }
        $p.Refresh(); $c = $p.TotalProcessorTime.TotalMilliseconds; $w = [Diagnostics.Stopwatch]::StartNew()
        Start-Sleep $Segundos
        $p.Refresh()
        $r["$modo % de um núcleo"] = [math]::Round(($p.TotalProcessorTime.TotalMilliseconds - $c) / $w.ElapsedMilliseconds * 100, 2)
        $r["$modo MB"] = "{0:0} / {1:0}" -f ($p.WorkingSet64 / 1MB), ($p.PrivateMemorySize64 / 1MB)
    }
    Start-Process $e '--fechar-ui' -Wait
    if (-not $p.WaitForExit(5000)) { Stop-Process -Id $p.Id }
    [pscustomobject]$r | Format-List
}
