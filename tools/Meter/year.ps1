# Throw-away: the app after a year of racing: 1500 sessions and 180 tracks with a car.
param([string]$App, [string]$Game, [string]$Meter, [string]$Out, [string]$Pattern)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Meter = Resolve-Path $Meter; $Out = Resolve-Path $Out; $Pattern = Resolve-Path $Pattern
$all = 'relative', 'standings', 'fuel', 'info', 'weather', 'sectors', 'tyres', 'strategy', 'map', 'engineer', 'now', 'alerts', 'radar', 'rpm', 'delta', 'inputs', 'wind', 'chat', 'heart'
$on = @{}; foreach ($id in $all) { $on[$id] = @{ on = $true } }
$settings = @{ general = @{ firstRunDone = $true; checkForUpdates = $false }; overlays = $on; engineer = @{ on = $true; warningAccepted = 1 }; limits = @{ debug = $true } } | ConvertTo-Json -Depth 9
$data = "$Out/year"; $fresh = "$Out/fresh"
New-Item -ItemType Directory -Force $data, $fresh, "$data/history", "$data/recordings", "$data/summaries" | Out-Null
$settings | Set-Content -Encoding ascii "$data/settings.json"; $settings | Set-Content -Encoding ascii "$fresh/settings.json"
$text = [IO.File]::ReadAllText("$Pattern/session.json"); $id = '261225-040609'
$day = (Get-Date).AddHours(-3)
foreach ($i in 1..1500) {
    $at = $day.AddHours(-5.7 * $i); $new = $at.ToString('yyMMdd-HHmmss')
    $one = $text.Replace($id, $new).Replace('"iracing-71234567-0"', "`"iracing-$(60000000 + $i)-0`"")
    $one = $one -replace '"At": "[^"]+"', ('"At": "' + $at.ToString('yyyy-MM-ddTHH:mm:ss') + '+00:00"')
    [IO.File]::WriteAllText("$data/history/$new.json", $one)
}
Copy-Item "$Pattern/knowledge" "$data/knowledge" -Recurse
foreach ($i in 1..180) { Copy-Item "$data/knowledge/iracing/iracing-900" "$data/knowledge/iracing/iracing-$(2000 + $i)" -Recurse }
"history {0} files, knowledge {1:F1} MB in {2} files" -f (Get-ChildItem "$data/history").Count, ((Get-ChildItem "$data/knowledge" -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), (Get-ChildItem "$data/knowledge" -Recurse -File).Count
"--- start of a fresh app"; & "$Meter/Meter.exe" start $App $fresh 4
"--- start after a year"; & "$Meter/Meter.exe" start $App $data 4
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
foreach ($which in $fresh, $data) {
    "=== $(Split-Path $which -Leaf)"
    $p = Start-Process $App -ArgumentList '--data', "`"$which`"", '--no-sound' -PassThru
    Start-Sleep 20
    & "$Meter/Meter.exe" $p.Id 10 'home' | Select-Object -First 4
    $window = $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window'))
    foreach ($page in 'Races', 'After the race', 'Setup', 'Target lap', 'Before the race', 'Quiet', 'Help and updates') {
        $item = $window.FindFirst('Descendants', (Having $its::NameProperty $page))
        if (-not $item) { "no page $page"; continue }
        $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep 5
        $hand = Start-Process "$Meter/Meter.exe" -ArgumentList 'wiggle', '10' -PassThru -WindowStyle Hidden; Start-Sleep 1
        & "$Meter/Meter.exe" $p.Id 7 "mouse over $page" | Select-Object -First 2
        $hand.WaitForExit()
    }
    Start-Sleep 5
    & "$Meter/Meter.exe" $p.Id 10 'after all pages' | Select-Object -First 1
    & "$Meter/Meter.exe" quit $p.Id
    if (-not $p.WaitForExit(15000)) { $p.Kill() }
    Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
    $running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'at=1200', 'minutes=22', 'cars=64' -PassThru
    Start-Sleep 5
    $p = Start-Process $App -ArgumentList '--data', "`"$which`"", '--no-sound', '--background' -PassThru
    Start-Sleep 40
    & "$Meter/Meter.exe" $p.Id 40 'in a race' | Select-Object -First 4
    $running.Kill()
    & "$Meter/Meter.exe" quit $p.Id
    if (-not $p.WaitForExit(15000)) { $p.Kill() }
    Start-Sleep 2
    Select-String -Path "$which/logs/*.log" -Pattern ' error | warn | costs' | Select-Object -Last 12 | ForEach-Object { "   LOG $($_.Line)" }
}
