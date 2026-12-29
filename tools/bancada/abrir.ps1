# Bancada: prova instalação, atualização, falha com volta e desinstalação num Windows 11 limpo, sem internet, que some ao fechar.
# Usa a Área Restrita do Windows, recurso do próprio sistema. Não prova ventoinhas, luzes nem sensores. Abre uma janela.
#   pwsh .\tools\bancada\abrir.ps1 -Atual <Instalar-Lastro-x.y.z.exe> -Saida <pasta nova> [-Publicadas <pasta com instaladores antigos>]
param([Parameter(Mandatory)][string]$Atual, [Parameter(Mandatory)][string]$Saida, [string]$Publicadas)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path (Split-Path $PSScriptRoot); $Saida = [IO.Path]::GetFullPath($Saida, $PWD.ProviderPath)
if (Test-Path $Saida) { throw 'A pasta de saída precisa ser nova.' }
if (-not (Get-Command wsb.exe -ErrorAction SilentlyContinue)) { throw 'Ligue a Área Restrita do Windows em Recursos do Windows.' }
if ((wsb.exe list | Out-String).Trim()) { throw 'Já há uma Área Restrita aberta. Feche antes.' }
$entra = "$Saida\entra"; $proj = "$entra\proj"
'velha', 'nova', 'atual', 'publicadas', 'proj\src\Lastro.Contracts', 'proj\tests' | ForEach-Object { New-Item -ItemType Directory "$entra\$_" -Force | Out-Null }; New-Item -ItemType Directory "$Saida\sai" | Out-Null
foreach ($x in @('9.0.0', 'velha'), @('9.0.1', 'nova')) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$raiz\instalador\preparar.ps1" -Entrega "$Saida\$($x[1])" -Instalador -Prova -Numero $x[0] | Select-Object -Last 1
    if ($LASTEXITCODE) { throw 'Não montou a versão de ensaio.' }
    Copy-Item "$Saida\$($x[1])-instalador\*.exe" "$entra\$($x[1])"
}
Copy-Item $Atual "$entra\atual"; if ($Publicadas) { Copy-Item "$Publicadas\Instalar-Lastro-*.exe" "$entra\publicadas" }
Copy-Item "$raiz\instalador" $proj -Recurse; Copy-Item "$raiz\tests\*.ps1" "$proj\tests"; Copy-Item "$raiz\src\Lastro.Contracts\AppUpdate.cs" "$proj\src\Lastro.Contracts"
Copy-Item $PSHOME "$entra\pwsh" -Recurse; Copy-Item "$PSScriptRoot\roda.ps1" $entra
$liga = 'VGpu', 'Networking', 'AudioInput', 'VideoInput', 'ClipboardRedirection', 'PrinterRedirection' | ForEach-Object { "<$_>Disable</$_>" }
@"
<Configuration>$($liga -join '')<MemoryInMB>8192</MemoryInMB><MappedFolders>
<MappedFolder><HostFolder>$entra</HostFolder><SandboxFolder>C:\entra</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
<MappedFolder><HostFolder>$Saida\sai</HostFolder><SandboxFolder>C:\sai</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders>
<LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\entra\roda.ps1</Command></LogonCommand></Configuration>
"@ | Set-Content "$Saida\bancada.wsb" -Encoding utf8
Start-Process "$Saida\bancada.wsb"
"Aberta. O resultado aparece em $Saida\sai\resumo.txt e termina com FIM."
