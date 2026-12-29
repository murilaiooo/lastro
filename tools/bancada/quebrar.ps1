# Instala o Lastro num Windows descartável e tenta quebrá-lo: todos os botões, arquivos estragados, serviço derrubado, cliques sem parar. Abre uma janela.
#   pwsh .\tools\bancada\quebrar.ps1 -Instalador <Instalar-Lastro-x.y.z.exe> -Saida <pasta nova> [-Partes medir,telas,botoes,estragos,quedas,macaco,folga]
param([Parameter(Mandatory)][string]$Instalador, [Parameter(Mandatory)][string]$Saida, [string]$Partes = 'medir,botoes,amostra,estragos,quedas,macaco,folga', [switch]$Internet)
$ErrorActionPreference = 'Stop'
$Saida = [IO.Path]::GetFullPath($Saida, $PWD.ProviderPath); $entra = "$Saida\entra"; $sai = "$Saida\sai"
if (Test-Path $Saida) { throw 'A pasta de saída precisa ser nova.' }
if ((wsb.exe list | Out-String).Trim()) { throw 'Já há uma Área Restrita aberta. Feche antes.' }
New-Item -ItemType Directory $entra, $sai -Force | Out-Null; Copy-Item $Instalador "$entra\instalar.exe"
if ('amostra' -in $Partes.Split(',')) { dotnet publish "$PSScriptRoot\..\Lastro.Vitrine\Lastro.Vitrine.csproj" -c Release -r win-x64 --self-contained true -v q --nologo -o "$entra\vitrine" | Out-Null; if ($LASTEXITCODE) { throw 'Não montou o gravador de mentira.' } }
$Partes | Set-Content "$entra\partes.txt" -Encoding ascii
@'
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'Só dentro da Área Restrita do Windows.' }
$ErrorActionPreference = 'Continue'; $partes = (Get-Content C:\entra\partes.txt).Split(','); $x = "$env:ProgramFiles\Lastro\Lastro.exe"; $perfil = "$env:LOCALAPPDATA\Lastro"; $relogio = [Diagnostics.Stopwatch]::StartNew()
function Diz($t) { "$([int]$relogio.Elapsed.TotalSeconds) s | $t" | Add-Content C:\sai\resumo.txt -Encoding utf8 }
function Fecha { Get-Process Lastro -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 700 }
function Robo($parte, $pasta, $segundos, $mais) {
    Fecha; New-Item -ItemType Directory $pasta -Force | Out-Null; $env:LASTRO_QUEBRAR = "$pasta|$parte"; $p = if ($mais) { Start-Process $x $mais -PassThru } else { Start-Process $x -PassThru }; $env:LASTRO_QUEBRAR = $null
    $meus = @('Lastro', 'Lastro.Agent', 'Lastro.Service', 'Lastro.Sensores', 'Lastro.Overlay', 'powershell', 'explorer', 'conhost', 'wsmprovhost'); $fim = (Get-Date).AddSeconds($segundos)
    while (-not $p.HasExited -and (Get-Date) -lt $fim) { Start-Sleep 2; Get-Process SystemSettings, msedge, control, mmc, taskmgr, notepad, WinStore.App, ApplicationFrameHost, msinfo32, perfmon -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue }
    if (-not $p.HasExited) { $p | Stop-Process -Force; return "não terminou em $segundos s" }
    $f = "$pasta\$parte-fim.txt"; "código $($p.ExitCode), $(if (Test-Path $f) { Get-Content $f -Encoding utf8 } else { 'fechou sozinho, sem terminar' })"
}
$i = Start-Process C:\entra\instalar.exe '--silencioso' -Wait -PassThru; Diz "instalador: código $($i.ExitCode)"; Start-Sleep 15
Get-Service Lastro | ForEach-Object { Diz "serviço $($_.Status)" }; Diz "processos: $((Get-Process Lastro* | ForEach-Object Name) -join ', ')"

if ('medir' -in $partes) {
    # Abrir com o arquivo já na memória do Windows: a primeira vez não conta
    $vezes = foreach ($n in 0..5) { Fecha; $t = [Diagnostics.Stopwatch]::StartNew(); $p = Start-Process $x -PassThru; while ($p.MainWindowHandle -eq 0 -and $t.ElapsedMilliseconds -lt 30000) { Start-Sleep -Milliseconds 10; $p.Refresh() }; $p.WaitForInputIdle(20000) | Out-Null; if ($n) { $t.ElapsedMilliseconds }; Start-Sleep 3 }
    Diz "abrir a janela, ms: $($vezes -join ' ')"; $n = [Environment]::ProcessorCount
    foreach ($modo in 'janela aberta', 'janela fechada') {
        if ($modo -eq 'janela fechada') { Fecha }; Start-Sleep 20; $a = @{}; Get-Process Lastro* | ForEach-Object { $a[$_.Id] = $_.TotalProcessorTime.TotalMilliseconds }; Start-Sleep 60
        Get-Process Lastro* | ForEach-Object { Diz ("$modo | {0}: {1:0} MB privados, {2:0} MB em uso, {3:0.00} % de um núcleo" -f $_.Name, ($_.PrivateMemorySize64 / 1MB), ($_.WorkingSet64 / 1MB), (($_.TotalProcessorTime.TotalMilliseconds - $a[$_.Id]) / 600)) }
    }
}
if ('botoes' -in $partes) { Diz "todos os botões: $(Robo 'botoes' C:\sai\botoes 1500)" }
if ('amostra' -in $partes) {
    # O Windows descartável não tem ventoinha, luz nem placa: um gravador de mentira traz um PC cheio de peças e programas
    Copy-Item C:\entra\vitrine C:\vitrine -Recurse; New-Item -ItemType Directory C:\amostra\dados -Force | Out-Null
    foreach ($pc in 'desktop', 'notebook') {
        $v = Start-Process C:\vitrine\Lastro.Vitrine.exe 'C:\amostra\dados', '8' -RedirectStandardOutput C:\amostra\v.txt -PassThru -WindowStyle Hidden; for ($k = 0; $k -lt 90; $k++) { if ((Get-Content C:\amostra\v.txt -ErrorAction SilentlyContinue) -match 'PRONTO') { break }; Start-Sleep 1 }; Start-Sleep 3
        New-Item -ItemType Directory "C:\amostra\$pc" -Force | Out-Null; $env:LASTRO_TELA = "C:\amostra\$pc\tela.json"; if ($pc -eq 'notebook') { $env:LASTRO_PECAS = 'notebook' }
        Diz "PC de exemplo ($pc), todos os botões: $(Robo 'botoes' "C:\sai\amostra-$pc" 1500 '--dev')"; if ($pc -eq 'desktop') { Diz "PC de exemplo, cliques sem parar: $(Robo 'macaco' "C:\sai\amostra-$pc" 400 '--dev')" }
        $env:LASTRO_TELA = $env:LASTRO_PECAS = $null; Fecha; New-Item C:\amostra\dados\parar -Force | Out-Null; if (-not $v.WaitForExit(15000)) { $v | Stop-Process -Force }; Remove-Item C:\amostra\dados\* -Recurse -Force -ErrorAction SilentlyContinue
    }
}
if ('estragos' -in $partes) {
    Fecha; Get-Process Lastro.Agent -ErrorAction SilentlyContinue | Stop-Process -Force; $agora = (Get-Date).ToUniversalTime().ToString('o')
    # Um exemplo inteiro de cada arquivo, e depois estragado de cada jeito
    $bom = @{ 'procura.json' = "{`"TriedUtc`":`"$agora`",`"Terms`":false,`"Programs`":{`"Utc`":`"$agora`",`"Items`":[{`"Name`":`"Lastro`",`"Id`":`"a.b`",`"Installed`":`"1`",`"Available`":`"2`"}],`"Catalog`":[{`"Name`":`"x`",`"Id`":`"x.y`",`"Installed`":`"1`",`"Available`":null}],`"Unread`":0},`"Drivers`":{`"Utc`":`"$agora`",`"Items`":[],`"Card`":null,`"CardInstalled`":null}}"
        'atualizacoes.json' = "{`"Ignored`":[`"a.b`"],`"Done`":[{`"At`":`"2026-12-28T14:29:46-07:00`",`"Id`":`"a.b`",`"Name`":`"A`",`"From`":null,`"To`":`"2`",`"Ok`":true,`"Text`":`"Atualizado`"}]}"
        'luzes.json' = '{"Now":null,"Profiles":[null,null,null],"Seats":null,"Row":null,"Before":null}'; 'regras.json' = '[{"Exe":"editor.exe","Plan":"00000000-0000-0000-0000-000000000000","Priority":2,"Cores":1}]'
        'regras-agora.json' = '{"Before":"00000000-0000-0000-0000-000000000000","Ours":"00000000-0000-0000-0000-000000000000","Left":false}'; 'rede-conhecidos.json' = '["a.exe"]'; 'saude-discos.json' = '{"Disco":0}'; 'otimizacoes.json' = '{"modo-jogo":{"x":"1"}}'; 'rascunho-ventoinhas.json' = '{"Json":"{}","Revision":1,"Origin":null}' }
    foreach ($f in Get-ChildItem $perfil -Filter *.json) { $bom[$f.Name] = [IO.File]::ReadAllText($f.FullName) }
    Copy-Item $perfil C:\perfil-bom -Recurse -Force
    function Mexe($v, $jeito) {
        if ($v -is [Management.Automation.PSCustomObject]) { $h = [ordered]@{}; foreach ($p in $v.PSObject.Properties) { $h[$p.Name] = if ($jeito -eq 'nulos') { if ($p.Value -is [Management.Automation.PSCustomObject]) { Mexe $p.Value $jeito } elseif ($p.Value -is [array]) { , @($null) } else { $null } } elseif ($jeito -eq 'sem-listas') { if ($p.Value -is [array]) { $null } else { Mexe $p.Value $jeito } } elseif ($jeito -eq 'trocados') { if ($p.Value -is [string]) { 7 } else { 'texto' } } else { if ($p.Value -is [string]) { 'ÿ' * 3000 } elseif ($p.Value -is [int] -or $p.Value -is [double]) { -2147483648 } else { Mexe $p.Value $jeito } } }; return [pscustomobject]$h }
        if ($v -is [array]) { return , @(foreach ($z in $v) { if ($jeito -eq 'nulos' -and $z -is [string]) { $null } else { Mexe $z $jeito } }) }
        $v
    }
    $crus = [ordered]@{ vazio = ''; cortado = '{"a":'; nulo = 'null'; lista = '[null,1,"x",{}]'; objeto = '{}'; lixo = ([string][char]0 * 50) + 'zzz'; numero = '12345' }
    foreach ($jeito in @($crus.Keys) + 'nulos', 'sem-listas', 'trocados', 'extremos', 'pasta-no-lugar', 'so-leitura') {
        Fecha; Get-Process Lastro.Agent -ErrorAction SilentlyContinue | Stop-Process -Force; Get-ChildItem $perfil -Force | ForEach-Object { attrib -r $_.FullName }; Remove-Item "$perfil\*" -Recurse -Force
        foreach ($nome in $bom.Keys) {
            $alvo = "$perfil\$nome"
            if ($crus.Contains($jeito)) { [IO.File]::WriteAllText($alvo, $crus[$jeito]) }
            elseif ($jeito -eq 'pasta-no-lugar') { New-Item -ItemType Directory $alvo | Out-Null }
            elseif ($jeito -eq 'so-leitura') { [IO.File]::WriteAllText($alvo, $bom[$nome]); attrib +r $alvo }
            else { $o = ConvertFrom-Json $bom[$nome]; [IO.File]::WriteAllText($alvo, (ConvertTo-Json -InputObject (Mexe $o $jeito) -Depth 12 -Compress)) }
        }
        $ag = Start-Process "$env:ProgramFiles\Lastro\Lastro.Agent.exe" -PassThru; $r = Robo 'telas' "C:\sai\estragos\$jeito" 150; Diz "arquivos $jeito`: $r; ícone da bandeja $(if ($ag.HasExited) { "FECHOU com $($ag.ExitCode)" } else { 'vivo' })"
    }
    Fecha; Get-ChildItem $perfil -Force | ForEach-Object { attrib -r $_.FullName }; Remove-Item "$perfil\*" -Recurse -Force; Copy-Item C:\perfil-bom\* $perfil -Recurse -Force
}
if ('quedas' -in $partes) {
    Fecha; if (-not (Get-Process Lastro.Agent -ErrorAction SilentlyContinue)) { Start-Process "$env:ProgramFiles\Lastro\Lastro.Agent.exe" }
    function Volta($quem, $s) { for ($k = 0; $k -lt $s; $k++) { if (Get-Process $quem -ErrorAction SilentlyContinue) { return "voltou em $k s" }; Start-Sleep 1 }; "NÃO voltou em $s s" }
    foreach ($q in 'Lastro.Sensores', 'Lastro.Service') { $h = Get-Process $q -ErrorAction SilentlyContinue; if (-not $h) { Diz "$q não estava aberto"; continue }; $h | Stop-Process -Force; Start-Sleep 1; Diz "derrubei $q`: $(Volta $q 90)" }
    Start-Sleep 10; Stop-Service Lastro -Force; Diz "sem serviço, telas: $(Robo 'telas' C:\sai\quedas\sem-servico 200)"; Start-Service Lastro; Start-Sleep 8
    # O histórico estragado: guarda o ruim e começa outro, sem travar
    $db = Get-ChildItem C:\ProgramData, D:\ -Recurse -Filter lastro.db -ErrorAction SilentlyContinue | Select-Object -First 1; Diz "histórico: $($db.FullName)"
    $copias = (Get-ItemProperty HKLM:\SOFTWARE\Lastro).Backup
    if ($db) { foreach ($jeito in 'lixo', 'cortado', 'vazio') {
        Stop-Service Lastro -Force; Start-Sleep 3; if ($jeito -eq 'cortado') { New-Item -ItemType Directory $copias -Force | Out-Null; Copy-Item $db.FullName "$copias\lastro-2026-12-20-090000.db" }; Remove-Item "$($db.FullName)-wal", "$($db.FullName)-shm" -Force -ErrorAction SilentlyContinue; $b = [IO.File]::ReadAllBytes($db.FullName)
        if ($jeito -eq 'lixo') { $r = New-Object Random 7; for ($k = 0; $k -lt $b.Length; $k += 97) { $b[$k] = [byte]$r.Next(256) }; [IO.File]::WriteAllBytes($db.FullName, $b) } elseif ($jeito -eq 'cortado') { [IO.File]::WriteAllBytes($db.FullName, $b[0..([int]($b.Length / 3))]) } else { [IO.File]::WriteAllBytes($db.FullName, @()) }
        Start-Service Lastro -ErrorAction SilentlyContinue; Start-Sleep 25; Diz "histórico $jeito`: serviço $((Get-Service Lastro).Status), arquivos $((Get-ChildItem $db.DirectoryName | ForEach-Object { "$($_.Name) $($_.Length)" }) -join ', ')"; Get-Content "$($db.DirectoryName)\lastro.log" -Tail 6 -Encoding utf8 | ForEach-Object { Diz "    $_" }; Diz "  telas: $(Robo 'telas' "C:\sai\quedas\historico-$jeito" 200)"
    } }
    Fecha; $um = Start-Process $x -PassThru; Start-Sleep 4; foreach ($k in 1..8) { Start-Process $x }; Start-Sleep 8; Diz "abrir 9 vezes seguidas: $(@(Get-Process Lastro -ErrorAction SilentlyContinue).Count) aberto(s)"
    $ag = 1..6 | ForEach-Object { Start-Process "$env:ProgramFiles\Lastro\Lastro.Agent.exe" -PassThru }; Start-Sleep 6; Diz "abrir a bandeja 6 vezes: $(@(Get-Process Lastro.Agent -ErrorAction SilentlyContinue).Count) aberta(s)"
}
if ('macaco' -in $partes) { Diz "cliques sem parar por 3 min: $(Robo 'macaco' C:\sai\macaco 400)" }
if ('folga' -in $partes) { Diz "24 voltas em todas as telas: $(Robo 'folga' C:\sai\folga 900)" }
Diz "no fim: serviço $((Get-Service Lastro).Status), processos $((Get-Process Lastro* | ForEach-Object Name) -join ', ')"
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2 } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Lastro' } | ForEach-Object { "$($_.TimeCreated) $($_.ProviderName)`n$($_.Message)`n" } | Set-Content C:\sai\windows-erros.txt -Encoding utf8
Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Service Control Manager'; Level = 1, 2, 3 } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Lastro' } | ForEach-Object { "$($_.TimeCreated) $($_.Message)" } | Set-Content C:\sai\windows-servico.txt -Encoding utf8
Diz 'FIM'
'@ | Set-Content "$entra\roda.ps1" -Encoding utf8BOM
$liga = @(if (-not $Internet) { 'Networking' }) + 'AudioInput', 'VideoInput', 'ClipboardRedirection', 'PrinterRedirection' | ForEach-Object { "<$_>Disable</$_>" }
@"
<Configuration>$($liga -join '')<MemoryInMB>8192</MemoryInMB><MappedFolders>
<MappedFolder><HostFolder>$entra</HostFolder><SandboxFolder>C:\entra</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
<MappedFolder><HostFolder>$sai</HostFolder><SandboxFolder>C:\sai</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders>
<LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\entra\roda.ps1</Command></LogonCommand></Configuration>
"@ | Set-Content "$Saida\quebrar.wsb" -Encoding utf8
Start-Process "$Saida\quebrar.wsb"
"Aberta. Termina com FIM em $sai\resumo.txt"
