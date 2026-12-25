# Atualização inteira por dentro do Lastro e "Fechar por completo", de verdade. SÓ em Windows descartável, como as máquinas do GitHub.
#   .\tests\atualizacao.ps1 -Velha <instalador da versão antiga> -Nova <instalador da nova> -Descartavel      (os dois feitos com preparar.ps1 -Prova)
param([Parameter(Mandatory)][string]$Velha, [Parameter(Mandatory)][string]$Nova, [switch]$Descartavel)
$ErrorActionPreference = 'Stop'
if (-not $Descartavel -or (Get-Service Lastro -ErrorAction SilentlyContinue)) { throw 'Este teste só roda num Windows descartável e sem o Lastro.' }
$raiz = Split-Path $PSScriptRoot; $falhas = 0; $programa = "$env:ProgramFiles\Lastro"; $exe = "$programa\Lastro.exe"
function Confere([bool]$Certo, [string]$O) { if (-not $Certo) { $script:falhas++ }; Write-Host $(if ($Certo) { "  OK    $O" } else { "  FALHA $O" }) }
function Pede([string]$O, [int]$Ate = 60) {
    $f = [IO.Path]::GetTempFileName(); $p = Start-Process $exe -ArgumentList $O -PassThru -RedirectStandardOutput $f; $null = $p.Handle
    $acabou = $p.WaitForExit($Ate * 1000); $t = Get-Content $f -Raw -Encoding UTF8; Write-Host "        $O`: $(if ($acabou) { $p.ExitCode } else { 'ainda aberto' }) $t"
    [pscustomobject]@{ Codigo = $(if ($acabou) { $p.ExitCode } else { -1 }); Texto = "$t" }
}
$diario = Join-Path ([IO.Path]::GetTempPath()) 'lastro-instalador.txt'
function Instalando { @(Get-Process 'Instalar-Lastro-*' -ErrorAction SilentlyContinue).Count -gt 0 }
function Conta { Get-Content $diario -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "          $_" } }
function Versao { ([Diagnostics.FileVersionInfo]::GetVersionInfo("$programa\Lastro.Service.exe").ProductVersion -split '\+')[0] }
function Espera([scriptblock]$O, [int]$Ate) { $r = [Diagnostics.Stopwatch]::StartNew(); while ($r.Elapsed.TotalSeconds -lt $Ate) { if (& $O) { return [math]::Round($r.Elapsed.TotalSeconds, 1) }; Start-Sleep -Milliseconds 250 }; $null }
$de = [regex]::Match((Split-Path $Velha -Leaf), '\d+\.\d+\.\d+').Value; $para = [regex]::Match((Split-Path $Nova -Leaf), '\d+\.\d+\.\d+').Value

# O Lastro abre no idioma do Windows. O teste procura cada texto no idioma que devia estar na tela
$ingles = [Globalization.CultureInfo]::InstalledUICulture.TwoLetterISOLanguageName -ne 'pt' -and [Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName -ne 'pt'
$fecha, $procura, $emDia, $atualiza = if ($ingles) { 'Close Lastro completely', "Version $de. Check for updates", 'You already have the newest version.', "Update Lastro to $para*" } else { 'Fechar o Lastro por completo', "Versão $de. Procurar atualização", 'Você já tem a versão mais nova.', "Atualizar o Lastro para $para*" }
Write-Host "Textos em $(if ($ingles) { 'inglês' } else { 'português' })"

# Página de versões de mentira, só neste PC
$site = Join-Path ([IO.Path]::GetTempPath()) "lastro-site-$([guid]::NewGuid().ToString('N'))"; $aviso = "$site\latest\download\atualizacao.txt"
New-Item -ItemType Directory "$site\latest\download", "$site\download\v$para" | Out-Null
$chaves = & "$raiz\instalador\assinar.ps1" -CriarChaves -Prova -Chave "$site-1" -Reserva "$site-2"
$env:LASTRO_PROVA_CHAVE = ($chaves[0] -split ' ')[1]; $env:LASTRO_PROVA_FONTE = 'http://localhost:8765'
$dir = Join-Path $site 'assina'; New-Item -ItemType Directory $dir | Out-Null; $pacote = Join-Path $dir (Split-Path $Nova -Leaf); Copy-Item $Nova $pacote
& "$raiz\instalador\assinar.ps1" -Prova -Exe $pacote -Chave "$site-1" -Novidades 'Ensaio de ação'
$bom = Get-Content "$dir\atualizacao.txt" -Raw -Encoding UTF8; $destino = "$site\download\v$para\$(Split-Path $Nova -Leaf)"
$recusado = $false; try { & "$raiz\instalador\assinar.ps1" -Exe $pacote -Chave "$site-1" | Out-Null } catch { $recusado = "$_" -like '*ensaio*' }
Confere $recusado 'pacote de ensaio não pode ser assinado para publicar'
function Publica([string]$Texto) { [IO.File]::WriteAllText($aviso, $Texto) }
$servidor = Start-Job -ArgumentList $site { param($site)
    $l = [Net.HttpListener]::new(); $l.Prefixes.Add('http://localhost:8765/'); $l.Start()
    while ($true) {
        $c = $l.GetContext(); if ($c.Request.Url.AbsolutePath -eq '/fim') { $c.Response.Close(); break }
        $f = Join-Path $site $c.Request.Url.AbsolutePath.TrimStart('/')
        try { if (Test-Path -LiteralPath $f -PathType Leaf) { $s = [IO.File]::OpenRead($f); $c.Response.ContentLength64 = $s.Length; $s.CopyTo($c.Response.OutputStream); $s.Dispose() } else { $c.Response.StatusCode = 404 } } catch { }
        try { $c.Response.Close() } catch { }
    } }

Write-Host "Instalar a $de"
$p = Start-Process $Velha -ArgumentList '--silencioso', '--ventoinhas' -Wait -PassThru
Confere ($p.ExitCode -eq 0 -and (Versao) -eq $de) "a $de está instalada"

Write-Host 'Fechar por completo e abrir de novo'
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindowW(string c, string n); [DllImport("user32")] public static extern bool PostMessageW(System.IntPtr h, int m, System.IntPtr w, System.IntPtr l); [DllImport("user32")] public static extern System.IntPtr SendMessageW(System.IntPtr h, int m, System.IntPtr w, System.IntPtr l);'
Add-Type -AssemblyName System.Windows.Forms
function Aberto([string]$N) { @(Get-Process $N -ErrorAction SilentlyContinue).Count -gt 0 }
Start-Process $exe; Start-Process "$programa\Lastro.Agent.exe"; Start-Sleep 12
Confere ((Aberto 'Lastro') -and (Aberto 'Lastro.Agent')) 'janela e ícone abertos'
$jan = @(Get-Process Lastro)[0].MainWindowHandle; Confere ($jan -ne 0 -and [W.U]::SendMessageW($jan, 0x7F, [IntPtr]1, [IntPtr]::Zero) -ne [IntPtr]::Zero) 'a janela entrega o próprio ícone à barra de tarefas'
$h = [W.U]::FindWindowW('LastroAgente', 'Lastro')
# Botão direito no ícone, última linha do menu, Sim
[W.U]::PostMessageW($h, 32769, [IntPtr]::Zero, [IntPtr]0x205) | Out-Null; Start-Sleep 2
[Windows.Forms.SendKeys]::SendWait('{UP}{ENTER}'); Start-Sleep 2
$pergunta = [W.U]::FindWindowW('#32770', $fecha)
Confere ($pergunta -ne [IntPtr]::Zero) 'o menu pergunta antes de fechar'
if ($pergunta -ne [IntPtr]::Zero) { [W.U]::PostMessageW($pergunta, 0x111, [IntPtr]6, [IntPtr]::Zero) | Out-Null }
$t = Espera { -not (Aberto 'Lastro*') } 60
Confere ($null -ne $t) "tudo fechado em $t s: janela, ícone, gravador e componente"
Confere ((Get-Service Lastro).Status -eq 'Stopped') 'o Windows não reabriu o gravador'
$voltou = Espera { Aberto 'Lastro.Sensores' } 130
$firme = Espera { -not (Aberto 'Lastro.Sensores') } 10; Start-Sleep 5
Confere ($null -ne $firme -and -not (Aberto 'Lastro*')) "continua fechado depois de dois minutos (a tarefa tentou: $(if ($voltou) { 'sim' } else { 'não vista' }))"
Start-Process $exe
$t = Espera { (Get-Service Lastro).Status -eq 'Running' -and (Aberto 'Lastro.Sensores') } 40
Confere ($null -ne $t -and $t -lt 20) "abrir o Lastro traz tudo de volta em $t s"
Start-Sleep 8

# O botão da barra de cima, clicado como o leitor de tela clica
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Acha([string]$Parte) {
    $id = @(Get-Process Lastro -ErrorAction SilentlyContinue)[0].Id; if (-not $id) { return }
    $dono = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $id)
    foreach ($w in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $dono)) { foreach ($e in $w.FindAll('Descendants', $dono)) { try { if ($e.Current.Name -like $Parte) { return $e } } catch { } } }
}
function Clica([string]$Parte) { $e = Acha $Parte; if ($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }; [bool]$e }

Write-Host 'Avisos falsos'
Confere (Clica $procura) 'a barra de cima mostra a versão e procura'
Confere ($null -ne (Espera { Acha $emDia } 5)) 'e responde que está em dia'
Confere ((Pede '--versao-nova').Texto -like '*é a mais nova*') 'sem aviso na página, nada muda'
Publica $bom.Replace("versao: $para", 'versao: 99.0.0'); Confere ((Pede '--versao-nova').Codigo -eq 3) 'aviso mudado depois de assinado é recusado'
Publica $bom; Confere ((Pede '--versao-nova').Texto -like "*$para dispon*") "a $para aparece"
Clica $procura | Out-Null; Confere ($null -ne (Espera { Acha $atualiza } 15)) 'o botão da barra vira Atualizar'
$b = [IO.File]::ReadAllBytes($Nova); $b[$b.Length / 2] = $b[$b.Length / 2] -bxor 1; [IO.File]::WriteAllBytes($destino, $b)
Confere ((Pede '--instalar-versao' 180).Codigo -eq 1 -and (Versao) -eq $de) 'instalador com um byte trocado é recusado'
Confere (-not (Test-Path "$env:LOCALAPPDATA\Lastro\versao-nova")) 'e apagado'

Write-Host 'Atualização que falha no meio'
Copy-Item $Nova $destino -Force
$mata = Start-Job { param($v, $f) while ($true) { if ((Test-Path $f) -and [Diagnostics.FileVersionInfo]::GetVersionInfo($f).ProductVersion -like "$v*") { Get-Process Lastro.Service -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 150 } } -ArgumentList $para, "$programa\Lastro.Service.exe"; Start-Sleep 3
$r = Pede '--instalar-versao' 200
Confere ($r.Codigo -eq 0) 'a janela da instalação abriu'
# Na falha, a janela fica aberta e conta o que houve
$t = Espera { "$(Get-Content $diario -Encoding UTF8 -ErrorAction SilentlyContinue)" -match 'voltou a rodar|volta tamb' } 180
Conta; Confere ($null -ne $t -and (Instalando)) "a falha foi contada na janela, em $t s"
# A parte elevada ainda apaga a pasta de passagem depois de contar a falha
Confere ($null -ne (Espera { -not (Test-Path "$env:ProgramFiles\Lastro.preparo-*-pacote") } 30)) 'a pasta de passagem foi apagada'
Get-Process 'Instalar-Lastro-*' -ErrorAction SilentlyContinue | Stop-Process -Force
Stop-Job $mata; Remove-Job $mata
$t = Espera { (Get-Service Lastro).Status -eq 'Running' } 60
Confere ((Versao) -eq $de -and $null -ne $t) "a $de voltou sozinha e está gravando"

Write-Host 'Atualização que dá certo'
Get-Process Lastro -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Process $exe; Start-Sleep 5
# Desta vez pelo botão da barra
Confere ($null -ne (Espera { Acha $atualiza } 30) -and (Clica $atualiza)) 'clicou em Atualizar na barra'
$abriu = Espera { Instalando } 60; $t = Espera { -not (Instalando) } 180; Conta
Confere ($null -ne $abriu -and $null -ne $t) "a janela da instalação abriu e fechou sozinha, em $t s"
Confere ((Versao) -eq $para) "a $para está no lugar"
Confere ($null -ne (Espera { (Get-Service Lastro).Status -eq 'Running' -and (Aberto 'Lastro.Sensores') } 30)) 'gravando'
Confere ($null -ne (Espera { Aberto 'Lastro' } 30)) 'e o Lastro abriu de novo sozinho'
Confere ((Get-ItemProperty 'HKLM:\SOFTWARE\Lastro').ControleVentoinhas -eq 1) 'a escolha das ventoinhas continuou'
Confere ((Pede '--versao-nova').Texto -like '*é a mais nova*') 'e não oferece a mesma versão de novo'
# Duas instalações ao mesmo tempo: a segunda desiste sem mexer em nada
$vez = [Threading.Mutex]::new($false, 'Global\Lastro.Instalacao'); $minha = $vez.WaitOne(0); $pid0 = (Get-Process Lastro.Service)[0].Id
$p = Start-Process $Nova -ArgumentList '--silencioso', '--ventoinhas' -Wait -PassThru; if ($minha) { $vez.ReleaseMutex() }; $vez.Dispose()
Confere ($minha -and $p.ExitCode -ne 0 -and (Get-Process Lastro.Service)[0].Id -eq $pid0) 'uma segunda instalação ao mesmo tempo é recusada, e o gravador nem para'
# Parar o trabalho enquanto ele espera um pedido ficaria preso: ele sai sozinho com este
try { Invoke-WebRequest 'http://localhost:8765/fim' -UseBasicParsing -TimeoutSec 5 | Out-Null } catch { }
Wait-Job $servidor -Timeout 10 | Out-Null; Remove-Job $servidor -Force
Write-Host $(if ($falhas) { "$falhas falhas" } else { 'Sem falhas' })
exit $falhas
