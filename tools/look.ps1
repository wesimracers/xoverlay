param([string]$App, [string]$Game, [string]$Out, [string]$Kind = 'iracing', [string]$Program = 'iRacingSim64DX11', [int]$At = 2560, [int]$Shots = 36)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Out = Resolve-Path $Out
$data = "$Out/data"; New-Item -ItemType Directory -Force $data | Out-Null
$on = @{}
foreach ($id in 'relative', 'rpm', 'delta', 'inputs', 'now', 'alerts', 'radar', 'wind') { $on[$id] = @{ on = $true } }
@{ general = @{ firstRunDone = $true; startHidden = $true }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$Program.exe" -Force
$running = Start-Process "$Game/$Program.exe" -ArgumentList $Kind, "at=$At", 'minutes=5', "log=$data/game.txt" -PassThru
Start-Sleep 4
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background' -PassThru
Start-Sleep 10
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
for ($i = 0; $i -lt $Shots; $i++) {
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save(("$Out/{0}-{1:d2}.png" -f $Kind, $i)); $picture.Dispose()
    Start-Sleep -Milliseconds 2800
}
$p.Refresh(); if ($p.HasExited) { "PROBLEM the app has ended with $($p.ExitCode)" } else { Stop-Process $p; $p.WaitForExit() }
$running.Kill()
"screen $($b.Width) x $($b.Height)"
Get-Content "$data/logs/*.log" | Select-Object -Last 15
Remove-Item -Recurse -Force $data
