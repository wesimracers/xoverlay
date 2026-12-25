# Throw-away: an invented race in which the engineer talks a lot with the voices of Windows: what does speaking cost, and does anything grow?
param([string]$App, [string]$Meter, [string]$Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Meter = Resolve-Path $Meter; $Out = Resolve-Path $Out
$all = 'relative', 'standings', 'fuel', 'info', 'weather', 'sectors', 'tyres', 'strategy', 'map', 'engineer', 'now', 'alerts', 'radar', 'rpm', 'delta', 'inputs', 'wind'
$on = @{}; foreach ($id in $all) { $on[$id] = @{ on = $true } }
$data = "$Out/demo"; New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true; checkForUpdates = $false }; overlays = $on; engineer = @{ on = $true; warningAccepted = 1; talkLevel = 'talkative'; speakPlace = 'anywhere' }; limits = @{ debug = $true } } | ConvertTo-Json -Depth 9 | Set-Content -Encoding ascii "$data/settings.json"
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--demo', '--no-sound', '--background' -PassThru
Start-Sleep 20
foreach ($minute in 1..11) { & "$Meter/Meter.exe" $p.Id 60 "minute $minute" | Select-Object -First 7 }
& "$Meter/Meter.exe" quit $p.Id
if (-not $p.WaitForExit(15000)) { "had to be stopped"; $p.Kill() }
Get-Content "$data/logs/*.log" | Select-Object -Last 90 | ForEach-Object { "   LOG $($_.Substring(0, [Math]::Min(230, $_.Length)))" }
