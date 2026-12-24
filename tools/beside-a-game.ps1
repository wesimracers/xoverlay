# Starts a pretend game of each kind and the finished app beside it, takes pictures, and looks at what the app costs.
# powershell tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games
param([string]$App, [string]$Game, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Out = Resolve-Path $Out

function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$Out/$name.png")
}

$failed = @()
foreach ($kind in @(@('iracing', 'iRacingSim64DX11'), @('lmu', 'Le Mans Ultimate'))) {
    $name, $program = $kind
    $data = "$Out/$name"
    New-Item -ItemType Directory -Force $data | Out-Null
    $on = @{}
    foreach ($id in 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer') { $on[$id] = @{ on = $true } }
    @{ general = @{ firstRunDone = $true; startHidden = $true }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
    Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
    $running = Start-Process "$Game/$program.exe" -ArgumentList $name, 'at=1200', 'minutes=5', "log=$data/game.txt" -PassThru
    Start-Sleep 5
    $p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background' -PassThru
    Start-Sleep 12
    Shot "$name-early"
    $p.Refresh(); $before = $p.TotalProcessorTime; Start-Sleep 15; $p.Refresh()
    if ($p.HasExited) { $failed += "${name}: the app has ended with $($p.ExitCode)"; $running.Kill(); continue }
    $cost = '{0}: processor {1:F2} % of the whole PC, private memory {2:F1} MB, {3} threads, {4} handles' -f $name, (($p.TotalProcessorTime - $before).TotalSeconds / 15 / [Environment]::ProcessorCount * 100), ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, $p.HandleCount
    $cost | Tee-Object -Append "$Out/cost.txt"
    Shot $name
    Start-Sleep 125
    Shot "$name-late"
    $p.Refresh(); $before = $p.TotalProcessorTime; Start-Sleep 15; $p.Refresh()
    '{0} late: processor {1:F2} % of the whole PC, private memory {2:F1} MB' -f $name, (($p.TotalProcessorTime - $before).TotalSeconds / 15 / [Environment]::ProcessorCount * 100), ($p.PrivateMemorySize64 / 1MB) | Tee-Object -Append "$Out/cost.txt"
    $running.Kill()
    Start-Sleep 5
    $p.Refresh()
    if ($p.HasExited) { $failed += "${name}: the app has ended together with the game" } else { Stop-Process $p; $p.WaitForExit() }
    $log = Get-Content "$data/logs/*.log"
    $log
    if (-not ($log -match 'connected to')) { $failed += "${name}: the app did not find the game" }
    if ($log -match ' error ') { $failed += "${name}: there are errors in the log" }
}
if ($failed) { $failed | ForEach-Object { Write-Output "PROBLEM $_" }; exit 1 }
