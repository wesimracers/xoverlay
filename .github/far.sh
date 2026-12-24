set -o pipefail
mkdir -p out
cat > keys.ps1 <<'PS1'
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
PS1
dotnet publish src/Wsr.App -c Release -o pub -v q 2>&1 | grep -E 'error|warning' | sort -u | head -20; powershell -ExecutionPolicy Bypass -File keys.ps1; rm -rf pub
