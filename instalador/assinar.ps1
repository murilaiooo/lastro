# Assina uma versão pronta: confere o instalador e escreve atualizacao.txt, o aviso que o Lastro das pessoas lê.
#   pwsh .\assinar.ps1 -Exe <Instalar-Lastro-x.y.z.exe> -Novidades 'Frase curta', 'Outra' [-News 'Short line', 'Another'] [-Chave <arquivo>]
#   pwsh .\assinar.ps1 -CriarChaves -Chave <arquivo> -Reserva <arquivo>
# As chaves privadas ficam fora do repositório e do GitHub. Quem tem uma delas consegue mandar atualização para todo mundo.
[CmdletBinding()]
param([string]$Exe, [string[]]$Novidades = @(), [string[]]$News = @(), [string]$Chave = (Join-Path $env:USERPROFILE '.lastro-chaves\principal.chave'), [string]$Reserva, [switch]$CriarChaves, [switch]$Prova)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Use o PowerShell 7 (pwsh).' }
$raiz = Split-Path $PSScriptRoot
function Nova([string]$Onde, [switch]$Aberta) {
    $Onde = [IO.Path]::GetFullPath($Onde)
    if ($Onde.StartsWith("$raiz\", [StringComparison]::OrdinalIgnoreCase) -and -not $Prova) { throw 'Guarde a chave fora do projeto.' }
    if (Test-Path -LiteralPath $Onde) { throw "Já existe: $Onde" }
    $k = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
    $b = $k.ExportPkcs8PrivateKey()
    New-Item -ItemType Directory -Force (Split-Path $Onde) | Out-Null
    # A de uso só abre nesta conta deste PC. A reserva precisa abrir em outro PC, então depende de onde é guardada
    $texto = if ($Aberta) { 'aberta ' + [Convert]::ToBase64String($b) } else { 'conta ' + (ConvertTo-SecureString ([Convert]::ToBase64String($b)) -AsPlainText -Force | ConvertFrom-SecureString) }
    New-Item -ItemType File $Onde | Out-Null
    & icacls.exe $Onde /inheritance:r /grant:r "$([Security.Principal.WindowsIdentity]::GetCurrent().User.Value | ForEach-Object { "*$_" }):F" | Out-Null
    if ($LASTEXITCODE) { throw 'Não deu para fechar o arquivo da chave.' }
    [IO.File]::WriteAllText($Onde, $texto)
    [Convert]::ToBase64String($k.ExportSubjectPublicKeyInfo())
}
if ($CriarChaves) {
    if (-not $Reserva) { throw 'Diga onde guardar a -Reserva.' }
    "principal $(Nova $Chave)"; "reserva $(Nova $Reserva -Aberta)"
    return
}
$f = Get-Item -LiteralPath $Exe
if ($f.Name -notmatch '^Instalar-Lastro-(\d+\.\d+\.\d+)\.exe$') { throw 'O nome precisa ser Instalar-Lastro-x.y.z.exe.' }
$versao = $Matches[1]
if ($f.VersionInfo.ProductVersion -notmatch "^$([regex]::Escape($versao))(\+|$)") { throw "O arquivo diz ser a $($f.VersionInfo.ProductVersion)." }
if (-not $Prova) {
    # O pacote do ensaio aceita outra chave: nunca pode ser publicado
    $z = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($f.FullName)).GetManifestResourceStream('pacote.zip')
    $a = [IO.Compression.ZipArchive]::new($z)
    foreach ($e in $a.Entries | Where-Object Name -eq 'Lastro.Contracts.dll') {
        $m = [IO.MemoryStream]::new(); $s = $e.Open(); $s.CopyTo($m); $s.Dispose()
        if ([Text.Encoding]::Unicode.GetString($m.ToArray()).Contains('LASTRO_PROVA') -or [Text.Encoding]::Unicode.GetString($m.ToArray(), 1, $m.Length - 1).Contains('LASTRO_PROVA')) { throw 'Este é um pacote de ensaio. Não pode ser publicado.' }
    }
    $a.Dispose()
}
$partes = (Get-Content -LiteralPath $Chave -Raw).Trim().Split(' ', 2)
$texto = if ($partes[0] -eq 'aberta') { $partes[1] } else { ConvertFrom-SecureString ($partes[1] | ConvertTo-SecureString) -AsPlainText }
$k = [Security.Cryptography.ECDsa]::Create(); $lidos = 0
$k.ImportPkcs8PrivateKey([Convert]::FromBase64String($texto), [ref]$lidos)
$linhas = @('Lastro, versão nova', "versao: $versao", "tamanho: $($f.Length)", "sha256: $((Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant())") + @($Novidades | ForEach-Object { "novidade: $(($_ -replace '\s+', ' ').Trim().TrimEnd('.'))" }) + @($News | ForEach-Object { "news: $(($_ -replace '\s+', ' ').Trim().TrimEnd('.'))" })
$corpo = $linhas -join "`n"
$assinatura = [Convert]::ToBase64String($k.SignData([Text.Encoding]::UTF8.GetBytes($corpo), [Security.Cryptography.HashAlgorithmName]::SHA256))
$saida = Join-Path $f.DirectoryName 'atualizacao.txt'
[IO.File]::WriteAllText($saida, "$corpo`nassinatura: $assinatura`n", [Text.UTF8Encoding]::new($false))
"Assinado: $saida"
