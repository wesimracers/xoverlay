set -o pipefail
mkdir -p out
mkdir -p out/t1 tools/tmp
cp tools/look-at-game.ps1 tools/tmp/../look-at-game.ps1 2>/dev/null
cat > tools/tmp/lib.ps1 <<'EOF_LIB'
# Drives the finished app like a person: finds things by the names a screen reader gets, clicks with the real mouse, takes pictures.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L,T,Rr,B; }
  [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
  [DllImport("user32")] public static extern void mouse_event(uint f,int x,int y,int d,UIntPtr e);
  [DllImport("user32")] public static extern void keybd_event(byte k,byte s,uint f,UIntPtr e);
  [DllImport("user32", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowW(string c,string t);
  [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h,out R r);
  [DllImport("user32")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int hh,bool p);
  [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32")] public static extern bool PostMessageW(IntPtr h,uint m,IntPtr w,IntPtr l);
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h,StringBuilder s,int n);
  [DllImport("user32", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h,StringBuilder s,int n);
  public delegate bool Each(IntPtr h, IntPtr l);
  [DllImport("user32")] public static extern bool EnumWindows(Each e, IntPtr l);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct M { [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string N; public short a,b,Size,c; public int Fields; public int X,Y,O,F; public short d,e,f,g,h; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Form; public short L; public int Bits,Wi,He,Fl,Fr; public int i1,i2,i3,i4,i5,i6,i7,i8; }
  [DllImport("user32", CharSet=CharSet.Unicode)] public static extern int ChangeDisplaySettingsW(ref M m,int f);
  public static int Size(int w,int h) { var m=new M(); m.Size=(short)Marshal.SizeOf(typeof(M)); m.Fields=0x180000; m.Wi=w; m.He=h; return ChangeDisplaySettingsW(ref m,0); }
  public static string Text(IntPtr h) { var s=new StringBuilder(200); GetWindowTextW(h,s,200); return s.ToString(); }
  public static string Kind(IntPtr h) { var s=new StringBuilder(200); GetClassNameW(h,s,200); return s.ToString(); }
  public static string[] Of(string kind) { var l=new List<string>(); EnumWindows((h,x)=>{ if(Kind(h)==kind){ R r; GetWindowRect(h,out r); l.Add(Text(h)+"|"+(IsWindowVisible(h)?"seen":"hidden")+"|"+r.L+","+r.T+" "+(r.Rr-r.L)+"x"+(r.B-r.T)); } return true; },IntPtr.Zero); l.Sort(); return l.ToArray(); }
}
'@
if (-not ("D" -as [type])) { [W]::SetProcessDPIAware() | Out-Null }
$script:n = 0
function Shot($name) {
    $script:n++
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($picture); $g.CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save(('{0}/{1:D2}-{2}.png' -f $Out, $script:n, $name)); $g.Dispose(); $picture.Dispose()
}
function Window { [W]::FindWindowW('wesimracers.window', [NullString]::Value) }
function Wait-Window($seconds = 20) {
    for ($i = 0; $i -lt $seconds * 5; $i++) { if ((Window) -ne [IntPtr]::Zero) { Start-Sleep -Milliseconds 600; return $true }; Start-Sleep -Milliseconds 200 }
    Write-Host "PROBLEM no window after $seconds s"; return $false
}
function Nodes {
    $h = Window
    if ($h -eq [IntPtr]::Zero) { return @() }
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition))
}
function List($title) {
    Write-Output "=== $title"
    foreach ($e in (Nodes)) {
        try { $c = $e.Current; $r = $c.BoundingRectangle
            '{0,-10} {1}{2}{3} [{4:F0},{5:F0} {6:F0}x{7:F0}]{8}' -f ($c.ControlType.ProgrammaticName -replace 'ControlType\.', ''), $c.Name, $(if ($c.HelpText) { "  <<$($c.HelpText)>>" }), $(if (-not $c.IsEnabled) { ' (off)' }), $r.X, $r.Y, $r.Width, $r.Height, $(if ($c.IsOffscreen) { ' offscreen' })
        } catch { "gone: $_" }
    }
}
function Find($name, $which = 0) {
    $found = @(Nodes | Where-Object { $_.Current.Name -eq $name })
    if ($found.Count -eq 0) { $found = @(Nodes | Where-Object { $_.Current.Name -like "$name*" }) }
    if ($found.Count -le $which) { Write-Output "PROBLEM not found: $name" | Out-Host; return $null }
    $buttons = @($found | Where-Object { $_.Current.ControlType.ProgrammaticName -ne 'ControlType.Text' })
    if ($buttons.Count -gt $which) { $buttons[$which] } else { $found[$which] }
}
function ClickAt($x, $y) {
    [W]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 120
    [W]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [W]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 450
}
function Click($name, $which = 0) {
    $e = Find $name $which
    if (-not $e) { return }
    $r = $e.Current.BoundingRectangle
    ClickAt ([int]($r.X + $r.Width / 2)) ([int]($r.Y + $r.Height / 2))
}
function Drag($x1, $y1, $x2, $y2) {
    [W]::SetCursorPos($x1, $y1) | Out-Null; Start-Sleep -Milliseconds 150
    [W]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 100
    for ($i = 1; $i -le 12; $i++) { [W]::SetCursorPos([int]($x1 + ($x2 - $x1) * $i / 12), [int]($y1 + ($y2 - $y1) * $i / 12)) | Out-Null; Start-Sleep -Milliseconds 25 }
    Start-Sleep -Milliseconds 100; [W]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 500
}
function Wheel([int]$notches, [int]$x, [int]$y) { [W]::SetCursorPos($x, $y) | Out-Null; for ($i = 0; $i -lt [Math]::Abs($notches); $i++) { [W]::mouse_event(0x800, 0, 0, $(if ($notches -gt 0) { -120 } else { 120 }), [UIntPtr]::Zero); Start-Sleep -Milliseconds 30 }; Start-Sleep -Milliseconds 300 }
function Key($code) { [W]::keybd_event($code, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [W]::keybd_event($code, 0, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200 }
function Overlays { [W]::Of('wesimracers.overlay') }

function Wait-For($name, $seconds = 60) {
    for ($i = 0; $i -lt $seconds * 2; $i++) { if (@(Nodes | Where-Object { $_.Current.Name -like "*$name*" }).Count) { Write-Host "came after $($i / 2) s: $name"; return }; Start-Sleep -Milliseconds 500 }
    Write-Host "PROBLEM did not come in $seconds s: $name"
}
function SendText($text) { [System.Windows.Forms.SendKeys]::SendWait($text); Start-Sleep -Milliseconds 400 }
# On a page that is longer than the window: down until the thing is to be seen, then click.
function Seek($name, $which = 0) {
    for ($i = 0; $i -lt 40; $i++) {
        $e = Find $name $which
        if (-not $e) { return }
        if (-not $e.Current.IsOffscreen) { Click $name $which; return }
        Wheel 3 1000 600
    }
    Write-Host "PROBLEM never on the screen: $name"
}
function Top { Wheel -60 1000 600 }
$names = @{ iracing = 'iRacingSim64DX11'; lmu = 'Le Mans Ultimate'; rf2 = 'rFactor2' }
function Play($kind, $more, $wait = 11) { Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$($names[$kind]).exe" -Force; $script:running = Start-Process "$Game/$($names[$kind]).exe" -ArgumentList (@($kind) + $more) -PassThru; Start-Sleep $wait }
function End-Game { if ($script:running -and -not $script:running.HasExited) { $script:running.Kill() }; Start-Sleep 5 }
EOF_LIB
cat > tools/tmp/t1.ps1 <<'EOF_FIRST'
# The test sheet, step by step, as a Claude would do it on the owner's PC: no folder of its own for the app, everything where Windows has it.
param([string]$App, [string]$Game, [string]$Stranger, [string]$Out, [string]$Setups)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $App = (Resolve-Path $App).Path; $Game = (Resolve-Path $Game).Path; $Stranger = (Resolve-Path $Stranger).Path; $Setups = (Resolve-Path $Setups).Path
. "$PSScriptRoot/lib.ps1"
Write-Output "display: $([W]::Size(1920, 1080))"
$began = Get-Date
function Say($what) { Write-Output "##### $([int]((Get-Date) - $began).TotalSeconds) s: $what" }
function Texts($title, $most = 200) { Write-Output "=== $title"; $n = 0; foreach ($e in (Nodes)) { try { $c = $e.Current; $kind = $c.ControlType.ProgrammaticName -replace 'ControlType\.', ''; if ($kind -in 'Text', 'Button', 'CheckBox', 'RadioButton') { "$kind | $($c.Name) $(if ($c.HelpText) { "<<$($c.HelpText)>>" })"; if (++$n -ge $most) { break } } } catch { "gone" } } }
function Seen { @((Overlays) -match '\|seen\|') }
function Places { (Seen | ForEach-Object { $p = $_ -split '\|'; "$($p[0] -replace 'wesimracers ', '') $($p[2])" }) -join '; ' }
function Center($title) { foreach ($line in (Overlays)) { if ($line -match "^wesimracers $title\|seen\|(-?\d+),(-?\d+) (\d+)x(\d+)") { return @(([int]$Matches[1] + [int]$Matches[3] / 2), ([int]$Matches[2] + [int]$Matches[4] / 2)) } }; Write-Host "PROBLEM not on the screen: $title"; return $null }
function Move-Overlay($title, $x, $y) { $c = Center $title; if ($c) { Drag ([int]$c[0]) ([int]$c[1]) $x $y } }
function ToFront { Start-Process $exe; Start-Sleep 2; [W]::SetForegroundWindow((Window)) | Out-Null; Start-Sleep 1 }
$orders = "$Out/orders.txt"; '' | Set-Content -Encoding ascii $orders
function Order($text) { Add-Content -Encoding ascii $orders $text; Write-Output "--- $text" }
$here = 'C:\wesimracers-test'; New-Item -ItemType Directory -Force "$here\result" | Out-Null; $exe = "$here\wesimracers.exe"
Copy-Item $App $exe; Copy-Item "$PSScriptRoot/../look-at-game.ps1" $here
$own = "$env:LOCALAPPDATA\wesimracers"; $documents = [Environment]::GetFolderPath('MyDocuments')
"documents: $documents, own folder there before: $(Test-Path $own)"

# The old programs as they lie on his PC, with invented settings.
$dist = "$env:USERPROFILE\Desktop\overlay\dist"; $forge = "$env:APPDATA\InputForge"; New-Item -ItemType Directory -Force $dist, $forge | Out-Null
@{ ui = @{ font_family = 'Consolas'; font_size = 10; row_height = 18; padding_x = 3 }
    windows = @{ relative = @{ x = 100; y = 640; width = 365; height = 166; enabled = $true; show_in_garage = $false; font_size = 0 }; standings = @{ x = 1200; y = 60; width = 500; height = 300; enabled = $true; show_in_garage = $true; font_size = 0 }
        fuel = @{ x = 760; y = 60; width = 365; height = 20; enabled = $true; show_in_garage = $false }; rpm = @{ x = 600; y = 20; width = 700; height = 12; enabled = $true }; tyres = @{ x = 620; y = 340; width = 280; height = 160; enabled = $true }
        info = @{ x = 100; y = 60; width = 365; height = 20; enabled = $true }; weather = @{ x = 100; y = 120; width = 730; height = 20; enabled = $true }; input = @{ x = 620; y = 880; width = 570; height = 135; enabled = $true } }
    race_protection = @{ enabled = $true; block_elevation = $false; input_grace_ms = 3000 } } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$dist\overlay.json"
@{ Version = 1; ActiveProfile = 'Wheel'; ToggleHotkey = 'Ctrl+Alt+F12'; Profiles = @(@{ Name = 'Wheel'; Mappings = @(
    @{ Input = 'Joy:Demo Wheel:Button 5'; Layer = 1; Action = @{ Type = 'Launch'; Path = "$dist\OverlayApp.exe" }; Block = $false; Enabled = $true }
    @{ Input = 'Mouse:Middle'; Layer = 0; Action = @{ Type = 'SendKeys'; Keys = 'Win+Tab' }; Block = $true; Enabled = $true }
    @{ Input = 'Key:F15'; Layer = 0; Action = @{ Type = 'SendKeys'; Keys = 'F16' }; Block = $true; Enabled = $true }) }) } | ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$forge\config.json"

Say 'A1 the check, as the sheet writes it'
Set-Location $here
$t = Get-Date; .\wesimracers.exe --check C:\wesimracers-test\result\check; "the terminal was free again after $([int]((Get-Date) - $t).TotalMilliseconds) ms"
"read at once: $(if (Test-Path result\check\check.txt) { @(Get-Content result\check\check.txt).Count } else { 'no file' }) lines"
while (Get-Process wesimracers -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 200 }; "finished after $([int]((Get-Date) - $t).TotalSeconds) s"; Get-Content result\check\check.txt

Say 'A2 opened from a folder, with the mark that everything from the internet has'
Set-Content -Path $exe -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
explorer.exe $exe; Start-Sleep 6; Shot 'a2-opened'
"windows: $(@([W]::Of('wesimracers.window')) -join ' ; ') / $(@([W]::Of('#32770')) -join ' ; ') / $((Get-Process | Where-Object { $_.MainWindowTitle }).MainWindowTitle -join ' ; ')"
Unblock-File $exe
if ((Window) -eq [IntPtr]::Zero) { 'it did not open by itself'; Start-Process $exe; Wait-Window | Out-Null }

Say 'A3 the first start'
Texts 'first page' 30; Click 'Only run it'; Click 'Next'; Start-Sleep 1; Shot 'a3-second'; Texts 'second page' 30
Click 'Bring them along'; Start-Sleep 1; Shot 'a3-import'; Texts 'after the import' 40
foreach ($i in 1..5) { if (@(Nodes | Where-Object { $_.Current.Name -eq 'I understand, start' }).Count) { break }; Click 'Next'; Start-Sleep 1; Shot "a3-step$i" }
Texts 'the last question' 30; Click 'I understand, start'; Start-Sleep 1; Shot 'a3-home'; Texts 'home' 40
Say 'A4 the data folder'
Click 'Help and updates'; Start-Sleep 1; Texts 'help' 40; Shot 'a4-help'; Seek 'Open the data folder'; Start-Sleep 3; "folders open: $(@([W]::Of('CabinetWClass')) -join ' ; ')"
Get-ChildItem $own | ForEach-Object { "$($_.Length) $($_.Name)" }; "errors in the log: $(@(Select-String ' error ' "$own\logs\*.log").Count)"
Click 'Buttons'; Start-Sleep 1; Shot 'a4-buttons'; Click 'Home'

Say 'B1 a saved replay: the app is there first'
$names['iracing'] = 'iRacingSim64DX11'
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'replay=yes', 'cars=42', 'race=1500', 'event=71234999', 'at=900', 'minutes=9', "orders=$orders", "log=$Out/replay.txt" -PassThru
while (-not (Select-String 'ready with' "$Out/replay.txt" -Quiet -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 200 }
$t = Get-Date; for ($i = 0; $i -lt 100 -and (Seen).Count -eq 0; $i++) { Start-Sleep -Milliseconds 100 }; "overlays came $([Math]::Round(((Get-Date) - $t).TotalSeconds, 1)) s after the first picture: $(Places)"
$look = Start-Process powershell -ArgumentList '-ExecutionPolicy', 'Bypass', '-File', "$here\look-at-game.ps1", '-Game', 'iracing', '-Seconds', '100', '-Name', 'replay' -PassThru -WindowStyle Hidden -RedirectStandardOutput "$Out/look-replay.txt" -RedirectStandardError "$Out/look-replay-errors.txt"
Start-Sleep 6; Shot 'b1-replay'; ToFront; Texts 'home beside a replay' 12; Shot 'b1-home'
Say 'B3 pause, back, fast, backwards, camera, session'
Order 'speed 0'; Start-Sleep 10; Shot 'b3-paused'; Order 'speed 1'; Start-Sleep 1
Order 'jump 2 600'; Start-Sleep -Milliseconds 500; Shot 'b3-back-at-once'; Start-Sleep 2; Shot 'b3-back'
Order 'speed 16'; Start-Sleep 12; Shot 'b3-fast'; Order 'speed 1'; Start-Sleep 2; Shot 'b3-after-fast'
Order 'speed -4'; Start-Sleep 8; Shot 'b3-backwards'; Order 'speed 1'; Start-Sleep 2; Shot 'b3-after-backwards'
Order 'camera 30'; Start-Sleep 2; Shot 'b3-camera'; Order 'camera 9'
Order 'jump 0 170'; Start-Sleep 4; Shot 'b3-practice'; Order 'next'; Start-Sleep 3; Shot 'b3-qualifying'; Order 'next'; Start-Sleep 3; Shot 'b3-race-begins'
Order 'jump 2 56'; Start-Sleep 7; Shot 'b3-green'; Start-Sleep 5; Shot 'b3-start'
Order 'blink 0.8'; Start-Sleep -Milliseconds 400; Shot 'b3-blink'; Start-Sleep 2
Say 'B another file'
Order 'close'; Start-Sleep 3; "after closing: $(Places)"; Shot 'b-closed'; Texts 'home after closing' 8; Order 'open 5'; Start-Sleep 10; Order 'jump 2 400'; Start-Sleep 4; "another file: $(Places)"; Shot 'b-another'; Texts 'home beside another' 8
if (-not $look.HasExited) { $look.WaitForExit(60000) | Out-Null }; Get-Content "$Out/look-replay.txt", "$Out/look-replay-errors.txt"
Say 'B6 arranging'
ToFront; Click 'Home'; Start-Sleep 1; Click 'Move overlays on screen'; Start-Sleep 3; Shot 'b6-moving'; "before: $(Places)"; Texts 'while moving' 6
Move-Overlay 'Relative' 420 420; Move-Overlay 'Fuel' 900 300; Shot 'b6-moved'; $moved = Places; "moved: $moved"
Click 'Done moving'; Start-Sleep 1; $after = Places; "done: $after"
[W]::PostMessageW((Window), 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2; "window closed: $(-not [W]::IsWindowVisible((Window))); $(Places)"; ToFront; "opened again: $(Places)"
if ((Places) -ne $after) { 'PROBLEM the overlays do not stay where they were put' }
Say 'B7 hide and show'
Click 'Hide all overlays'; Start-Sleep 2; "hidden: $((Seen).Count) seen"; Shot 'b7-hidden'; Click 'Show all overlays'; Start-Sleep 2; "shown: $((Seen).Count) seen"; Texts 'home, last line' 60 | Select-String 'uses'
"errors in the log: $(@(Select-String ' error ' "$own\logs\*.log").Count)"
$running.Kill(); Start-Sleep 4; "after the game: $(Places)"; Texts 'home without a game' 8

Say 'C a test drive alone'
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', "coach=$documents", 'leaves=400', 'at=0', 'minutes=6', "orders=$orders", "log=$Out/drive.txt" -PassThru
Start-Sleep 12; "driving: $(Places)"; Shot 'c1-first-lap'
ToFront; Click 'Target lap'; Start-Sleep 1; Texts 'target lap, first lap' 60; foreach ($switch in 'In the overlay Inputs', 'Ticks before the braking point') { Seek $switch; Start-Sleep 1 }; Shot 'c2-target-page'; Texts 'target lap, switched on' 60
$look = Start-Process powershell -ArgumentList '-ExecutionPolicy', 'Bypass', '-File', "$here\look-at-game.ps1", '-Game', 'iracing', '-Seconds', '40', '-Name', 'drive' -PassThru -WindowStyle Hidden -RedirectStandardOutput "$Out/look-drive.txt" -RedirectStandardError "$Out/look-drive-errors.txt"
Start-Sleep 75; 1..3 | ForEach-Object { Shot "c2-target-$_"; Start-Sleep -Milliseconds 800 }; "after four laps: $(Places)"; Shot 'c1-later'; Top; Shot 'c2-target-page-later'; Texts 'target lap, after laps' 60
Say 'C7 Esc to the garage and back'
Order 'garage'; Start-Sleep 5; Shot 'c7-garage'; "in the garage: $(Places)"; Click 'Home'; Start-Sleep 1; Texts 'home in the garage' 8; Order 'drive'; Start-Sleep 4; Shot 'c7-driving'; "driving again: $(Places)"
$running.Kill(); Get-Content "$Out/look-drive.txt", "$Out/look-drive-errors.txt"
Say 'C7 another car on another track'
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'cars=42', 'race=2400', 'at=1500', 'minutes=5', 'event=71230001', "log=$Out/race.txt" -PassThru
Start-Sleep 14; Shot 'c7-race'; "another car: $(Places)"; Texts 'home in the race' 8; $iracing = Places; $running.Kill(); Start-Sleep 4

Say 'D Le Mans Ultimate'
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/Le Mans Ultimate.exe" -Force
$running = Start-Process "$Game/Le Mans Ultimate.exe" -ArgumentList 'lmu', 'cars=42', 'race=2400', 'at=1500', 'minutes=5', "log=$Out/lmu.txt" -PassThru
Start-Sleep 14; Shot 'd1-lmu'; "LMU for the first time: $(Places)"
$look = Start-Process powershell -ArgumentList '-ExecutionPolicy', 'Bypass', '-File', "$here\look-at-game.ps1", '-Game', 'lmu', '-Seconds', '20', '-Name', 'practice' -PassThru -WindowStyle Hidden -RedirectStandardOutput "$Out/look-lmu.txt" -RedirectStandardError "$Out/look-lmu-errors.txt"
ToFront; Click 'Home'; Start-Sleep 1; Click 'Move overlays on screen'; Start-Sleep 2; Move-Overlay 'Relative' 960 700; Shot 'd1-moved'; Texts 'moving for LMU' 6; Click 'Done moving'; Start-Sleep 1; "LMU afterwards: $(Places)"; Start-Sleep 12
Get-Content "$Out/look-lmu.txt", "$Out/look-lmu-errors.txt"; $running.Kill(); Start-Sleep 4
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'cars=42', 'race=2400', 'at=1500', 'minutes=4', 'event=71230001', "log=$Out/race2.txt" -PassThru
Start-Sleep 14; Shot 'd5-iracing-again'; "iRacing again: $(Places)"; if ((Places) -ne $iracing) { "PROBLEM iRacing has other places than before: $iracing" }
Say 'E Quiet, with the game in front'
[W]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [W]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero); $running.Refresh(); [W]::SetForegroundWindow($running.MainWindowHandle) | Out-Null; Start-Sleep 4
Copy-Item "$Stranger/*" $here -Recurse -Force; Copy-Item "$here\Wsr.Strangers.exe" "$here\Please Update.exe" -Force; $popup = Start-Process "$here\Please Update.exe" -ArgumentList 'popup', '14' -PassThru; Start-Sleep 5; Shot 'e-quiet'; "in front: $([W]::Text([W]::GetForegroundWindow()))"
$running.Kill(); Start-Sleep 5; Shot 'e-quiet-after'; ToFront; Click 'Quiet'; Start-Sleep 1; Texts 'quiet' 30 | Select-String 'Update|Nothing yet'
Say 'E a setup from a shop'
New-Item -ItemType Directory -Force "$documents\iRacing\setups\bmwm4gt3" | Out-Null; $downloads = (New-Object -ComObject Shell.Application).Namespace('shell:Downloads').Self.Path; "downloads: $downloads"; New-Item -ItemType Directory -Force $downloads | Out-Null
$sto = Get-ChildItem $Setups -Filter 'VRS_26S4CD_M4GT3*.sto' -Recurse | Select-Object -First 1; Copy-Item $sto.FullName $downloads; Click 'Home'; Start-Sleep 6; Shot 'e-offer'; Texts 'home with a new setup' 20
Click 'Yes, sort my setups'; Start-Sleep 4; Shot 'e-sorted'; Texts 'home after yes' 20; Get-ChildItem "$documents\iRacing\setups\bmwm4gt3" -Recurse -File | ForEach-Object { $_.FullName.Substring($documents.Length) }
Click 'Undo'; Start-Sleep 2; "after Undo: $(@(Get-ChildItem "$documents\iRacing\setups\bmwm4gt3" -Recurse -File).Count) files"; Texts 'home after Undo' 12
Say 'The end: the report'
Click 'Help and updates'; Start-Sleep 1; Seek 'Read the report'; Start-Sleep 1; Seek 'Copy it'; Start-Sleep 1; Shot 'report'; $t = [System.Windows.Forms.Clipboard]::GetText(); $t | Set-Content "$here\result\report.txt"; "report: $($t.Length) letters, user name in it: $($t -match [regex]::Escape($env:USERNAME))"; $t
Say 'A5 his races, unzipped into the data folder of a new start'
$p = Get-Process wesimracers; [W]::PostMessageW([W]::FindWindowW('wesimracers.host', [NullString]::Value), 0x8004, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; "ended by itself: $($p.WaitForExit(15000))"
Compress-Archive -Path "$own\history", "$own\recordings", "$own\knowledge" -DestinationPath "$here\races.zip" -Force -ErrorAction Continue; Copy-Item "$own\logs" "$here\result\logs" -Recurse
Remove-Item "$own\history", "$own\recordings", "$own\knowledge", "$own\summaries" -Recurse -Force -ErrorAction SilentlyContinue
Start-Process $exe; Wait-Window | Out-Null; Click 'Races'; Start-Sleep 1; Texts 'races, empty' 12
Get-Process wesimracers | Stop-Process; Start-Sleep 2; Expand-Archive "$here\races.zip" $own -Force; Start-Process $exe; Wait-Window | Out-Null; Click 'Races'; Start-Sleep 3; Shot 'a5-races'; Texts 'races, unzipped' 20; Click 'After the race'; Start-Sleep 3; Shot 'a5-after'; Texts 'after the race' 30
Get-Process wesimracers | Stop-Process; Start-Sleep 1
Say 'the logs'; Get-Content "$here\result\logs\*.log"; '--- the new one'; Get-Content "$own\logs\wesimracers.log" | Select-Object -Last 12
Copy-Item "$here\result\*.look" $Out; Get-ChildItem $here -Recurse -File | ForEach-Object { "$($_.Length) $($_.FullName)" }
Say 'done'
EOF_FIRST
(dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u; echo program size $(stat -c %s out/app/wesimracers.exe))
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet build tools/Wsr.Strangers -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet build tools/Wsr.Lab -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll downloads out/user > /dev/null
powershell -ExecutionPolicy Bypass -File tools/tmp/t1.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Stranger $(dirname $(find tools/Wsr.Strangers/bin -name Wsr.Strangers.exe | head -1)) -Out out/t1 -Setups out/user 2>&1
for f in out/t1/*.look; do echo "== $f"; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll look "$f" every=8 2>&1 | head -70; done
rm -rf out/user out/app
