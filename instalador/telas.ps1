# Atualiza só as telas, sem administrador: publica a janela em %USERPROFILE%\.lastro\telas\<versão>. Vale na próxima vez que o Lastro abrir.
# Gravador e componente de sensores não mudam por aqui: para eles, preparar.ps1 e o instalador, com a permissão do Windows.
#   .\telas.ps1 -Versao 2.1.1 [-Casa <pasta das telas>]
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Versao, [string]$Casa = (Join-Path $env:USERPROFILE '.lastro\telas'), [string]$Mais = '')
$ErrorActionPreference = 'Stop'
if ($Versao -notmatch '^\d+\.\d+\.\d+$') { throw 'Versão no formato 2.1.1.' }
$destino = Join-Path $Casa $Versao
if (Test-Path -LiteralPath $destino) { throw "Já existe: $destino" }
$obra = Join-Path $Casa ".obra-$PID"
try {
    $opcoes = @("-p:Version=$Versao") + @($Mais -split ' ' | Where-Object { $_ })
    & dotnet publish (Join-Path (Split-Path $PSScriptRoot) 'src\Lastro.App\Lastro.App.csproj') -c Release -v q --nologo --self-contained false -p:DebugSymbols=false -p:DebugType=none -o $obra @opcoes
    if ($LASTEXITCODE) { throw 'Falha ao publicar as telas.' }
    Get-ChildItem -LiteralPath $obra -Recurse -Filter *.pdb | Remove-Item
    $linhas = foreach ($f in Get-ChildItem -LiteralPath $obra -Recurse -File | Sort-Object FullName) {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $f.FullName.Substring($obra.Length + 1).Replace('\', '/')
    }
    [IO.File]::WriteAllLines((Join-Path $obra 'TELAS.sha256'), [string[]]$linhas)
    # A pasta só ganha o nome de versão depois de pronta
    Rename-Item -LiteralPath $obra -NewName $Versao
}
finally { if (Test-Path -LiteralPath $obra) { Remove-Item -LiteralPath $obra -Recurse } }
"Telas $Versao prontas em $destino. Valem na próxima vez que o Lastro abrir."
