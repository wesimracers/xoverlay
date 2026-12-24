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
foreach ($kind in @(@('iracing', 'iRacingSim64DX11'), @('lmu', 'Le Mans Ultimate'), @('rf2', 'rFactor2'))) {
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
    $running.Kill()
    Start-Sleep 5
    $p.Refresh()
    if ($p.HasExited) { $failed += "${name}: the app has ended together with the game" } else { Stop-Process $p; $p.WaitForExit() }
    $log = Get-Content "$data/logs/*.log"
    $log
    if (-not ($log -match 'connected to')) { $failed += "${name}: the app did not find the game" }
    if ($log -match ' error ') { $failed += "${name}: there are errors in the log" }
}

# An evening against a coach. His laps lie among the driver's setups, one of them in the wrong folder, and a faster one comes
# while he is out of the car. Nobody clicks on anything: the app has to find them, and to be heard where they brake.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$data = "$Out/coach"
New-Item -ItemType Directory -Force $data | Out-Null
$target = @{ sound = $true; soundInRaces = $true; soundDelay = 0; onlyTheWorst = $false; pace = 'likeTheTarget' }
@{ general = @{ firstRunDone = $true; startHidden = $true }; overlays = @{ inputs = @{ on = $true } }; race = @{ target = $target } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$leaves = 130
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', "coach=$data/Documents", "leaves=$leaves", 'at=0', 'minutes=6', "log=$data/game.txt" -PassThru
Start-Sleep 4
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
Start-Sleep 100
1..6 | ForEach-Object { Shot "coach-$_"; Start-Sleep -Milliseconds 700 }
Start-Sleep 150
Shot 'coach-later'
# The page as a screen reader sees it: a second start shows the window of the first.
Start-Process $App -ArgumentList '--data', "`"$data`""
Start-Sleep 4
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
$window = $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.host'))
$window.FindFirst('Descendants', (Having $its::NameProperty 'Target lap')).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep 3
Shot 'coach-page'
$page = @($window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name })
$page | Set-Content -Encoding utf8 "$data/page.txt"
$running.Kill(); Stop-Process $p; $p.WaitForExit()

$notes = Get-Content "$data/game.txt"; $log = Get-Content "$data/logs/*.log"
$notes; $log
if ($log -match ' error ') { $failed += 'coach: there are errors in the log' }
$faster = [regex]::Match(($notes -match 'a faster lap has come'), '[\d:.]+$').Value
if (-not ($page -match [regex]::Escape($faster))) { $failed += "coach: the page does not show the lap of $faster that came later" }
$heard = @($log | Select-String 'something begins at ([\d.]+)' | ForEach-Object { [double]$_.Matches[0].Groups[1].Value })
$places = @($notes | Select-String 'brakes at ([\d.]+) m, ([\d.]+)' | ForEach-Object { [pscustomobject]@{ Metres = $_.Matches[0].Groups[1].Value; Time = [double]$_.Matches[0].Groups[2].Value } })
$late = @()
foreach ($place in $places) {
    $near = @($heard | ForEach-Object { ($_ - $place.Time) * 1000 } | Sort-Object { [Math]::Abs($_) })
    # A countdown has three ticks before the last one.
    $before = @($heard | Where-Object { $_ -lt $place.Time - 0.1 -and $_ -gt $place.Time - 1.5 }).Count
    if ($near.Count -eq 0 -or [Math]::Abs($near[0]) -gt 300) { "  $($place.Metres) m: silent" | Tee-Object -Append "$Out/coach.txt"; continue }
    '  {0} m: {1:F1} ms, {2} ticks before it' -f $place.Metres, $near[0], $before | Tee-Object -Append "$Out/coach.txt"
    $late += [Math]::Abs($near[0])
}
if ($late.Count -lt 16) { $failed += "coach: only $($late.Count) of $($places.Count) braking points had a sound" }
if (@($late | Where-Object { $_ -gt 20 }).Count) { $failed += 'coach: some ticks were more than 20 ms away from the braking point' }
if ($failed) { $failed | ForEach-Object { Write-Output "PROBLEM $_" }; exit 1 }
