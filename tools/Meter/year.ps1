# Throw-away: the app after a year of racing: 1500 sessions and 180 tracks with a car.
param([string]$App, [string]$Game, [string]$Meter, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Meter = Resolve-Path $Meter; $Out = Resolve-Path $Out
$data = "$Out/year"
New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true; checkForUpdates = $false }; engineer = @{ on = $true; warningAccepted = 1 } } | ConvertTo-Json -Depth 9 | Set-Content -Encoding ascii "$data/settings.json"
# One session as a pattern.
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'at=600', 'minutes=22', 'speed=10', 'cars=64' -PassThru
Start-Sleep 4
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound', '--background' -PassThru
Start-Sleep 60
$running.Kill(); Start-Sleep 5
& "$Meter/Meter.exe" quit $p.Id; if (-not $p.WaitForExit(15000)) { $p.Kill() }
$pattern = Get-ChildItem "$data/history/*.json" | Select-Object -First 1
$text = [IO.File]::ReadAllText($pattern.FullName); $id = $pattern.BaseName
"one session: {0:F1} KB, knowledge {1:F1} KB in {2} files" -f ($pattern.Length / 1KB), ((Get-ChildItem "$data/knowledge" -Recurse -File | Measure-Object Length -Sum).Sum / 1KB), (Get-ChildItem "$data/knowledge" -Recurse -File).Count
$day = Get-Date '2026-12-24 20:00'
foreach ($i in 1..1500) {
    $at = $day.AddHours(-5.7 * $i); $new = $at.ToString('yyMMdd-HHmmss')
    [IO.File]::WriteAllText("$data/history/$new.json", $text.Replace($id, $new).Replace('"iracing-71234567-0"', "`"iracing-$(60000000 + $i)-0`"") -replace '"At": "[^"]+"', "`"At`": `"$($at.ToString('yyyy-MM-ddTHH:mm:ss'))+00:00`"")
}
$place = Get-ChildItem "$data/knowledge/iracing" -Directory | Where-Object Name -match '^iracing-' | Select-Object -First 1
foreach ($i in 1..180) { Copy-Item $place.FullName "$data/knowledge/iracing/iracing-$(2000 + $i)" -Recurse }
"history {0} files, knowledge {1:F1} MB in {2} files" -f (Get-ChildItem "$data/history").Count, ((Get-ChildItem "$data/knowledge" -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), (Get-ChildItem "$data/knowledge" -Recurse -File).Count
& "$Meter/Meter.exe" start $App $data 4
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 20
& "$Meter/Meter.exe" $p.Id 10 'home'
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
$window = $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window'))
foreach ($page in 'Races', 'After the race', 'Setup', 'Target lap', 'Overlays', 'Buttons', 'Engineer') {
    $item = $window.FindFirst('Descendants', (Having $its::NameProperty $page))
    if (-not $item) { "no page $page"; continue }
    $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep 6
    $hand = Start-Process "$Meter/Meter.exe" -ArgumentList 'wiggle', '12' -PassThru -WindowStyle Hidden; Start-Sleep 1
    & "$Meter/Meter.exe" $p.Id 9 "mouse over $page" | Select-Object -First 3
    $hand.WaitForExit()
}
Start-Sleep 5
& "$Meter/Meter.exe" $p.Id 10 'after all pages' | Select-Object -First 1
& "$Meter/Meter.exe" quit $p.Id
if (-not $p.WaitForExit(15000)) { $p.Kill() }
Select-String -Path "$data/logs/*.log" -Pattern ' error | warn ' | Select-Object -Last 10 | ForEach-Object { "   LOG $($_.Line)" }
