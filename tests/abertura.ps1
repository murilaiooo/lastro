# Abre o Lastro direto em cada tela, com dados inventados e fora da vista, e confere que ele não fecha sozinho.
# É o caminho do ícone da bandeja, da barra de tarefas e dos avisos. Antes: dotnet build -c Release de src/Lastro.App e tools/Lastro.Vitrine.
param([string]$Saida = (Join-Path ([IO.Path]::GetTempPath()) "lastro-abertura-$PID"), [string[]]$Telas)
$ErrorActionPreference = 'Stop'; $raiz = Split-Path $PSScriptRoot
$app = Join-Path $raiz 'src\Lastro.App\bin\Release\net10.0-windows\Lastro.exe'; $vitrine = Join-Path $raiz 'tools\Lastro.Vitrine\bin\Release\net10.0-windows\Lastro.Vitrine.exe'
if (-not $Telas) {
    $fonte = (Get-Content -Raw -Encoding utf8 (Join-Path $raiz 'src\Lastro.App\MainWindow.cs')) -replace '(?s)private static readonly string\[\] Places.*$', ''
    $Telas = [regex]::Matches($fonte.Substring($fonte.IndexOf('] Sections =')), '\[("[^\]]+")\]') | ForEach-Object { [regex]::Matches($_.Groups[1].Value, '"([^"]+)"') } | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
}
if ($Telas.Count -eq 0) { throw 'Nenhuma tela encontrada' }
New-Item -ItemType Directory -Force $Saida | Out-Null; $dados = Join-Path $Saida 'dados'; $v = Start-Process $vitrine "`"$dados`" 8" -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $Saida 'v.txt'); $ruins = 0
try {
    for ($i = 0; $i -lt 60 -and -not (Select-String -Quiet PRONTO (Join-Path $Saida 'v.txt')); $i++) { Start-Sleep 1 }
    $env:LASTRO_TELA = Join-Path $Saida 'tela.json'
    # Oito por vez. Doze segundos de pé, com as primeiras respostas já na tela, é abertura boa
    $fila = [Collections.Queue]::new(); foreach ($modo in '--simples', '--completo') { foreach ($t in $Telas) { $fila.Enqueue(@($modo, $t)) } }
    $abertas = @(); while ($fila.Count -or $abertas.Count) {
        while ($fila.Count -and $abertas.Count -lt 8) {
            $modo, $t = $fila.Dequeue(); $d = Join-Path $Saida ($modo + '-' + [array]::IndexOf($Telas, $t)); New-Item -ItemType Directory -Force $d | Out-Null
            $p = Start-Process $app "--dev --captura `"$d`" $modo --so Nenhuma --tela `"$t`"" -PassThru -WindowStyle Hidden; $null = $p.Handle; $abertas += [pscustomobject]@{ P = $p; Nome = "$modo $t"; Pasta = $d; Ate = (Get-Date).AddSeconds(12) }
        }
        Start-Sleep -Milliseconds 300
        foreach ($x in @($abertas)) {
            if (-not $x.P.HasExited -and (Get-Date) -lt $x.Ate) { continue }
            if ($x.P.HasExited) { $fim = $x.P.ExitCode } else { $x.P.Kill(); $fim = 0 }
            $abertas = @($abertas | Where-Object { $_ -ne $x }); $erro = Join-Path $x.Pasta 'erros.txt'; if ((Test-Path $erro) -and (Get-Content -Raw $erro) -match 'MainWindow\.Capture') { Remove-Item $erro } # é o gravador de telas, e não a tela
            if ($fim -ne 0 -or (Test-Path $erro)) { $ruins++; "FALHOU $($x.Nome) ($fim)"; if (Test-Path $erro) { Get-Content $erro -TotalCount 3 } }
        }
    }
} finally { New-Item -ItemType File -Force (Join-Path $dados 'parar') | Out-Null; $env:LASTRO_TELA = $null }
"$($Telas.Count) telas em 2 modos, $ruins falhas"; exit [int]($ruins -gt 0)
