# Fotografa o mostrador da barra de tarefas num Windows descartável, com valores inventados. Abre uma janela.
#   pwsh .\tools\bancada\barra.ps1 -Saida <pasta nova>
param([Parameter(Mandatory)][string]$Saida)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path (Split-Path $PSScriptRoot); $Saida = [IO.Path]::GetFullPath($Saida, $PWD.ProviderPath); $entra = "$Saida\entra"; $sai = "$Saida\sai"
if (Test-Path $Saida) { throw 'A pasta de saída precisa ser nova.' }
if ((wsb.exe list | Out-String).Trim()) { throw 'Já há uma Área Restrita aberta. Feche antes.' }
New-Item -ItemType Directory "$entra\dotnet", $sai -Force | Out-Null
& dotnet build "$raiz\src\Lastro.Agent" -c Release --nologo -v q | Out-Null; if ($LASTEXITCODE) { throw 'Não compilou.' }
Copy-Item "$raiz\src\Lastro.Agent\bin\Release\net10.0-windows" "$entra\agente" -Recurse
foreach ($d in 'host', 'shared') { Copy-Item "$env:ProgramFiles\dotnet\$d" "$entra\dotnet" -Recurse }
@'
Copy-Item C:\entra C:\b -Recurse; $env:DOTNET_ROOT = 'C:\b\dotnet'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System;using System.Runtime.InteropServices;public static class J{[DllImport("user32")]public static extern bool SetProcessDPIAware();[DllImport("user32")]public static extern bool SetCursorPos(int x,int y);[DllImport("user32")]public static extern void mouse_event(int f,int x,int y,int d,IntPtr e);[DllImport("user32",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindowW(string c,string t);[DllImport("user32")]public static extern bool IsWindowVisible(IntPtr h);}'
[void][J]::SetProcessDPIAware(); $adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
function Diz($t) { $t | Add-Content C:\sai\resumo.txt -Encoding utf8 }
function Foto($n) {
    $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object Drawing.Bitmap $s.Width, 64; $g = [Drawing.Graphics]::FromImage($b)
    $g.CopyFromScreen(0, $s.Height - 64, 0, 0, $b.Size); $b.Save("C:\sai\$n.png"); Diz "$n visivel=$([J]::IsWindowVisible([J]::FindWindowW('LastroBarra', [NullString]::Value))) tela=$($s.Width)x$($s.Height)"
}
$s = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$p = Start-Process C:\b\agente\Lastro.Agent.exe -ArgumentList '--so-barra', '--inventado' -PassThru; Start-Sleep 8; Foto '1-inicio'
[void][J]::SetCursorPos(500, $s.Height - 20); [J]::mouse_event(2, 0, 0, 0, 0); [J]::mouse_event(4, 0, 0, 0, 0); Start-Sleep -Milliseconds 1500; Foto '2-depois-do-clique-na-barra'
Set-ItemProperty $adv TaskbarAl 0; Start-Sleep 7; Foto '3-alinhada-a-esquerda'
Set-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize SystemUsesLightTheme 1; Start-Sleep 7; Foto '4-clara'
$f = New-Object Windows.Forms.Form; $f.FormBorderStyle = 'None'; $f.Bounds = $s; $f.TopMost = $true; $f.BackColor = 'DarkGreen'; $f.Show(); $f.Activate(); [Windows.Forms.Application]::DoEvents(); Start-Sleep 2; Foto '5-tela-cheia'; $f.Close(); [Windows.Forms.Application]::DoEvents(); Start-Sleep 3; Foto '6-voltou'
$muitas = 1..14 | % { $w = New-Object Windows.Forms.Form; $w.Text = "Janela de exemplo $_"; $w.Show(); $w }; [Windows.Forms.Application]::DoEvents(); Set-ItemProperty $adv TaskbarGlomLevel 2; Start-Sleep 12; Foto '7-barra-cheia'
Stop-Process -Name explorer -Force; Start-Sleep 12; Foto '8-explorer-reiniciado'
$p.Refresh(); Diz "vivo=$(-not $p.HasExited) cpu=$([math]::Round($p.TotalProcessorTime.TotalSeconds, 2)) s memoria=$([math]::Round($p.WorkingSet64 / 1MB)) MB"; Diz 'FIM'
'@ | Set-Content "$entra\roda.ps1" -Encoding utf8BOM
@"
<Configuration><Networking>Disable</Networking><ClipboardRedirection>Disable</ClipboardRedirection><MappedFolders>
<MappedFolder><HostFolder>$entra</HostFolder><SandboxFolder>C:\entra</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
<MappedFolder><HostFolder>$sai</HostFolder><SandboxFolder>C:\sai</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders>
<LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\entra\roda.ps1</Command></LogonCommand></Configuration>
"@ | Set-Content "$Saida\barra.wsb" -Encoding utf8
Start-Process "$Saida\barra.wsb"
