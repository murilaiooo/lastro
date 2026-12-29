# Prova, clicando na tela do próprio Lastro, que toda chave do Otimizar liga e desliga, e que Programas desinstala. Num Windows descartável. Abre uma janela.
#   pwsh .\tools\bancada\chaves.ps1 -Entrega <pasta montada por preparar.ps1> -Saida <pasta nova>
param([Parameter(Mandatory)][string]$Entrega, [Parameter(Mandatory)][string]$Saida)
$ErrorActionPreference = 'Stop'
$Saida = [IO.Path]::GetFullPath($Saida, $PWD.ProviderPath); $entra = "$Saida\entra"; $sai = "$Saida\sai"
if (Test-Path $Saida) { throw 'A pasta de saída precisa ser nova.' }
if ((wsb.exe list | Out-String).Trim()) { throw 'Já há uma Área Restrita aberta. Feche antes.' }
$exe = Get-ChildItem $Entrega -Recurse -Filter Lastro.exe | Select-Object -First 1; if (-not $exe) { throw 'Sem o Lastro.exe.' }
New-Item -ItemType Directory $entra, $sai -Force | Out-Null; Copy-Item $exe.DirectoryName "$entra\app" -Recurse
@'
$ErrorActionPreference = 'Continue'; Copy-Item C:\entra\app C:\app -Recurse; $x = 'C:\app\Lastro.exe'
function Diz($t) { $t | Add-Content C:\sai\resumo.txt -Encoding utf8 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
function Foto($n) { $b = New-Object Drawing.Bitmap ([Windows.Forms.Screen]::PrimaryScreen.Bounds.Width), ([Windows.Forms.Screen]::PrimaryScreen.Bounds.Height); $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("C:\sai\$n.png") }

# Sem tela: toda chave a partir de três começos diferentes
foreach ($f in 'chaves', 'ligar', 'voltar') { $p = Start-Process $x "--ensaio-ajustes $f" -RedirectStandardOutput "C:\sai\$f.txt" -RedirectStandardError "C:\sai\$f-erro.txt" -Wait -PassThru; Diz "$f saiu com $($p.ExitCode)" }

# Programas de ensaio -----------------------------------------------------------------------
$fonte = @"
using System; using System.Diagnostics; using System.IO; using System.Threading; using System.Windows.Forms; using Microsoft.Win32;
static class P { static void Main(string[] a) {
  if (a[0] == "desiste") { Thread.Sleep(1500); return; }
  // Como muitos desinstaladores: copia-se para fora da pasta, fecha, e a copia faz o trabalho
  if (a[0] != "copia") { var t = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe"); File.Copy(Application.ExecutablePath, t); Process.Start(t, "copia " + a[0] + " \"" + Path.GetDirectoryName(Application.ExecutablePath) + "\""); return; }
  Thread.Sleep(4000); Directory.Delete(a[2], true); var p = a[1].Split('/');
  using (var r = RegistryKey.OpenBaseKey(p[0] == "pc" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, p[1] == "32" ? RegistryView.Registry32 : RegistryView.Registry64)) r.DeleteSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + p[2]);
} }
"@
Add-Type -TypeDefinition $fonte -OutputAssembly C:\sair.exe -OutputType WindowsApplication -ReferencedAssemblies System.Windows.Forms
function Programa($raiz, $chave, $nome, $pasta, $comando, $kb) {
    New-Item -ItemType Directory $pasta -Force | Out-Null; Copy-Item C:\sair.exe "$pasta\sair.exe"; [IO.File]::WriteAllBytes("$pasta\dados.bin", (New-Object byte[] 5000000))
    $k = New-Item "$raiz\SOFTWARE\$(if ($chave -eq 'EnsaioB') { 'WOW6432Node\' })Microsoft\Windows\CurrentVersion\Uninstall\$chave" -Force; $k.SetValue('DisplayName', $nome); $k.SetValue('DisplayVersion', '1.0'); $k.SetValue('UninstallString', $comando); $k.SetValue('InstallLocation', $pasta); if ($kb) { $k.SetValue('EstimatedSize', $kb, 'DWord') }
}
Programa 'HKLM:' EnsaioA 'Ensaio A do PC' 'C:\Program Files\Ensaio A' '"C:\Program Files\Ensaio A\sair.exe" pc/64/EnsaioA' 2048
Programa 'HKLM:' EnsaioB 'Ensaio B sem aspas' 'C:\Program Files (x86)\Ensaio B' 'C:\Program Files (x86)\Ensaio B\sair.exe pc/32/EnsaioB' 0
Programa 'HKCU:' EnsaioC 'Ensaio C da conta' "$env:LOCALAPPDATA\Ensaio C" "`"$env:LOCALAPPDATA\Ensaio C\sair.exe`" conta/64/EnsaioC" 0
Programa 'HKCU:' EnsaioD 'Ensaio D que desiste' "$env:LOCALAPPDATA\Ensaio D" "`"$env:LOCALAPPDATA\Ensaio D\sair.exe`" desiste" 0
# Um pacote do Windows Installer de verdade, feito na hora
$cod = '{7D1C1B52-2F0B-4B53-9C6E-3A1F5C0E9A11}'; $wi = New-Object -ComObject WindowsInstaller.Installer
function Sql($q) { $v = $db.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $db, @($q)); $v.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $v, $null); $v.GetType().InvokeMember('Close', 'InvokeMethod', $null, $v, $null); [Runtime.InteropServices.Marshal]::ReleaseComObject($v) | Out-Null }
$db = $wi.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $wi, @('C:\ensaio.msi', 3))
Sql 'CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)'
Sql 'CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)'
Sql 'CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)'
Sql 'CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)'
Sql 'CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)'
Sql 'CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` LONGCHAR LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)'
Sql 'CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` LONG NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)'
Sql 'CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
foreach ($p in @('ProductCode', $cod), @('ProductName', 'Ensaio M do Windows Installer'), @('ProductVersion', '1.0.0'), @('Manufacturer', 'Ensaio'), @('ProductLanguage', '1033'), @('ALLUSERS', '1')) { Sql "INSERT INTO ``Property`` (``Property``, ``Value``) VALUES ('$($p[0])', '$($p[1])')" }
Sql "INSERT INTO ``Directory`` (``Directory``, ``DefaultDir``) VALUES ('TARGETDIR', 'SourceDir')"
Sql "INSERT INTO ``Component`` (``Component``, ``ComponentId``, ``Directory_``, ``Attributes``, ``KeyPath``) VALUES ('C', '{0C7F0A53-0D1B-4B0E-8E5A-6A2F5E1D7B22}', 'TARGETDIR', 4, 'R')"
Sql "INSERT INTO ``Feature`` (``Feature``, ``Level``, ``Attributes``) VALUES ('F', 1, 0)"; Sql "INSERT INTO ``FeatureComponents`` (``Feature_``, ``Component_``) VALUES ('F', 'C')"
Sql "INSERT INTO ``Registry`` (``Registry``, ``Root``, ``Key``, ``Name``, ``Value``, ``Component_``) VALUES ('R', 2, 'SOFTWARE\Ensaio', 'x', '1', 'C')"
foreach ($s in @('CostInitialize', 800), @('CostFinalize', 1000), @('InstallValidate', 1400), @('InstallInitialize', 1500), @('ProcessComponents', 1600), @('UnpublishFeatures', 1800), @('RemoveRegistryValues', 2600), @('WriteRegistryValues', 5000), @('RegisterUser', 6000), @('RegisterProduct', 6100), @('PublishFeatures', 6300), @('PublishProduct', 6400), @('InstallFinalize', 6600)) { Sql "INSERT INTO ``InstallExecuteSequence`` (``Action``, ``Sequence``) VALUES ('$($s[0])', $($s[1]))" }
$si = $db.GetType().InvokeMember('SummaryInformation', 'GetProperty', $null, $db, @(10)); foreach ($i in @(7, 'x64;1033'), @(9, '{5B0E6C1A-6D1F-4C7E-9A55-0E4B7C2D3F33}'), @(14, 200), @(15, 2)) { $si.GetType().InvokeMember('Property', 'SetProperty', $null, $si, $i) }; $si.GetType().InvokeMember('Persist', 'InvokeMethod', $null, $si, $null)
$db.GetType().InvokeMember('Commit', 'InvokeMethod', $null, $db, $null); foreach ($o in $si, $db, $wi) { while ([Runtime.InteropServices.Marshal]::ReleaseComObject($o) -gt 0) { } }; $db = $si = $wi = $null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()
$m = Start-Process msiexec.exe '/i C:\ensaio.msi /qn /l* C:\sai\msi.txt' -Wait -PassThru; Diz "pacote msi instalado com $($m.ExitCode)"
# E um da loja, de mentira
$k = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'; New-Item $k -Force | Out-Null; Set-ItemProperty $k AllowDevelopmentWithoutDevLicense 1 -Type DWord
New-Item -ItemType Directory C:\falso | Out-Null; Copy-Item C:\Windows\System32\notepad.exe C:\falso\a.exe; $b = New-Object Drawing.Bitmap 150, 150; $b.Save('C:\falso\a.png')
@"
<?xml version="1.0" encoding="utf-8"?><Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:r="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap r"><Identity Name="Ensaio.Loja" Publisher="CN=Ensaio" Version="1.0.0.0" ProcessorArchitecture="x64"/><Properties><DisplayName>Ensaio L da loja</DisplayName><PublisherDisplayName>Ensaio</PublisherDisplayName><Logo>a.png</Logo></Properties><Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies><Resources><Resource Language="en-us"/></Resources><Applications><Application Id="App" Executable="a.exe" EntryPoint="Windows.FullTrustApplication"><uap:VisualElements DisplayName="Ensaio L da loja" Description="Ensaio" BackgroundColor="transparent" Square150x150Logo="a.png" Square44x44Logo="a.png"/></Application></Applications><Capabilities><r:Capability Name="runFullTrust"/></Capabilities></Package>
"@.Trim() | Set-Content C:\falso\AppxManifest.xml -Encoding utf8
Add-AppxPackage -Register C:\falso\AppxManifest.xml *> C:\sai\pacote.txt; Start-Sleep 4

# Pela tela -----------------------------------------------------------------------------------
New-Item -ItemType Directory C:\tela | Out-Null; '{"Theme":"escuro","Language":"pt"}' | Set-Content C:\tela\tela.json; $env:LASTRO_TELA = 'C:\tela\tela.json'
$A = [Windows.Automation.AutomationElement]; $tudo = [Windows.Automation.TreeScope]::Descendants
function Abre($tela) { Get-Process Lastro -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1; $script:p = Start-Process $x "--tela `"$tela`"" -PassThru; for ($i = 0; $i -lt 60; $i++) { Start-Sleep -Milliseconds 500; $script:p.Refresh(); if ($script:p.MainWindowHandle -ne 0) { break } }; Start-Sleep 5; $script:w = $A::FromHandle($script:p.MainWindowHandle) }
function Acha($nome) { $w.FindFirst($tudo, (New-Object Windows.Automation.PropertyCondition($A::NameProperty, $nome))) }
function Aperta($nome) { $b = $null; for ($i = 0; $i -lt 40; $i++) { $b = Acha $nome; if ($b -and $b.Current.IsEnabled) { break }; Start-Sleep -Milliseconds 250 }; if (-not $b) { return $false }; $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); $true }
function Chaves { @($w.FindAll($tudo, (New-Object Windows.Automation.PropertyCondition($A::IsTogglePatternAvailableProperty, $true)))) }
function Chave($nome) { $w.FindFirst($tudo, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty, $nome)), (New-Object Windows.Automation.PropertyCondition($A::IsTogglePatternAvailableProperty, $true))))) }
function Estado($nome) { $e = Chave $nome; if ($e) { "$($e.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" } }
function Vira($nome) {
    $antes = Estado $nome; $e = Chave $nome; $e.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    for ($i = 0; $i -lt 80; $i++) { Start-Sleep -Milliseconds 250; $e = Chave $nome; if ($e -and $e.Current.IsEnabled) { break } }; Start-Sleep -Milliseconds 300
    [pscustomobject]@{ Antes = $antes; Depois = (Estado $nome) }
}
Abre 'Otimizações'; Foto 'otimizar-aberto'
$ok = Aperta 'Escolher um por um'; Start-Sleep 1; $nomes = @(Chaves | ForEach-Object { $_.Current.Name } | Where-Object { $_ }); Diz "chaves na tela: $($nomes.Count)"
$boas = 0; foreach ($n in $nomes) { $um = Vira $n; $dois = Vira $n; $certo = $um.Antes -ne $um.Depois -and $dois.Depois -eq $um.Antes; if ($certo) { $boas++ }; "$(if ($certo) { 'PASSOU' } else { 'FALHOU' }) $n | $($um.Antes) > $($um.Depois) > $($dois.Depois)" | Add-Content C:\sai\tela-chaves.txt -Encoding utf8 }
Diz "chaves que ligam e desligam na tela: $boas de $($nomes.Count)"; Foto 'otimizar-depois'
# Como fica depois de uma procura: um com versão nova, um ignorado, um em dia. Cada situação é uma linha diferente na tela
$agora = (Get-Date).ToUniversalTime().ToString('o'); # o Lastro procura os arquivos dele ao lado de tela.json
@{ TriedUtc = $agora; Terms = $false; Programs = @{ Utc = $agora; Unread = 0; Items = @(@{ Name = 'Ensaio A do PC'; Id = 'Ensaio.A'; Installed = '1.0'; Available = '2.0' }, @{ Name = 'Ensaio B sem aspas'; Id = 'Ensaio.B'; Installed = '1.0'; Available = '2.0' }, @{ Name = 'Ensaio D que desiste'; Id = 'Ensaio.D'; Installed = '1.0'; Available = '2.0' }); Catalog = @(@{ Name = 'Ensaio C da conta'; Id = 'Ensaio.C'; Installed = '1.0'; Available = $null }) } } | ConvertTo-Json -Depth 6 | Set-Content "C:\tela\procura.json" -Encoding ascii
'{"Ignored":["Ensaio.B"],"Done":[]}' | Set-Content "C:\tela\atualizacoes.json" -Encoding ascii
$erros = 0; function Erro { if ($A::RootElement.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::ClassNameProperty, '#32770')), (New-Object Windows.Automation.PropertyCondition($A::NameProperty, 'Lastro'))))) -or $w.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition($A::ClassNameProperty, '#32770')))) { $script:erros++; Foto "erro-$script:erros"; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 1 } }
Abre 'Programas instalados'; Start-Sleep 4; Erro; Foto 'programas-antes'
function Texto { @($w.FindAll($tudo, (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name }) }
Texto | Set-Content C:\sai\programas-texto.txt -Encoding utf8
foreach ($n in 'Ensaio A do PC', 'Ensaio B sem aspas', 'Ensaio C da conta', 'Ensaio M do Windows Installer', 'Ensaio L da loja', 'Ensaio D que desiste') {
    $a1 = Aperta "Desinstalar: $n"; Start-Sleep 1; if ($n -like '*A do PC') { Foto 'programas-pergunta' }; $a2 = Aperta "Desinstalar agora: $n"; $fim = 'nada'
    for ($i = 0; $i -lt 60; $i++) { Start-Sleep 1; Erro; $t = Texto; $at = [array]::IndexOf($t, $n); $perto = if ($at -ge 0) { $t[$at..([Math]::Min($at + 4, $t.Count - 1))] -join ' | ' } else { 'sumiu' }; if ($perto -match 'Desinstalado|Ainda está|cancelou|não abriu|não conseguiu') { $fim = $perto; break } }
    Diz "$n | botões $a1 $a2 | $fim"
}
Foto 'programas-depois'
$ainda = @(foreach ($r in 'HKLM:\SOFTWARE\Microsoft', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft', 'HKCU:\SOFTWARE\Microsoft') { Get-ChildItem "$r\Windows\CurrentVersion\Uninstall" -ErrorAction SilentlyContinue | ForEach-Object { $_.GetValue('DisplayName') } | Where-Object { $_ -like 'Ensaio*' } }) + @(Get-AppxPackage Ensaio.Loja | ForEach-Object Name)
Diz "sobrou no Windows: $($ainda -join ', ')"; Diz "pastas: $((Test-Path 'C:\Program Files\Ensaio A'), (Test-Path 'C:\Program Files (x86)\Ensaio B'), (Test-Path "$env:LOCALAPPDATA\Ensaio C") -join ' ')"
Diz "avisos de erro na tela: $erros"; Diz 'FIM'
'@ | Set-Content "$entra\roda.ps1" -Encoding utf8BOM
$liga = 'Networking', 'AudioInput', 'VideoInput', 'ClipboardRedirection', 'PrinterRedirection' | ForEach-Object { "<$_>Disable</$_>" }
@"
<Configuration>$($liga -join '')<MemoryInMB>8192</MemoryInMB><MappedFolders>
<MappedFolder><HostFolder>$entra</HostFolder><SandboxFolder>C:\entra</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
<MappedFolder><HostFolder>$sai</HostFolder><SandboxFolder>C:\sai</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders>
<LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\entra\roda.ps1</Command></LogonCommand></Configuration>
"@ | Set-Content "$Saida\chaves.wsb" -Encoding utf8
Start-Process "$Saida\chaves.wsb"
"Aberta. Termina com FIM em $sai\resumo.txt"
