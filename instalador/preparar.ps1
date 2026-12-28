# Compila em Release e monta a pasta de entrega, com o instalador dentro. Não instala nem abre nada.
#   .\preparar.ps1 [-Entrega <pasta dentro do projeto>] [-Instalador]
# -Numero e -Prova são do ensaio da atualização: outro número, e um pacote que aceita a chave e o endereço do ensaio. Nunca para publicar.
# O pacote leva o .NET junto: o PC de quem instala não precisa ter nada. -Instalador faz também o arquivo único com janela.
[CmdletBinding()]
param([string]$Entrega, [switch]$Instalador, [string]$Numero, [switch]$Prova)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot
$versao = ([xml](Get-Content -LiteralPath (Join-Path $raiz 'Directory.Build.props'))).Project.PropertyGroup.Version
if ($Numero) { $versao = $Numero }
$comuns = @("-p:Version=$versao") + $(if ($Prova) { '-p:Prova=sim' })
$destino = [IO.Path]::GetFullPath($(if ($Entrega) { $Entrega } else { Join-Path $raiz ".local\entrega-$versao" }))
# LASTRO_SAIDA: outra pasta que também vale, para montar no disco do PC quando o projeto está na rede
if (-not ($raiz, $env:LASTRO_SAIDA | Where-Object { $_ -and $destino.StartsWith("$($_.TrimEnd('\'))\", [StringComparison]::OrdinalIgnoreCase) })) { throw 'Escolha uma pasta de entrega dentro do projeto.' }
if (Test-Path -LiteralPath $destino) { throw "Já existe: $destino" }

function Publish([string]$Projeto, [string]$Parte, [string[]]$Mais) {
    & dotnet publish (Join-Path $raiz "src\$Projeto\$Projeto.csproj") -c Release -v q --nologo -p:DebugSymbols=false -p:DebugType=none -p:CopyOutputSymbolsToPublishDirectory=false -o (Join-Path $destino $Parte) @comuns @Mais
    if ($LASTEXITCODE) { throw "Falha ao publicar $Projeto." }
}
# O componente nativo procura o ligador do Visual C++ pelo vswhere
$env:Path += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
Publish 'Lastro.Thermal' 'sensores' @('-r', 'win-x64')
foreach ($p in 'Lastro.Service', 'Lastro.App', 'Lastro.Agent', 'Lastro.Overlay') { Publish $p 'app' @('-r', 'win-x64', '--self-contained', 'true', '-p:SatelliteResourceLanguages=pt-BR') }
# O desinstalador é a mesma janela, sem o pacote dentro
Publish 'Lastro.Instalador' 'app\instalador' @()
foreach ($f in 'comum.ps1', 'remover.ps1') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $f) -Destination (Join-Path $destino 'app\instalador') }
Get-ChildItem -LiteralPath $destino -Recurse -Filter *.pdb | Remove-Item
# Só este PC: x64
Get-ChildItem -LiteralPath (Join-Path $destino 'app\runtimes') -Directory -ErrorAction SilentlyContinue | Where-Object Name -notin 'win', 'win-x64' | Remove-Item -Recurse
$sobra = @(Get-ChildItem -LiteralPath (Join-Path $destino 'sensores') -File | Where-Object Name -ne 'Lastro.Sensores.exe')
if ($sobra) { throw "O componente deveria ser um arquivo só. Sobrou: $($sobra.Name -join ', ')" }

$linhas = foreach ($f in Get-ChildItem -LiteralPath $destino -Recurse -File | Sort-Object FullName) {
    '{0}  {1}' -f (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $f.FullName.Substring($destino.Length + 1).Replace('\', '/')
}
$linhas | Set-Content -LiteralPath (Join-Path $destino 'MANIFESTO.sha256') -Encoding UTF8
foreach ($f in 'comum.ps1', 'instalar.ps1', 'voltar.ps1', 'remover.ps1') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $f) -Destination $destino }
foreach ($par in @('Instalar', 'instalar.ps1'), @('Voltar para a anterior', 'voltar.ps1')) {
    "@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0$($par[1])`"`r`nif errorlevel 1 pause" | Set-Content -LiteralPath (Join-Path $destino "$($par[0]).cmd") -Encoding ascii
}
"Pronto: $destino, {0:N1} MB" -f ((Get-ChildItem -LiteralPath $destino -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)

if ($Instalador) {
    $pacote = "$destino.zip"; $saida = "$destino-instalador"
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::Open($pacote, 'Create')
    try {
        foreach ($f in Get-ChildItem -LiteralPath $destino -Recurse -File | Sort-Object FullName) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f.FullName, $f.FullName.Substring($destino.Length + 1).Replace('\', '/'), 'Optimal') | Out-Null
        }
    } finally { $z.Dispose() }
    & dotnet build (Join-Path $raiz 'src\Lastro.Instalador\Lastro.Instalador.csproj') -c Release -v q --nologo "-p:Pacote=$pacote" -p:DebugType=none @comuns -o "$saida-obra" --no-incremental
    if ($LASTEXITCODE) { throw 'Falha ao montar o instalador.' }
    New-Item -ItemType Directory -Path $saida | Out-Null
    $exe = Join-Path $saida "Instalar-Lastro-$versao.exe"
    Move-Item -LiteralPath "$saida-obra\Lastro.Instalador.exe" -Destination $exe
    '{0}  {1}' -f (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $exe -Leaf) | Set-Content -LiteralPath "$exe.sha256" -Encoding ascii
    Remove-Item -LiteralPath "$saida-obra" -Recurse; Remove-Item -LiteralPath $pacote
    "Instalador: $exe, {0:N1} MB" -f ((Get-Item -LiteralPath $exe).Length / 1MB)
}
