# Throw-away: does the app disturb a heavy game? The same game without it, beside the app as it was, and beside the app as it is now.
param([string]$Old, [string]$New, [string]$Game, [string]$Meter, [string]$Out, [string]$Kind = 'lmu', [int]$Cars = 64, [int]$Seconds = 60)
$ErrorActionPreference = 'Stop'
$Game = Resolve-Path $Game; $Meter = Resolve-Path $Meter
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = Resolve-Path $Out
$programs = @{ iracing = 'iRacingSim64DX11'; lmu = 'Le Mans Ultimate'; rf2 = 'rFactor2' }
$all = 'relative', 'standings', 'fuel', 'info', 'weather', 'sectors', 'tyres', 'strategy', 'map', 'engineer', 'now', 'alerts', 'radar', 'rpm', 'delta', 'inputs', 'wind', 'chat', 'heart'
$on = @{}; foreach ($id in $all) { $on[$id] = @{ on = $true } }
$settings = @{ general = @{ firstRunDone = $true; startHidden = $true }; overlays = $on; engineer = @{ on = $true; warningAccepted = 1; talkLevel = 'talkative' }; limits = @{ debug = $true } }
$loads = @(@(4, 13), @(4, 15), @(8, 9))
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$($programs[$Kind]).exe" -Force
foreach ($round in 1..3) {
    foreach ($which in 'none', 'old', 'new') {
        $data = "$Out/$Kind-$which-$round"
        New-Item -ItemType Directory -Force $data | Out-Null
        $settings | ConvertTo-Json -Depth 9 | Set-Content -Encoding ascii "$data/settings.json"
        $running = Start-Process "$Game/$($programs[$Kind]).exe" -ArgumentList $Kind, 'at=1200', 'minutes=22', "cars=$Cars", "log=$data/game.txt" -PassThru
        Start-Sleep 4
        $p = $null
        if ($which -ne 'none') { $exe = if ($which -eq 'old') { $Old } else { $New }; $p = Start-Process (Resolve-Path $exe) -ArgumentList '--data', "`"$data`"", '--no-sound', '--background' -PassThru; Start-Sleep 25 }
        foreach ($load in $loads) { & "$Meter/Meter.exe" game $load[0] $load[1] $Seconds "$Kind $which $round" $(if ($p) { $p.Id } else { 0 }) }
        if ($p) {
            & "$Meter/Meter.exe" quit $p.Id
            if (-not $p.WaitForExit(15000)) { $p.Kill() }
            Select-String -Path "$data/logs/*.log" -Pattern ' costs' | ForEach-Object { if ($_.Line -match '(\d\d:\d\d:\d\d).*?([\d.]+) % processor.*? (\d+) frames, longest step ([\d.]+) ms.*clean-ups ([\d.]+) ms') { "      $($Matches[1]) processor $($Matches[2]) frames $($Matches[3]) longest $($Matches[4]) clean-ups $($Matches[5])" } }
        }
        $running.Kill()
        Start-Sleep 2
    }
}
