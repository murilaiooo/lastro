# Mede o serviço em modo de desenvolvimento, uma versão depois da outra, no mesmo banco de teste. Não toca no instalado.
param([Parameter(Mandatory)][string[]]$Exe, [Parameter(Mandatory)][string]$Pasta, [int]$Segundos = 35, [string]$App)
$ErrorActionPreference = 'Stop'
foreach ($e in $Exe) {
    $p = Start-Process $e -ArgumentList '--dev', "`"$Pasta`"", ($Segundos + 12) -PassThru -WindowStyle Hidden
    Start-Sleep 8
    $p.Refresh(); $c = $p.TotalProcessorTime.TotalMilliseconds; $w = [Diagnostics.Stopwatch]::StartNew(); $b = (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)").WriteTransferCount
    Start-Sleep $Segundos
    $p.Refresh(); $q = Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)"
    [pscustomobject]@{ Versao = ([Diagnostics.FileVersionInfo]::GetVersionInfo($e).ProductVersion -split '\+')[0]; 'CPU % de um núcleo' = [math]::Round(($p.TotalProcessorTime.TotalMilliseconds - $c) / $w.ElapsedMilliseconds * 100, 2)
        MB = "{0:0} / {1:0}" -f ($p.WorkingSet64 / 1MB), ($p.PrivateMemorySize64 / 1MB); 'Escrita KB por minuto' = [math]::Round(($q.WriteTransferCount - $b) / 1KB / $w.Elapsed.TotalMinutes) } | Format-List
    if ($App) { & $App --dev --consulta aplicativos | Select-Object -First 60; $App = $null }
    if (-not $p.WaitForExit(20000)) { Stop-Process -Id $p.Id; 'não saiu sozinho' }
}
