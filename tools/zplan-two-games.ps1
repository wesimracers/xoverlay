param([string]$App, [string]$Game, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Right, B; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string c, string t);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out R r);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(long p);
}
'@
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Out = Resolve-Path $Out
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$Out/$name.png")
}
function Rect($title) {
    $w = [W]::FindWindowW('wesimracers.overlay', "wesimracers $title")
    if ($w -eq [IntPtr]::Zero -or -not [W]::IsWindowVisible($w)) { return $null }
    $r = New-Object W+R; [W]::GetWindowRect($w, [ref]$r) | Out-Null; $r
}
function Where-Is($title) { $r = Rect $title; if ($null -eq $r) { 'away' } else { "$($r.L),$($r.T)" } }
function Mouse($x, $y) { [W]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 60 }
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
function Window { $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window')) }
function Things { @((Window).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) }
function Press($name, $type) {
    $found = @(Things | Where-Object { $_.Current.Name -eq $name -and (-not $type -or $_.Current.ControlType.ProgrammaticName -eq "ControlType.$type") })
    if (-not $found) { throw "there is no '$name' on the page: $((Things | ForEach-Object { $_.Current.Name }) -join ' | ')" }
    $b = $found[-1].Current.BoundingRectangle
    Mouse ([int]($b.X + $b.Width / 2)) ([int]($b.Y + $b.Height / 2))
    [W]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [W]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 700
}
function Play($name, $program) {
    Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
    $running = Start-Process "$Game/$program.exe" -ArgumentList $name, 'at=1200', 'minutes=5' -PassThru
    Start-Sleep 16
    $running
}
$failed = @()
$data = "$Out/data"
New-Item -ItemType Directory -Force $data | Out-Null
$on = @{}; foreach ($id in 'relative', 'standings', 'rpm', 'fuel') { $on[$id] = @{ on = $true } }
@{ general = @{ firstRunDone = $true; notesRead = @('beside-the-clock') }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 6

$g = Play 'iracing' 'iRacingSim64DX11'
Shot '1-iracing'; $first = Where-Is 'Relative'; $rpm = Where-Is 'RPM'
"iRacing: Relative at $first, RPM at $rpm"
$g.Kill(); Start-Sleep 5

# No game runs, and Le Mans Ultimate was never played: its places are prepared.
(Window).FindFirst('Descendants', (Having $its::NameProperty 'Overlays')).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
Shot '2-page'
Press 'The game whose places you see'; Shot '3-choice'
Press 'Places in Le Mans Ultimate'; Shot '4-lmu'
Press 'RPM on'
Press 'Move overlays on screen' 'Button'; Start-Sleep 6; Shot '5-moving'
function Size($title) { $r = Rect $title; if ($null -eq $r) { 'away' } else { "$($r.Right - $r.L) x $($r.B - $r.T)" } }
$prepared = @{}; foreach ($o in 'Relative', 'Standings', 'Fuel') { $prepared[$o] = Size $o; "while arranging $o is $($prepared[$o])" }
$r = Rect 'Relative'
if ($null -eq $r) { throw 'the overlay is not there to be moved' }
"to be moved: Relative at $($r.L),$($r.T), RPM at $(Where-Is 'RPM')"
$x = $r.L + 30; $y = [int](($r.T + $r.B) / 2)
Mouse $x $y; [W]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 100
$toX = 263 + 30; $toY = 147 + $y - $r.T
1..10 | ForEach-Object { Mouse ([int]($x + ($toX - $x) * $_ / 10)) ([int]($y + ($toY - $y) * $_ / 10)) }
[W]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 1
$moved = Where-Is 'Relative'
"moved to $moved"; Shot '6-moved'
@(Things | Where-Object { $_.Current.Name -match 'Drag every' } | ForEach-Object { $_.Current.Name })
Press 'Done moving' 'Button'; Start-Sleep 1; Shot '7-done'
"after done: Relative $(Where-Is 'Relative')"

$g = Play 'lmu' 'Le Mans Ultimate'
Shot '8-lmu'; $second = Where-Is 'Relative'; $rpm2 = Where-Is 'RPM'
foreach ($o in 'Relative', 'Standings', 'Fuel') { "in Le Mans Ultimate $o is $(Size $o)"; if ((Size $o) -ne $prepared[$o]) { $failed += "$o was arranged as $($prepared[$o]) and is $(Size $o) in the game" } }
"Le Mans Ultimate: Relative at $second, RPM $rpm2"
$g.Kill(); Start-Sleep 5
if ($second -ne $moved) { $failed += "in Le Mans Ultimate Relative is at $second and not where it was put, $moved" }
if ($rpm2 -ne 'away') { $failed += "in Le Mans Ultimate RPM is there although it was switched off for this game" }

$g = Play 'iracing' 'iRacingSim64DX11'
Shot '9-iracing-again'; $third = Where-Is 'Relative'; $rpm3 = Where-Is 'RPM'
"iRacing again: Relative at $third, RPM at $rpm3"
$g.Kill(); Start-Sleep 3
if ($third -ne $first) { $failed += "back in iRacing Relative is at $third and not at $first" }
if ($rpm3 -ne $rpm) { $failed += "back in iRacing RPM is $rpm3 and not at $rpm" }
Stop-Process $p; $p.WaitForExit()
Get-Content "$data/logs/*.log" | Select-Object -Last 30
$s = Get-Content -Raw "$data/settings.json" | ConvertFrom-Json
"first game: $($s.firstGame); places of others: $($s.places.PSObject.Properties.Name -join ', ')"
if ((Get-Content "$data/logs/*.log") -match ' error ') { $failed += 'there are errors in the log' }
if ($failed) { $failed | ForEach-Object { "PROBLEM $_" }; exit 1 }
'both games keep their own places'
