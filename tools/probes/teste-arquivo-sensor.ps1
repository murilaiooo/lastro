# Testa apenas arquivos descartáveis e carrega as DLLs da compilação indicada.
param([Parameter(Mandatory)][string]$Sources, [Parameter(Mandatory)][string]$PastaDeTeste)
$ErrorActionPreference = 'Stop'
$assembly = Get-Item -LiteralPath $Sources
if ($assembly.Name -ne 'Lastro.Sources.dll') { throw 'Indique Lastro.Sources.dll da candidata.' }
Add-Type -Path (Join-Path $assembly.DirectoryName 'Lastro.Core.dll')
Add-Type -Path $assembly.FullName
$raiz = Join-Path (Get-Item -LiteralPath $PastaDeTeste).FullName ("sensor-fixture-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $raiz | Out-Null
$leitor = [Lastro.Sources.SensorFiles]::new($raiz)
$arquivo = Join-Path $raiz 'ram.sensor'
$recente = [Lastro.Core.Thermal.FileSensor]::new('curto', 'Validade curta', 'ram.sensor', 2)
$janela = [Lastro.Core.Thermal.FileSensor]::new('longo', 'Validade longa', 'ram.sensor', 60)
try {
    [IO.File]::WriteAllText($arquivo, "52.25`n")
    [IO.File]::SetLastWriteTimeUtc($arquivo, [DateTime]::UtcNow.AddSeconds(-15))
    if ($leitor.Read($janela, 1000).V -ne 52.25) { throw 'Arquivo válido não forneceu a leitura.' }
    if ($null -ne $leitor.Read($recente, 1000).V) { throw 'O cache ignorou a validade do outro sensor.' }
    [IO.File]::SetLastWriteTimeUtc($arquivo, [DateTime]::UtcNow.AddHours(1))
    if ($null -ne $leitor.Read($janela, 2000).V) { throw 'O arquivo com data futura forneceu um valor.' }
    [IO.File]::WriteAllText($arquivo, ('52' + (' ' * 300) + '7'))
    if ($null -ne $leitor.Read($janela, 3000).V) { throw 'O início truncado de uma linha longa virou valor.' }
    [IO.File]::WriteAllText($arquivo, '42.5')
    if ($leitor.Read($janela, 4000).V -ne 42.5) { throw 'A primeira linha válida até EOF não foi lida.' }
    'Arquivo de sensor: validades independentes, data futura e tamanho confirmados.'
}
finally {
    if (Test-Path -LiteralPath $arquivo -PathType Leaf) { Remove-Item -LiteralPath $arquivo }
    Remove-Item -LiteralPath $raiz
}
