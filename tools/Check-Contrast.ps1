function Get-Luminance([string]$HexColor) {
    $value = 0.0
    foreach ($i in 0..2) {
        $x = [Convert]::ToInt32($HexColor.Substring(2*$i,2),16)/255.0
        $linear = if ($x -le 0.04045) { $x/12.92 } else { [math]::Pow(($x+0.055)/1.055,2.4) }
        $value += $linear * @(0.2126,0.7152,0.0722)[$i]
    }
    return $value + 0.05
}
$source = Get-Content (Join-Path $PSScriptRoot '../src/Lastro.App/App.cs') -Raw
$palette = [regex]::Matches($source,'\("(\w+)", "#([\dA-F]{6})", "#([\dA-F]{6})"\)')
$failed = 0
foreach ($mode in 2,3) {
    $light = @{}
    foreach ($entry in $palette) { $light[$entry.Groups[1].Value] = Get-Luminance $entry.Groups[$mode].Value }
    foreach ($ink in 'Ink','Ink2','Acc','Warn','Crit','Down','Up','S1','S2','S3','S4','S5','S6','Idle','Focus','Ctl') {
        $min = if ($ink -in 'Idle','Focus','Ctl') { 3 } else { 4.5 }
        $backgrounds = if ($ink -like 'S?') { 'Plot','Sel','Hover' } else { 'Plot','Back' }
        foreach ($bg in $backgrounds) {
            if (!$light[$ink] -or !$light[$bg]) { throw "Cor ausente: $ink / $bg" }
            $ratio = [math]::Max($light[$ink],$light[$bg])/[math]::Min($light[$ink],$light[$bg])
            if ($ratio -lt $min) { $failed++; "tema $mode $ink/$bg $([math]::Round($ratio,2))" }
        }
    }
}
if ($failed) { throw "$failed combinações abaixo do mínimo" }
"Contraste aprovado nos dois temas para os pares verificados."

