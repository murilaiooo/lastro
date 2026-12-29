# Grava as telas da página do projeto num Windows descartável deste PC, com dados inventados, e monta os GIFs. Abre uma janela.
#   pwsh .\tools\bancada\telas.ps1 -Saida <pasta nova> [-Modos simples,completo-1] [-So config-dados,config-sobre] [-Idioma en]
param([Parameter(Mandatory)][string]$Saida, [string[]]$Modos = @('simples', 'completo-1', 'completo-2', 'completo-3', 'completo-4', 'completo-5', 'completo-6', 'notebook'), [string[]]$So, [ValidateSet('pt', 'en')][string]$Idioma = 'pt')
$ErrorActionPreference = 'Stop'
$raiz = Split-Path (Split-Path $PSScriptRoot); $Saida = [IO.Path]::GetFullPath($Saida, $PWD.ProviderPath); $entra = "$Saida\entra"; $sai = "$Saida\sai"
if (Test-Path $Saida) { throw 'A pasta de saída precisa ser nova.' }
if ((wsb.exe list | Out-String).Trim()) { throw 'Já há uma Área Restrita aberta. Feche antes.' }
New-Item -ItemType Directory "$entra\proj\src\Lastro.App\bin", "$entra\proj\tools\Lastro.Vitrine\bin", "$entra\dotnet", $sai -Force | Out-Null
foreach ($p in 'src\Lastro.App', 'tools\Lastro.Vitrine') {
    & dotnet build "$raiz\$p" -c Release --nologo -v q | Out-Null; if ($LASTEXITCODE) { throw "Não compilou $p." }
    New-Item -ItemType Directory "$entra\proj\$p\bin\Release" | Out-Null; Copy-Item "$raiz\$p\bin\Release\net10.0-windows" "$entra\proj\$p\bin\Release" -Recurse -Exclude win-x64
}
Copy-Item "$raiz\tools\telas" "$entra\proj\tools" -Recurse
foreach ($d in 'host', 'shared') { Copy-Item "$env:ProgramFiles\dotnet\$d" "$entra\dotnet" -Recurse }; Copy-Item "$env:ProgramFiles\dotnet\dotnet.exe" "$entra\dotnet"
Copy-Item $PSHOME "$entra\pwsh" -Recurse
$quais = ($Modos | ForEach-Object { "'$_'" }) -join ','
@"
Copy-Item C:\entra C:\b -Recurse; `$env:DOTNET_ROOT = 'C:\b\dotnet'
foreach (`$m in $quais) {
    `$t = Get-Date; `$env:RUNNER_TEMP = `$null
    & C:\b\pwsh\pwsh.exe -NoProfile -ExecutionPolicy Bypass -File C:\b\proj\tools\telas\gravar.ps1 -Modo `$m -Idioma $Idioma -Saida ".local\`$m" $(if ($So) { "-So '$($So -join ',')'" }) *> "C:\sai\`$m.txt"
    Copy-Item "C:\b\proj\.local\`$m" "C:\sai\quadros-`$m" -Recurse
    "`$m em `$([int]((Get-Date) - `$t).TotalSeconds) s" | Add-Content C:\sai\resumo.txt -Encoding utf8
}
'FIM' | Add-Content C:\sai\resumo.txt -Encoding utf8
"@ | Set-Content "$entra\roda.ps1" -Encoding utf8BOM
$liga = 'Networking', 'AudioInput', 'VideoInput', 'ClipboardRedirection', 'PrinterRedirection' | ForEach-Object { "<$_>Disable</$_>" }
@"
<Configuration>$($liga -join '')<MemoryInMB>12288</MemoryInMB><MappedFolders>
<MappedFolder><HostFolder>$entra</HostFolder><SandboxFolder>C:\entra</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
<MappedFolder><HostFolder>$sai</HostFolder><SandboxFolder>C:\sai</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders>
<LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\entra\roda.ps1</Command></LogonCommand></Configuration>
"@ | Set-Content "$Saida\telas.wsb" -Encoding utf8
Start-Process "$Saida\telas.wsb"
"Aberta. Termina com FIM em $sai\resumo.txt. Depois: sh tools/telas/animar.sh $sai <pasta dos GIFs>"
