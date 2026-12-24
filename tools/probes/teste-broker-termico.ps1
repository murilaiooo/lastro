# Prova de integração local, exclusivamente com o broker recém-compilado em modo simulado.
param([Parameter(Mandatory)][string]$Broker)
$ErrorActionPreference = 'Stop'
$arquivo = Get-Item -LiteralPath $Broker
if ($arquivo.Name -ne 'Lastro.Sensores.exe') { throw 'Informe o executável do componente compilado nesta revisão.' }
Add-Type -Path (Join-Path $arquivo.DirectoryName 'Lastro.Core.dll')
Add-Type -Path (Join-Path $arquivo.DirectoryName 'Lastro.Contracts.dll')
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$teste = Start-Process -FilePath $arquivo.FullName -ArgumentList '--simulado','30' -WindowStyle Hidden -PassThru
try {
    $cliente = [Lastro.Contracts.BrokerClient]::new([Lastro.Contracts.BrokerClient]::Development, @($sid))
    try {
        $inventario = $null
        for ($i = 0; $i -lt 30; $i++) {
            try { $inventario = $cliente.Discover() } catch { if ($teste.HasExited -or $i -eq 29) { throw } }
            if ($inventario -and $inventario.Controls.Count) { break }
            Start-Sleep -Milliseconds 150
        }
        if ($teste.HasExited -or -not $cliente.Simulated) { throw 'O processo simulado iniciado pelo teste não está disponível.' }
        $fan = $inventario.Controls | Where-Object { -not $_.Critical -and $_.Rpm } | Select-Object -First 1
        $cpu = $inventario.Controls | Where-Object Critical | Select-Object -First 1
        if (-not $fan -or -not $cpu) { throw 'Inventário simulado incompleto.' }
        if ($cliente.Release($fan.Key)) { throw 'O broker confirmou a devolução de um canal que não possuía.' }
        if ($cliente.Set($cpu.Key, 5, 1000) -ne 'Rejected') { throw 'O broker aceitou uma saída abaixo do piso.' }
        if ($cliente.Set($fan.Key, 55, 2000) -ne 'Done') { throw 'O broker simulado não aceitou o comando válido.' }
        Start-Sleep -Milliseconds 1200
        $ativo = $cliente.Read(0).Item2 | Where-Object Key -eq $fan.Key
        if ($ativo.Owner -ne 'Lastro' -or $ativo.DutyPct -ne 55) { throw 'O comando não apareceu na leitura simulada.' }
        $cliente.Dispose()
        Start-Sleep -Milliseconds 3200
        $cliente = [Lastro.Contracts.BrokerClient]::new([Lastro.Contracts.BrokerClient]::Development, @($sid))
        $devolvido = $cliente.Read(0).Item2 | Where-Object Key -eq $fan.Key
        if ($devolvido.Owner -ne 'Firmware') { throw 'O canal ficou retido após o fim do empréstimo.' }
        'Broker simulado: limites, comando, propriedade e vencimento confirmados.'
    }
    finally { $cliente.Dispose() }
}
finally {
    if (-not $teste.WaitForExit(35000)) { throw 'O processo de teste excedeu o prazo de encerramento.' }
    if ($teste.ExitCode -ne 0) { throw "O processo de teste encerrou com código $($teste.ExitCode)." }
    $teste.Dispose()
}
