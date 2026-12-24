set -o pipefail
mkdir -p out
cat > trial.ps1 <<'PS1'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes, Microsoft.VisualBasic
$A = [System.Windows.Automation.AutomationElement]
$out = "$PWD/out"; $data = "$out/data"
New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true; startHidden = $false }; stream = @{ door = $true; phone = @{ on = $true } }; buttons = @{ profiles = @(@{ name = 'Default'; mappings = @(@{ input = 'Key:F13'; action = @{ kind = 'launch'; path = 'notepad.exe' } }) }) } } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$data/settings.json"

function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$out/$name.png")
}
function Say($text) { Write-Output "TRIAL $text" }
function Press($keys, $times = 1) { for ($i = 0; $i -lt $times; $i++) { [System.Windows.Forms.SendKeys]::SendWait($keys); Start-Sleep -Milliseconds 150 } }
function Now() { try { $f = $A::FocusedElement; "$($f.Current.ControlType.ProgrammaticName) '$($f.Current.Name)'" } catch { "nothing: $_" } }

$game = Resolve-Path tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64
Copy-Item "$game/Wsr.Pretender.exe" "$game/iRacingSim64DX11.exe" -Force
$g = Start-Process "$game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'at=1200', 'minutes=8', 'window=no' -PassThru
$p = Start-Process pub/wesimracers.exe -ArgumentList '--data', "`"$data`"", '--open' -PassThru
Start-Sleep 15
$p.Refresh(); if ($p.HasExited) { Say "the app has ended with $($p.ExitCode)"; exit 1 }
$mine = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $p.Id)
$window = $null
foreach ($w in $A::RootElement.FindAll('Children', $mine)) { Say "window '$($w.Current.Name)' $($w.Current.ClassName) $($w.Current.BoundingRectangle)"; if ($w.Current.BoundingRectangle.Height -gt 400 -and $w.Current.Name -match 'wesimracers') { $window = $w } }
if (-not $window) { Shot 'none'; Say 'no window'; exit 1 }
function Names() { $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { "$($_.Current.Name) $($_.Current.HelpText)" } }
[Microsoft.VisualBasic.Interaction]::AppActivate($p.Id); Start-Sleep 1
Names | Out-Null; Start-Sleep 1
Shot '1-home'

# With the keyboard alone to the page for the phones.
Press '{TAB}'; Say "after Tab: $(Now)"
Press '{TAB}'; Say "after Tab: $(Now)"
Press '{DOWN}' 9; Say "after nine times down: $(Now)"
Press '{TAB}'; Say "after Tab: $(Now)"
Start-Sleep 2; Shot '2-stream'
$words = @(Names)
$door = ($words | Select-String -Pattern 'http://[^ ]+/door/[^ ]+' | Select-Object -First 1).Matches.Value
Say "door sign at: $($door -replace '/door/.*', '/door/...')"
if ($door) {
    $page = Invoke-WebRequest -UseBasicParsing $door -TimeoutSec 10
    Say "the page: $($page.StatusCode), $($page.Content.Length) letters"
    for ($i = 0; $i -lt 3; $i++) { Say "it says: $((Invoke-WebRequest -UseBasicParsing "$door/now" -TimeoutSec 10).Content)"; Start-Sleep 3 }
    Say "on the page of the app: $((Names | Select-String 'RACING|QUIET|No phone' | Select-Object -First 2) -join ' | ')"
    try { Invoke-WebRequest -UseBasicParsing (($door -replace '/door/.*', '/door/aaaaaaaaaa')) -TimeoutSec 10 | ForEach-Object { Say "with a wrong code: $($_.StatusCode)" } } catch { Say "with a wrong code: $($_.Exception.Message)" }
}

# The page about the car.
[Microsoft.VisualBasic.Interaction]::AppActivate($p.Id); Press '+{TAB}'; Say "back in the menu: $(Now)"
Press '{UP}' 7; Say "after seven times up: $(Now)"
Start-Sleep 1; Shot '3-car'
Say "the car: $((Names | Select-String 'official manual|Nothing is known|Best ride' | Select-Object -First 3) -join ' | ')"
for ($i = 0; $i -lt 8; $i++) { Press '{TAB}'; $now = Now; Say "Tab: $now"; if ($now -match 'Open my car file') { break } }
$before = @(Get-Process notepad -ErrorAction SilentlyContinue | ForEach-Object Id)
Press '{ENTER}'; Start-Sleep 4; Shot '4-editor'
Say "own file: $(Test-Path "$data/my-cars.json"), editor: $((Get-Process | Where-Object { $_.MainWindowTitle -match 'my-cars' } | ForEach-Object { "$($_.ProcessName) '$($_.MainWindowTitle)'" }) -join ', ')"
'{ "Demo Prototype": { "kind": "gtp", "paths": ["demogtp"], "notes": ["Written by the driver himself."] } }' | Set-Content -Encoding ascii "$data/my-cars.json"
Start-Sleep 4
Say "after saving: $((Names | Select-String 'Written by the driver himself|has a mistake' | Select-Object -First 1))"
Get-Process | Where-Object { $_.MainWindowTitle -match 'my-cars' -and $before -notcontains $_.Id } | Stop-Process
[Microsoft.VisualBasic.Interaction]::AppActivate($p.Id); Start-Sleep 1; Shot '5-own'

# The pit wall is switched off while the sign stays.
$wall = (@(Names) + $words | Select-String -Pattern 'http://[^ ]+/wall/[^ ]+' | Select-Object -First 1).Matches.Value
if ($wall) { try { Say "the pit wall: $((Invoke-WebRequest -UseBasicParsing $wall -TimeoutSec 10).StatusCode)" } catch { Say "the pit wall: $($_.Exception.Message)" } }
$policy = (Invoke-WebRequest -UseBasicParsing $door -TimeoutSec 10).Headers['Content-Security-Policy']
Say "policy: $($policy -replace "sha256-[^']+", 'sha256-...')"

# The game closes.
$g.Kill(); Start-Sleep 8
if ($door) { Say "right after the game has closed: $((Invoke-WebRequest -UseBasicParsing "$door/now" -TimeoutSec 10).Content)"; Start-Sleep 32; Say "half a minute later: $((Invoke-WebRequest -UseBasicParsing "$door/now" -TimeoutSec 10).Content)" }
$p.Refresh(); Say "the app is still there: $(-not $p.HasExited)"
Stop-Process $p
Get-Content "$data/logs/*.log" | Select-Object -Last 40
PS1
cat > keys.ps1 <<'PS2'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes, Microsoft.VisualBasic
$A = [System.Windows.Automation.AutomationElement]
$out = "$PWD/out"; $data = "$out/data"
New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true; startHidden = $false }; buttons = @{ profiles = @(@{ name = 'Default'; mappings = @(@{ input = 'Key:F13'; action = @{ kind = 'app'; command = 'mark' } }) }) } } | ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$data/settings.json"
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$out/$name.png")
}
function Say($text) { Write-Output "KEYS $text" }
Add-Type -Namespace W -Name K -MemberDefinition '[DllImport("user32")] public static extern void keybd_event(byte key, byte scan, uint flags, System.UIntPtr extra); [DllImport("user32")] public static extern uint MapVirtualKey(uint code, uint kind);'
# As a keyboard does it: with its scan code, down for a while, then up.
function Key($vk) { $scan = [byte][W.K]::MapVirtualKey($vk, 0); [W.K]::keybd_event($vk, $scan, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; [W.K]::keybd_event($vk, $scan, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120 }
$p = Start-Process pub/wesimracers.exe -ArgumentList '--data', "`"$data`"", '--open' -PassThru
Start-Sleep 12
$mine = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $p.Id)
$window = $null
foreach ($w in $A::RootElement.FindAll('Children', $mine)) { if ($w.Current.BoundingRectangle.Height -gt 400 -and $w.Current.Name -match 'wesimracers') { $window = $w } }
function Names() { $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { "$($_.Current.Name) $($_.Current.HelpText)".Trim() } }
function Press($name) {
    $e = $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1
    if (-not $e) { Say "'$name' is not there"; return }
    $pattern = $null
    foreach ($kind in [System.Windows.Automation.InvokePattern]::Pattern, [System.Windows.Automation.SelectionItemPattern]::Pattern, [System.Windows.Automation.TogglePattern]::Pattern) { if ($e.TryGetCurrentPattern($kind, [ref]$pattern)) { break } }
    if ($pattern -is [System.Windows.Automation.InvokePattern]) { $pattern.Invoke() } elseif ($pattern -is [System.Windows.Automation.SelectionItemPattern]) { $pattern.Select() } else { $pattern.Toggle() }
    Start-Sleep 1
}
[Microsoft.VisualBasic.Interaction]::AppActivate($p.Id); Start-Sleep 1
Press 'Buttons'
Say "page: $((Names | Select-String 'Give the buttons|Add a button' | Select-Object -First 2) -join ' | ')"
Say "warnings before any key: $((Select-String -Path "$data/logs/*.log" -Pattern 'keyboard hook').Count)"
Press 'Add a button'
[Microsoft.VisualBasic.Interaction]::AppActivate($p.Id); Start-Sleep 1
Shot '1-asked'
Key 0x77; Start-Sleep 1; Shot '2-after-f8'
Say "after F8: $((Names | Select-String 'F8' | Select-Object -First 3) -join ' | ')"
Press 'Record'; Start-Sleep 1; Shot '3-record'
# Alt+F4 would close the window if anybody else got it.
[W.K]::keybd_event(0x12, 0x38, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; Key 0x73; [W.K]::keybd_event(0x12, 0x38, 2, [UIntPtr]::Zero); Start-Sleep 1; Shot '4-recorded'
$p.Refresh(); Say "after Alt+F4 the app is still there: $(-not $p.HasExited), window visible: $(-not $window.Current.IsOffscreen)"
Say "recorded: $((Names | Select-String 'Alt|F4' | Select-Object -First 4) -join ' | ')"
for ($i = 0; $i -lt 6; $i++) { Key 0x28 }
Say "warnings after typing into our own window: $((Select-String -Path "$data/logs/*.log" -Pattern 'keyboard hook').Count)"
$n = Start-Process "$env:windir\System32\notepad.exe" -PassThru; Start-Sleep 4; [Microsoft.VisualBasic.Interaction]::AppActivate($n.Id); Start-Sleep 1
$before = (Select-String -Path "$data/logs/*.log" -Pattern 'keyboard hook').Count
for ($i = 0; $i -lt 10; $i++) { Key 0x41 }
Start-Sleep 1; Shot '5-notepad'
Say "warnings after typing into another program: $((Select-String -Path "$data/logs/*.log" -Pattern 'keyboard hook').Count - $before)"
Key 0x7C; Start-Sleep 1
Stop-Process $n -ErrorAction SilentlyContinue
$p.Refresh(); Say "the app is still there: $(-not $p.HasExited)"
Stop-Process $p
Get-Content "$data/logs/*.log" | Select-Object -Last 30
PS2
dotnet publish src/Wsr.App -c Release -o pub -v q 2>&1 | grep -E 'error|warning' | sort -u | head -20; ls -la pub | grep exe; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E ' error ' | head -3; powershell -ExecutionPolicy Bypass -File trial.ps1; mkdir -p out/one; mv out/data out/*.png out/one/; powershell -ExecutionPolicy Bypass -File keys.ps1; pub/wesimracers.exe --check out/check; tail -30 out/check/*.txt 2>/dev/null; rm -rf pub
