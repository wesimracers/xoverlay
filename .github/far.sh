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
dotnet publish src/Wsr.App -c Release -o pub -v q 2>&1 | grep -E 'error|warning' | sort -u | head -20; ls -la pub | head; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E 'error' | head; powershell -ExecutionPolicy Bypass -File trial.ps1; rm -rf pub
