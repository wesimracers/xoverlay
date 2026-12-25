# Throw-away: starts a pretend game and the app beside it, and measures the app for a minute.
param([string]$App, [string]$Game, [string]$Meter, [string]$Out, [string]$Scenes, [int]$Settle = 40, [int]$Seconds = 60, [string]$Profile = '', [int]$Lines = 14)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Meter = Resolve-Path $Meter; $Out = Resolve-Path $Out
$programs = @{ iracing = 'iRacingSim64DX11'; lmu = 'Le Mans Ultimate'; rf2 = 'rFactor2' }
$all = 'relative', 'standings', 'fuel', 'info', 'weather', 'sectors', 'tyres', 'strategy', 'map', 'engineer', 'now', 'alerts', 'radar', 'rpm', 'delta', 'inputs', 'wind', 'chat', 'heart'

function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$Out/$name.png")
}

# How long the start takes, with settings that are there already.
if ($Scenes -match 'start') {
    New-Item -ItemType Directory -Force "$Out/start" | Out-Null
    @{ general = @{ firstRunDone = $true; checkForUpdates = $false } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$Out/start/settings.json"
    & "$Meter/Meter.exe" start $App "$Out/start" 10
}
if ($Scenes -match 'busystart') {
    "--- beside a processor that is full"
    $burner = Start-Process "$Meter/Meter.exe" -ArgumentList 'burn', '8', '200' -PassThru -WindowStyle Hidden; Start-Sleep 3
    & "$Meter/Meter.exe" start $App "$Out/start" 6
    $burner.Kill()
}
# scene = kind:cars:what[:page]    what = all | off | open | nogame-all | nogame-off | nogame-open
foreach ($scene in $Scenes.Split(',')) {
    if ($scene -match 'start') { continue }
    $kind, $cars, $what = $scene.Split(':')
    $label = $scene.Replace(':', '-')
    $data = "$Out/$label"
    New-Item -ItemType Directory -Force $data | Out-Null
    $isOff = $what -match 'off'
    $on = @{}
    foreach ($id in $all) { $on[$id] = @{ on = -not $isOff } }
    if ($what -match 'glass') { foreach ($id in $all) { $on[$id].seeThrough = $true } }
    $settings = @{ general = @{ firstRunDone = $true; startHidden = $true; checkForUpdates = -not $isOff }; overlays = $on
        engineer = @{ on = -not $isOff; warningAccepted = 1; talkLevel = 'talkative' }
        recording = @{ on = -not $isOff }; shield = @{ on = -not $isOff }; buttons = @{ on = -not $isOff }; limits = @{ debug = $true } }
    if ($isOff) { $settings.setupLab = @{ telemetry = 'never'; checkManuals = $false; summaries = $false } }
    if ($what -match 'cpulimit') { $settings.limits.maxCpuPercent = 0.1 }
    if ($what -match 'memlimit') { $settings.limits.maxMemoryMb = 20 }
    if ($what -match 'mouse') { $settings.buttons.profiles = @(@{ name = 'Default'; mappings = @(@{ input = 'Mouse:X1'; action = @{ kind = 'App'; command = 'mark' } }) }) }
    if ($what -match 'web') { $settings.stream = @{ garageCover = $true; page = @{ on = $true; overlays = @{ standings = @{ on = $true }; relative = @{ on = $true }; map = @{ on = $true }; inputs = @{ on = $true }; info = @{ on = $true }; delta = @{ on = $true } } } } }
    $pads = $null
    if ($what -match 'pads(\d+)x(\d+)') {
        $settings.buttons.profiles = @(@{ name = 'Default'; mappings = @(@{ input = 'Joy:*:Button 2'; action = @{ kind = 'SendKeys'; keys = 'F13' } }) })
        $pads = Start-Process "$Meter/../pad/Pad.exe" -ArgumentList $Matches[1], $Matches[2], '1200' -PassThru -WindowStyle Hidden
        Start-Sleep 3
        if ($pads.HasExited) { "the pretend controllers have ended with $($pads.ExitCode)" }
    }
    $patience = if ($what -match "wait") { 210 } else { $Settle }
    $speed = if ($what -match 'long') { 10 } else { 1 }
    $settings | ConvertTo-Json -Depth 9 | Set-Content -Encoding ascii "$data/settings.json"
    $running = $null
    if ($kind -ne 'none') {
        $program = $programs[$kind]
        Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
        $running = Start-Process "$Game/$program.exe" -ArgumentList $kind, 'at=1200', 'minutes=22', "speed=$speed", "cars=$cars", "log=$data/game.txt" -PassThru
        Start-Sleep 5
    }
    $arguments = @('--data', "`"$data`"", '--no-sound')
    if ($what -notmatch 'open') { $arguments += '--background' }
    # Clean-ups eight times as often as in the finished program, to see many of them in a short time.
    if ($what -match 'gcoften') { $env:DOTNET_GCgen0MaxBudget = 'A0000' } else { Remove-Item env:DOTNET_GCgen0MaxBudget -ErrorAction Ignore }
    if ($what -match 'twocores') {
        # Everything on two cores, as on an old PC.
        if ($running) { $running.ProcessorAffinity = 3 }
        & cmd /c start '""' /affinity 3 "$App" @arguments
        Start-Sleep 2; $p = Get-Process wesimracers | Sort-Object StartTime | Select-Object -Last 1
    }
    else { $p = Start-Process $App -ArgumentList $arguments -PassThru }
    Remove-Item env:DOTNET_GCgen0MaxBudget -ErrorAction Ignore
    Start-Sleep $patience
    $p.Refresh()
    if ($p.HasExited) { "$label : THE APP HAS ENDED with $($p.ExitCode)"; if ($running) { $running.Kill() }; continue }
    if ($what -match 'small') { & "$Meter/Meter.exe" minimize $p.Id; Start-Sleep 2 }
    if ($what -match 'mouse') { & "$Meter/Meter.exe" mouse 40 'on a free processor' }
    $burner = $null
    if ($what -match 'burn(\d*)') { $threads = if ($Matches[1]) { $Matches[1] } else { '4' }; $burner = Start-Process "$Meter/Meter.exe" -ArgumentList 'burn', $threads, '900' -PassThru -WindowStyle Hidden; if ($what -match 'twocores') { $burner.ProcessorAffinity = 3 }; Start-Sleep 3 }
    $hand = $null
    if ($what -match 'move') { $hand = Start-Process "$Meter/Meter.exe" -ArgumentList 'wiggle', "$($Seconds + 5)" -PassThru -WindowStyle Hidden; Start-Sleep 2 }
    $viewer = $null
    if ($what -match 'web') { $viewer = Start-Process "$Meter/Meter.exe" -ArgumentList 'web', '"garage-cover;overlay/standings;overlay/relative;overlay/map;overlay/inputs;overlay/info;overlay/delta"', "$($Seconds + 5)" -PassThru -NoNewWindow -RedirectStandardOutput "$data/web.txt"; Start-Sleep 2 }
    if ($what -match 'long') { & "$Meter/Meter.exe" $p.Id 480 $label detail } else { & "$Meter/Meter.exe" $p.Id $Seconds $label }
    if ($viewer) { $viewer.WaitForExit(20000) | Out-Null; Get-Content "$data/web.txt" }
    if ($what -match 'mouse' -and $burner) { & "$Meter/Meter.exe" mouse 100 'on a full processor' }
    if ($burner) { $burner.Kill() }
    if ($Profile) { & "$Meter/Meter.exe" profile $p.Id 40 $Profile "$Out/$label-profile.txt" 8 }
    $dwm = Get-Process dwm | Sort-Object TotalProcessorTime | Select-Object -Last 1
    $before = $dwm.TotalProcessorTime; Start-Sleep 10; $dwm.Refresh()
    "   dwm {0:F1} ms/s" -f (($dwm.TotalProcessorTime - $before).TotalMilliseconds / 10)
    Shot $label
    if ($running) { $running.Kill() }
    if ($pads) { $pads.Kill() }
    $window = Start-Process $App -ArgumentList '--hello' -PassThru; $window.WaitForExit()
    # Ends as when Windows shuts down: the last report is written then.
    & "$Meter/Meter.exe" quit $p.Id
    if (-not $p.WaitForExit(15000)) { "$label : had to be stopped"; $p.Kill() }
    Start-Sleep 1
    Select-String -Path "$data/logs/*.log" -Pattern ' error | warn | cost|PROBE|controller' | Select-Object -Last $Lines | ForEach-Object { "   LOG $($_.Line)" }
    if (Test-Path "$data/recordings") { '   recording {0:F0} KB' -f ((Get-ChildItem "$data/recordings" -Recurse -File | Measure-Object Length -Sum).Sum / 1KB) }
}
