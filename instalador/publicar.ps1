# Publica uma versão no GitHub do jeito que o Lastro reconhece: assina, confere, sobe como rascunho, confere de novo o que subiu e só então publica.
#   pwsh .\publicar.ps1 -Exe <Instalar-Lastro-x.y.z.exe> -Notas <arquivo.md> -Novidades 'Frase curta', 'Outra' -News 'Short line', 'Another' [-Commit <sha>]
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Notas, [Parameter(Mandatory)][string[]]$Novidades, [Parameter(Mandatory)][string[]]$News, [string]$Commit = 'lastro-2.0', [string]$Repo = 'murilaiooo/lastro')
$ErrorActionPreference = 'Stop'
$pasta = Split-Path ([IO.Path]::GetFullPath($Exe)); $nome = Split-Path $Exe -Leaf
if ($nome -notmatch '^Instalar-Lastro-(\d+\.\d+\.\d+)\.exe$') { throw 'O nome precisa ser Instalar-Lastro-x.y.z.exe.' }
$versao = $Matches[1]
function Gh { & gh.exe @args; if ($LASTEXITCODE) { throw "gh $($args[0..1] -join ' ') falhou." } }
& "$PSScriptRoot\assinar.ps1" -Exe $Exe -Novidades $Novidades -News $News
& "$PSScriptRoot\conferir-versao.ps1" -Pasta $pasta -Versao $versao
'{0}  {1}' -f (Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash.ToLowerInvariant(), $nome | Set-Content -LiteralPath "$Exe.sha256" -Encoding ascii
Gh release create "v$versao" $Exe "$Exe.sha256" "$pasta\atualizacao.txt" -R $Repo --draft --target $Commit --title "Lastro $versao" --notes-file $Notas
$volta = Join-Path ([IO.Path]::GetTempPath()) "lastro-publicado-$([guid]::NewGuid().ToString('N'))"
Gh release download "v$versao" -R $Repo -D $volta
& "$PSScriptRoot\conferir-versao.ps1" -Pasta $volta -Versao $versao
Gh release edit "v$versao" -R $Repo --draft=false --latest
Remove-Item -LiteralPath $volta -Recurse
"Publicada: https://github.com/$Repo/releases/tag/v$versao"
