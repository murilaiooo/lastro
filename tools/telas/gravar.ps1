# Abre o app com dados inventados e grava cada tela em uso. Mexe no ponteiro: só num Windows descartável, na bancada ou no GitHub.
param([Parameter(Mandatory)][ValidateSet('simples', 'completo-1', 'completo-2', 'completo-3', 'completo-4', 'completo-5', 'completo-6', 'notebook')][string]$Modo, [Parameter(Mandatory)][string]$Saida, [string]$So, [ValidateSet('pt', 'en')][string]$Idioma = 'pt')
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -and $env:USERNAME -ne 'WDAGUtilityAccount') { throw 'Só num Windows descartável: este roteiro mexe no ponteiro do mouse. No PC, use tools\bancada\telas.ps1.' }
if (-not $env:RUNNER_TEMP) { $env:RUNNER_TEMP = Join-Path ([IO.Path]::GetTempPath()) "telas-$Modo"; New-Item -ItemType Directory $env:RUNNER_TEMP | Out-Null }
$raiz = Split-Path (Split-Path $PSScriptRoot); $Saida = [IO.Path]::GetFullPath((Join-Path $raiz $Saida)); New-Item -ItemType Directory -Force $Saida | Out-Null
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "Resolução mantida: $_" }
# Máquina de servidor vem com as animações do Windows desligadas, e o app obedece
Add-Type -Namespace Ligar -Name Animacoes -MemberDefinition '[DllImport("user32")] public static extern bool SystemParametersInfo(uint what, uint n, IntPtr on, uint flags);'
[Ligar.Animacoes]::SystemParametersInfo(0x1043, 0, [IntPtr]1, 3) | Out-Null
$dados = Join-Path $env:RUNNER_TEMP 'vitrine'; $diario = Join-Path $env:RUNNER_TEMP 'vitrine.txt'
$env:LASTRO_TELA = Join-Path $env:RUNNER_TEMP 'tela.json'
$env:LASTRO_IDIOMA = $Idioma # os nomes inventados dos programas também mudam
('{"Theme":"escuro","Tariff":TARIFA,"Currency":"MOEDA","StartPeriod":"Últimas 24 horas","Language":"' + $Idioma + '"}').Replace('TARIFA', $(if ($Idioma -eq 'en') { '0.17' } else { '0.9' })).Replace('MOEDA', $(if ($Idioma -eq 'en') { 'US$' } else { 'R$' })) | Set-Content $env:LASTRO_TELA -Encoding utf8
if ($Modo -eq 'notebook') { $env:LASTRO_PECAS = 'notebook' }
$vitrine = (Get-ChildItem "$raiz\tools\Lastro.Vitrine\bin\Release" -Recurse -Filter Lastro.Vitrine.exe | Select-Object -First 1).FullName
$app = (Get-ChildItem "$raiz\src\Lastro.App\bin\Release" -Recurse -Filter Lastro.exe | Select-Object -First 1).FullName
$g = Start-Process $vitrine -ArgumentList (@($dados, '35') + $(if ($Modo -eq 'notebook') { '--notebook' })) -RedirectStandardOutput $diario -PassThru -WindowStyle Hidden
for ($i = 0; $i -lt 300 -and -not (Select-String -Path $diario -Pattern '^PRONTO' -Quiet -ErrorAction SilentlyContinue); $i++) { if ($g.HasExited) { Get-Content $diario; throw 'Os dados inventados não ficaram prontos.' }; Start-Sleep 2 }
Start-Sleep 20 # os gráficos ao vivo precisam de algumas leituras
$jeito = if ($Modo -like 'completo-*') { @('--completo', '--parte', $Modo.Split('-')[1]) } else { @('--simples') }
$a = Start-Process $app -ArgumentList (@('--dev', '--captura', "`"$Saida`"", '--escuro', '--roteiro') + $jeito + $(if ($So) { '--so', $So })) -PassThru
if (-not $a.WaitForExit(600000)) { $a.Kill(); Write-Host 'Demorou demais: parou no meio.' }
New-Item -ItemType File (Join-Path $dados 'parar') | Out-Null
Get-ChildItem $Saida -Directory | ForEach-Object { '{0}: {1} quadros, {2} ms' -f $_.Name, @(Get-ChildItem $_ -Filter *.png).Count, (Get-Content "$_\ms.txt" -ErrorAction SilentlyContinue) }
Write-Host 'Passos que não acharam o que clicar:'; Get-Content (Join-Path $Saida 'faltou.txt') -ErrorAction SilentlyContinue
if (-not (Get-ChildItem $Saida -Directory)) { exit 1 }
