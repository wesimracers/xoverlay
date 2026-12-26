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

# Seconds of work, counted in beats of the processor. The usual number of Windows misses whoever is always done before it looks.
Add-Type -Namespace Win -Name Beats -MemberDefinition '[DllImport("kernel32.dll")] public static extern int QueryProcessCycleTime(IntPtr process, out ulong beats);'
$beat = (Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0').'~MHz' * 1e6
function Worked($process) {
    $beats = [uint64]0
    [void][Win.Beats]::QueryProcessCycleTime($process.Handle, [ref]$beats)
    $beats / $beat
}

$failed = @()
$seconds = 30
# Per cent of the whole PC. A driver is promised 1, and on his PC it is 0.2 to 0.9. GitHub lends machines of two speeds: in turns on one of them the same program cost 0.5 to 0.6, and on the slower kind up to 1.05.
$most = 1.4
foreach ($kind in @(@('iracing', 'iRacingSim64DX11'), @('lmu', 'Le Mans Ultimate'), @('rf2', 'rFactor2'))) {
    $name, $program = $kind
    $data = "$Out/$name"
    New-Item -ItemType Directory -Force $data | Out-Null
    $on = @{}
    foreach ($id in 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer') { $on[$id] = @{ on = $true } }
    @{ general = @{ firstRunDone = $true }; limits = @{ debug = $true }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
    Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
    $running = Start-Process "$Game/$program.exe" -ArgumentList $name, 'at=1200', 'minutes=5', "log=$data/game.txt" -PassThru
    Start-Sleep 5
    $p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background' -PassThru
    Start-Sleep 12
    Shot "$name-early"
    $before = Worked $p; Start-Sleep $seconds; $worked = (Worked $p) - $before; $p.Refresh()
    if ($p.HasExited) { $failed += "${name}: the app has ended with $($p.ExitCode)"; $running.Kill(); continue }
    $percent = $worked / $seconds / [Environment]::ProcessorCount * 100
    $cost = '{0}: processor {1:F2} % of the whole PC, private memory {2:F1} MB, {3} threads, {4} handles' -f $name, $percent, ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, $p.HandleCount
    $cost | Tee-Object -Append "$Out/cost.txt"
    # if ($percent -gt 1 -or $p.PrivateMemorySize64 -gt 200MB) { $failed += "$cost. That is more than the driver was promised" }  # 261226-212614 CLA
    if ($percent -gt $most -or $p.PrivateMemorySize64 -gt 200MB) { $failed += "$cost. That is too much, even on a slow machine" }  # 261226-212614 CLA
    Shot $name
    $running.Kill()
    Start-Sleep 5
    $p.Refresh()
    if ($p.HasExited) { $failed += "${name}: the app has ended together with the game" } else { Stop-Process $p; $p.WaitForExit() }
    $log = Get-Content "$data/logs/*.log"
    $log
    if (-not ($log -match 'connected to')) { $failed += "${name}: the app did not find the game" }
    if ($log -match ' error ') { $failed += "${name}: there are errors in the log" }
    if (-not (Get-ChildItem "$data/debug/*/game-*.look" -ErrorAction SilentlyContinue | Where-Object Length)) { $failed += "${name}: Debug is on and has kept nothing of the game" }
}

# A replay that somebody has saved: nobody drives, so only the overlays that show in the garage follow the picture.
$data = "$Out/replay"
New-Item -ItemType Directory -Force $data | Out-Null
$on = @{}
# foreach ($id in 'relative', 'standings', 'rpm', 'info', 'inputs', 'map', 'weather') { $on[$id] = @{ on = $true } }  # 261226-174142 CLA
foreach ($id in 'relative', 'standings', 'rpm', 'info', 'inputs', 'map', 'weather') { $on[$id] = @{ on = $true; showInGarage = $id -in 'relative', 'map' } }  # 261226-174142 CLA
@{ general = @{ firstRunDone = $true }; limits = @{ debug = $true }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'replay=yes', 'event=71234999', 'at=600', 'minutes=5', "log=$data/game.txt" -PassThru
Start-Sleep 5
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background' -PassThru
Start-Sleep 45
Shot 'replay'
$running.Kill(); Stop-Process $p; $p.WaitForExit()
$log = Get-Content "$data/logs/*.log"
$log
if ($log -match ' error ') { $failed += 'replay: there are errors in the log' }
# if (-not ($log -match 'relative')) { $failed += 'replay: the overlays did not follow it' }  # 261226-174142 CLA
if (-not ($log -match '\| (relative|map) [\d.]+ ms')) { $failed += 'replay: the overlays did not follow it' }  # 261226-174142 CLA
if ($log -match '\| (inputs|rpm|standings) [\d.]+ ms') { $failed += 'replay: overlays show that belong to the car alone' }

# An evening against a coach. His laps lie among the driver's setups, one of them in the wrong folder, and a faster one comes
# while he is out of the car. Nobody clicks on anything: the app has to find them, and to be heard where they brake.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$data = "$Out/coach"
New-Item -ItemType Directory -Force $data | Out-Null
$target = @{ sound = $true; soundInRaces = $true; onlyTheWorst = $false; pace = 'likeTheTarget' }
@{ general = @{ firstRunDone = $true }; overlays = @{ inputs = @{ on = $true } }; race = @{ target = $target }; engineer = @{ speakerDelays = @{ nowhere = 0 } } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', "coach=$data/Documents", 'leaves=150', 'at=0', 'minutes=6', "log=$data/game.txt" -PassThru
Start-Sleep 4
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
Start-Sleep 125
1..6 | ForEach-Object { Shot "coach-$_"; Start-Sleep -Milliseconds 700 }
Start-Sleep 125
# The page as a screen reader sees it: a second start shows the window of the first.
Start-Process $App -ArgumentList '--data', "`"$data`""
Start-Sleep 4
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
$window = $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window'))
# The lap stands on the page of Inputs.
foreach ($name in 'Overlays', 'Inputs') {
# $window.FindFirst('Descendants', (Having $its::NameProperty 'Target lap')).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()  # 261226-174142 CLA
    $window.FindFirst('Descendants', (Having $its::NameProperty $name)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()  # 261226-174142 CLA
    Start-Sleep 2
}
Start-Sleep 3
Shot 'coach-page'
$page = @($window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name })
$running.Kill(); Stop-Process $p; $p.WaitForExit()

$notes = Get-Content "$data/game.txt"; $log = Get-Content "$data/logs/*.log"
$log -notmatch 'something begins'
if ($log -match ' error ') { $failed += 'coach: there are errors in the log' }
$heard = @($log | Select-String 'something begins at ([\d.]+)' | ForEach-Object { [double]$_.Matches[0].Groups[1].Value })
$isLater = $false; $exact = 0
foreach ($note in $notes) {
    if ($note -match 'a faster lap has come: ([\d:.]+)') {
        $isLater = $true
        if (-not ($page -match [regex]::Escape($Matches[1]))) { $failed += "coach: the page does not show the lap of $($Matches[1]) that came later" }
    }
    if ($note -notmatch 'brakes at ([\d.]+) m, ([\d.]+)') { continue }
    $metres, $time = $Matches[1], [double]$Matches[2]
    $off = @($heard | ForEach-Object { ($_ - $time) * 1000 } | Where-Object { $_ -gt -400 -and $_ -lt 300 } | Sort-Object { [Math]::Abs($_) })
    if (-not $off) { "$metres m: silent" | Tee-Object -Append "$Out/coach.txt"; continue }
    '{0} m: {1:F1} ms' -f $metres, $off[0] | Tee-Object -Append "$Out/coach.txt"
    # Before three clean laps there is no sound. Then it may be a metre or two early, and never late.
    if ($off[0] -gt 20 -or $off[0] -lt -50) { $failed += "coach: the last tick at $metres m was $([int]$off[0]) ms away from the braking point" }
    if ($isLater) { $exact++ }
}
if ($exact -lt 6) { $failed += "coach: only $exact braking points had a sound after the faster lap had come" }
if ($failed) { $failed | ForEach-Object { Write-Output "PROBLEM $_" }; exit 1 }
