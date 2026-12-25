# Throw-away: what is left after the window was opened and closed often, and after a game was started and closed often?
param([string]$App, [string]$Game, [string]$Meter, [string]$Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Meter = Resolve-Path $Meter; $Out = Resolve-Path $Out
$all = 'relative', 'standings', 'fuel', 'info', 'weather', 'sectors', 'tyres', 'strategy', 'map', 'engineer', 'now', 'alerts', 'radar', 'rpm', 'delta', 'inputs', 'wind', 'chat', 'heart'
$on = @{}; foreach ($id in $all) { $on[$id] = @{ on = $true; seeThrough = $true } }
$data = "$Out/again"; New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true; checkForUpdates = $false }; overlays = $on; engineer = @{ on = $true; warningAccepted = 1 }; limits = @{ debug = $true } } | ConvertTo-Json -Depth 9 | Set-Content -Encoding ascii "$data/settings.json"
$programs = @{ iracing = 'iRacingSim64DX11'; lmu = 'Le Mans Ultimate'; rf2 = 'rFactor2' }
foreach ($kind in $programs.Keys) { Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$($programs[$kind]).exe" -Force }
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound', '--background' -PassThru
Start-Sleep 15
function Look($what) { & "$Meter/Meter.exe" $p.Id 5 $what | Select-Object -First 1 }
Look 'at the start'
foreach ($round in 1..2) { & "$Meter/Meter.exe" openclose $p.Id 80; Start-Sleep 5; Look "window, round $round" }
foreach ($round in 1..3) {
    foreach ($kind in 'iracing', 'lmu', 'rf2', 'iracing', 'lmu', 'rf2', 'iracing', 'lmu', 'rf2') {
        $running = Start-Process "$Game/$($programs[$kind]).exe" -ArgumentList $kind, 'at=1200', 'minutes=22', 'cars=40' -PassThru
        Start-Sleep 8
        $running.Kill(); Start-Sleep 3
    }
    Look "right after round $round"
    # The app cleans up once a minute, when nobody drives and much was used.
    Start-Sleep 65
    Look "a minute later, round $round"
}
& "$Meter/Meter.exe" quit $p.Id
if (-not $p.WaitForExit(15000)) { "had to be stopped"; $p.Kill() }
Select-String -Path "$data/logs/*.log" -Pattern ' error | warn ' | Select-Object -Last 20 | ForEach-Object { "   LOG $($_.Line)" }
