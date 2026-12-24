# Confere uma versão como o Lastro das pessoas confere: aviso assinado por uma das chaves do programa, tamanho e conteúdo do instalador.
#   pwsh .\conferir-versao.ps1 -Pasta <com atualizacao.txt e o instalador> [-Versao x.y.z]
param([Parameter(Mandatory)][string]$Pasta, [string]$Versao)
$ErrorActionPreference = 'Stop'
$codigo = [IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot) 'src\Lastro.Contracts\AppUpdate.cs'))
$chaves = [regex]::Matches($codigo, '"(MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE[A-Za-z0-9+/=]+)"') | ForEach-Object { $_.Groups[1].Value }
if (@($chaves).Count -lt 1) { throw 'O programa não tem chave pública.' }
$aviso = Join-Path $Pasta 'atualizacao.txt'
if (-not (Test-Path -LiteralPath $aviso)) { throw 'Falta atualizacao.txt. Sem ele, esta versão não aparece no Lastro de ninguém. Publique com publicar.ps1.' }
$partes = [IO.File]::ReadAllText($aviso).Replace("`r`n", "`n") -split "`nassinatura: ", 2
$certo = $false
foreach ($c in $chaves) { $k = [Security.Cryptography.ECDsa]::Create(); $n = 0; $k.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($c), [ref]$n); if ($k.VerifyData([Text.Encoding]::UTF8.GetBytes($partes[0]), [Convert]::FromBase64String($partes[1].Trim()), [Security.Cryptography.HashAlgorithmName]::SHA256)) { $certo = $true } }
if (-not $certo) { throw 'A assinatura do aviso não confere.' }
$campo = @{}; foreach ($l in $partes[0] -split "`n") { if ($l -match '^(versao|tamanho|sha256): (.+)$') { $campo[$Matches[1]] = $Matches[2] } }
if ($Versao -and $campo.versao -ne $Versao) { throw "O aviso é da $($campo.versao), e a versão publicada é a $Versao." }
$exe = Get-Item -LiteralPath (Join-Path $Pasta "Instalar-Lastro-$($campo.versao).exe")
if ($exe.Length -ne [long]$campo.tamanho -or (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash -ne $campo.sha256) { throw 'O instalador não é o que foi assinado.' }
"A $($campo.versao) está certa e aparece no Lastro."
