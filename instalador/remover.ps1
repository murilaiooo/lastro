# Remove o Lastro inteiro. As ventoinhas voltam para a placa. O histórico só sai se a pessoa pedir.
#   -Tela               quem chama é a janela do instalador: sem perguntas, mensagens para ela
#   -ApagarHistorico    só com -Tela: a pessoa marcou na janela que quer apagar também o histórico
[CmdletBinding()]
param([string]$Dono, [switch]$Elevado, [switch]$Tela, [switch]$ApagarHistorico)
. (Join-Path $PSScriptRoot 'comum.ps1')
if (-not $Elevado) { Start-Elevado $PSCommandPath @() | Out-Null; return }
$codigo = 1
try {
    if (-not (Test-Administrador)) { throw 'Sem permissão de administrador.' }
    $dados = Get-Config 'Dados'
    if (-not $Tela -and (Read-Host '  Digite REMOVER para tirar o Lastro deste PC') -cne 'REMOVER') { throw 'Cancelado.' }
    Passo 1 'Parando o Lastro. As ventoinhas voltam para a placa'
    Stop-Tudo
    Passo 2 'Tirando os programas, o serviço e a tarefa'
    Remove-Tudo
    # Versões anteriores que o instalador guardou: só programas
    foreach ($v in Get-ChildItem -LiteralPath $Pai -Directory | Where-Object Name -match '^Lastro\.(retorno|preparo|interrompido)-\d{8}-\d{6}(?!.*-pacote$)') { Assert-Pasta $v.FullName; Remove-Item -LiteralPath $v.FullName -Recurse -Force }
    if ($dados -and (Test-Path -LiteralPath (Join-Path $dados 'lastro.db'))) {
        if ($Tela) { $apagar = $ApagarHistorico } else { $apagar = (Read-Host "  Escreva APAGAR para apagar também o histórico em $dados. Enter mantém") -ceq 'APAGAR' }
        if ($apagar) { Passo 3 'Apagando o histórico'; Assert-Pasta $dados; Remove-Item -LiteralPath $dados -Recurse -Force } else { Aviso "O histórico continua em $dados" }
    }
    $codigo = 0
    Passo 4 'O Lastro saiu deste PC'
}
catch { Erro "$_" }
if (-not $Tela) { Read-Host '  Enter para fechar' | Out-Null }
exit $codigo
