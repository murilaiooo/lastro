# Prova os ajustes do Windows num Windows descartável: liga todos, lê as Configurações do Windows, desfaz e compara. Abre uma janela.
#   pwsh .\tools\bancada\ajustes.ps1 -Entrega <pasta montada por preparar.ps1> -Saida <pasta nova>
param([Parameter(Mandatory)][string]$Entrega, [Parameter(Mandatory)][string]$Saida)
$ErrorActionPreference = 'Stop'
$Saida = [IO.Path]::GetFullPath($Saida, $PWD.ProviderPath); $entra = "$Saida\entra"; $sai = "$Saida\sai"
if (Test-Path $Saida) { throw 'A pasta de saída precisa ser nova.' }
if ((wsb.exe list | Out-String).Trim()) { throw 'Já há uma Área Restrita aberta. Feche antes.' }
$exe = Get-ChildItem $Entrega -Recurse -Filter Lastro.exe | Select-Object -First 1; if (-not $exe) { throw 'Sem o Lastro.exe.' }
New-Item -ItemType Directory $entra, $sai -Force | Out-Null; Copy-Item $exe.DirectoryName "$entra\app" -Recurse
@'
$ErrorActionPreference = 'Continue'; Copy-Item C:\entra\app C:\app -Recurse; $x = 'C:\app\Lastro.exe'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Ver($nome) {
    foreach ($p in 'personalization-start', 'notifications', 'privacy-general', 'privacy-feedback', 'privacy-speech', 'privacy-speechtyping', 'privacy-activityhistory', 'delivery-optimization', 'gaming-gamemode', 'gaming-gamedvr', 'display-advancedgraphics-default', 'lockscreen', 'taskbar') {
        Start-Process "ms-settings:$p"; Start-Sleep -Milliseconds 3500
        $t = [Windows.Automation.TreeScope]::Descendants; $c = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::IsTogglePatternAvailableProperty, $true)
        $w = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, 'ApplicationFrameWindow')))
        if ($w) { foreach ($e in $w.FindAll($t, $c)) { "$p | $($e.Current.Name) | $($e.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" | Add-Content "C:\sai\$nome.txt" -Encoding utf8 } }
    }
}
# A Área Restrita não traz aplicativos da loja: um de mentira, com o nome de um da lista, serve para provar a remoção
$k = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'; New-Item $k -Force | Out-Null; Set-ItemProperty $k AllowDevelopmentWithoutDevLicense 1 -Type DWord
New-Item -ItemType Directory C:\falso | Out-Null; Copy-Item C:\Windows\System32\notepad.exe C:\falso\a.exe; Add-Type -AssemblyName System.Drawing; $b = New-Object Drawing.Bitmap 150, 150; $b.Save('C:\falso\a.png')
@"
<?xml version="1.0" encoding="utf-8"?><Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:r="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap r"><Identity Name="Microsoft.BingNews" Publisher="CN=Ensaio" Version="1.0.0.0" ProcessorArchitecture="x64"/><Properties><DisplayName>Ensaio</DisplayName><PublisherDisplayName>Ensaio</PublisherDisplayName><Logo>a.png</Logo></Properties><Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies><Resources><Resource Language="en-us"/></Resources><Applications><Application Id="App" Executable="a.exe" EntryPoint="Windows.FullTrustApplication"><uap:VisualElements DisplayName="Ensaio" Description="Ensaio" BackgroundColor="transparent" Square150x150Logo="a.png" Square44x44Logo="a.png"/></Application></Applications><Capabilities><r:Capability Name="runFullTrust"/></Capabilities></Package>
"@.Trim() | Set-Content C:\falso\AppxManifest.xml -Encoding utf8
Add-AppxPackage -Register C:\falso\AppxManifest.xml *> C:\sai\pacote.txt
Ver 'configuracoes-antes'
foreach ($f in 'ligar', 'voltar', 'resto') {
    $p = Start-Process $x "--ensaio-ajustes $f" -RedirectStandardOutput "C:\sai\$f.txt" -RedirectStandardError "C:\sai\$f-erro.txt" -Wait -PassThru
    "$f saiu com $($p.ExitCode)" | Add-Content C:\sai\resumo.txt -Encoding utf8
    if ($f -eq 'ligar') { Ver 'configuracoes-ligado' }
}
'FIM' | Add-Content C:\sai\resumo.txt -Encoding utf8
'@ | Set-Content "$entra\roda.ps1" -Encoding utf8BOM
$liga = 'Networking', 'AudioInput', 'VideoInput', 'ClipboardRedirection', 'PrinterRedirection' | ForEach-Object { "<$_>Disable</$_>" }
@"
<Configuration>$($liga -join '')<MemoryInMB>8192</MemoryInMB><MappedFolders>
<MappedFolder><HostFolder>$entra</HostFolder><SandboxFolder>C:\entra</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
<MappedFolder><HostFolder>$sai</HostFolder><SandboxFolder>C:\sai</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders>
<LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\entra\roda.ps1</Command></LogonCommand></Configuration>
"@ | Set-Content "$Saida\ajustes.wsb" -Encoding utf8
Start-Process "$Saida\ajustes.wsb"
"Aberta. Termina com FIM em $sai\resumo.txt"
