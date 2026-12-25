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
# The old programs as they lie on his PC, with invented settings: the overlay program on the desktop beside its own file, and an old copy of that file in the usual folder.
$dist = "$Out\Desktop\overlay\dist"; $usual = "$env:LOCALAPPDATA\OverlayApp\Settings"; $forge = "$env:APPDATA\InputForge"
New-Item -ItemType Directory -Force $data, $dist, $usual, $forge | Out-Null
function Old($relativeX, $relativeY) { @{
    ui = @{ font_family = 'Consolas'; font_size = 10; row_height = 18; padding_x = 3 }
    windows = @{
        relative = @{ x = $relativeX; y = $relativeY; width = 365; height = 166; enabled = $true; show_in_garage = $false; font_size = 0 }
        standings = @{ x = 1200; y = 60; width = 500; height = 300; enabled = $true; show_in_garage = $true; font_size = 0 }
        fuel = @{ x = 760; y = 60; width = 365; height = 20; enabled = $true; show_in_garage = $false }
        rpm = @{ x = 600; y = 20; width = 700; height = 12; enabled = $true }
        tyres = @{ x = 620; y = 340; width = 280; height = 160; enabled = $false }
        garage = @{ x = 620; y = 500; width = 570; height = 300; enabled = $true }
    }
    fuel_settings = @{ avg_window_laps = 4; extra_consumption_pct = 2 }
    race_protection = @{ enabled = $true; block_elevation = $false; input_grace_ms = 3000 }
} | ConvertTo-Json -Depth 6 }
Old 100 640 | Set-Content -Encoding ascii "$dist\overlay.json"; (Get-Item "$dist\overlay.json").LastWriteTime = '2026-12-01'
Old 900 300 | Set-Content -Encoding ascii "$usual\overlay.json"; (Get-Item "$usual\overlay.json").LastWriteTime = '2026-10-01'
@{ Version = 1; ActiveProfile = 'Wheel'; ToggleHotkey = 'Ctrl+Alt+F12'; Profiles = @(@{ Name = 'Wheel'; Mappings = @(
    @{ Input = 'Joy:Demo Wheel:Button 3'; Layer = 0; Action = @{ Type = 'ShiftHold'; Layer = 1 }; Block = $true; Enabled = $true }
    @{ Input = 'Joy:Demo Wheel:Button 5'; Layer = 1; Action = @{ Type = 'Launch'; Path = "$dist\OverlayApp.exe" }; Block = $false; Enabled = $true }
    @{ Input = 'Joy:Demo Wheel:Button 4'; Layer = 1; Action = @{ Type = 'Launch'; Path = 'C:\Windows\System32\taskkill.exe'; Arguments = '/F /IM OverlayApp.exe' }; Block = $false; Enabled = $true }
    @{ Input = 'Joy:Demo Wheel:Button 8'; Layer = 0; Action = @{ Type = 'SendKeys'; Keys = 'F13' }; Block = $true; Enabled = $true }) }) } | ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$forge\config.json"
function Page($title) { "---- $title"; Things | ForEach-Object { $_.Current.Name } | Where-Object { $_ } | ForEach-Object { "  $_" } }

$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 6
$first = Page 'first page'; $first; Shot '1-found'
if (-not ($first -match 'Overlay Manager, last changed on 1 December 2026')) { $failed += 'the first page does not offer the settings that lie beside the old program' }
Press 'Bring them along' 'Button'; Page 'after the import'; Shot '2-imported'
foreach ($i in 1..5) {
    if (@(Things | Where-Object { $_.Current.Name -eq 'I understand, start' })) { break }
    Press 'Next' 'Button'; Shot "3-step$i"
}
Page 'the last question'; Press 'I understand, start' 'Button'; Start-Sleep 1; Page 'home'; Shot '4-home'
$g = Play 'iracing' 'iRacingSim64DX11'
Shot '5-iracing'; foreach ($o in 'Relative', 'Standings', 'Fuel', 'RPM', 'Tyres') { $r = Rect $o; if ($null -eq $r) { "${o}: away" } else { "${o}: $($r.L),$($r.T) to $($r.Right),$($r.B)" } }
$r = Rect 'Relative'
if ($null -eq $r -or $r.L -ne 100 -or [Math]::Abs($r.B - 806) -gt 60) { $failed += 'Relative is not where the old program had it' }
$g.Kill(); Start-Sleep 5
(Window).FindFirst('Descendants', (Having $its::NameProperty 'Overlays')).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1; Shot '6-overlays'
Stop-Process $p; $p.WaitForExit()
Get-Content "$data/logs/*.log" | Select-Object -Last 30
Get-Content "$data/settings.json" | Select-Object -First 140
if ((Get-Content "$data/logs/*.log") -match ' error ') { $failed += 'there are errors in the log' }
if ((Get-FileHash "$dist\overlay.json").Hash -eq '') { $failed += 'the old file is gone' }
if ($failed) { $failed | ForEach-Object { "PROBLEM $_" }; exit 1 }
'his first evening begins with his own settings'
