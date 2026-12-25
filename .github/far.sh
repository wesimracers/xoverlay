set -o pipefail
mkdir -p out
mkdir -p out/t2 tools/tmp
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
cat > tools/tmp/t2.ps1 <<'EOF_FIRST'
# The test sheet a second time: what the box of SmartScreen had covered, and every picture is looked at for places that nobody has painted.
param([string]$App, [string]$Game, [string]$Stranger, [string]$Out, [string]$Setups)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $App = (Resolve-Path $App).Path; $Game = (Resolve-Path $Game).Path; $Stranger = (Resolve-Path $Stranger).Path; $Setups = (Resolve-Path $Setups).Path
. "$PSScriptRoot/lib.ps1"
Add-Type -ReferencedAssemblies System.Drawing @'
public static class Pixels {
  // Share of a rectangle that is pure black, in percent: our own black never is.
  public static int Black(System.Drawing.Bitmap b, int x, int y, int w, int h) {
    var all = b.LockBits(new System.Drawing.Rectangle(x, y, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
    var row = new int[w]; int n = 0;
    for (int i = 0; i < h; i++) { System.Runtime.InteropServices.Marshal.Copy(all.Scan0 + i * all.Stride, row, 0, w); foreach (int p in row) if ((p & 0xFFFFFF) == 0) n++; }
    b.UnlockBits(all); return (int)(100L * n / ((long)w * h));
  }
}
'@
$plain = ${function:Shot}
function Shot($name) {
    & $plain $name
    $file = '{0}/{1:D2}-{2}.png' -f $Out, $script:n, $name
    $b = [System.Drawing.Bitmap]::FromFile($file)
    foreach ($line in (Overlays)) { if ($line -match '^wesimracers (.*)\|seen\|(-?\d+),(-?\d+) (\d+)x(\d+)') { $black = [Pixels]::Black($b, [int]$Matches[2], [int]$Matches[3], [int]$Matches[4], [int]$Matches[5]); if ($black -gt 1) { Write-Host "PROBLEM $name`: $($Matches[1]) is $black % black" } } }
    $b.Dispose()
}
Write-Output "display: $([W]::Size(1920, 1080))"
$began = Get-Date
function Say($what) { Write-Output "##### $([int]((Get-Date) - $began).TotalSeconds) s: $what" }
function Texts($title, $most = 200) { Write-Output "=== $title"; $n = 0; foreach ($e in (Nodes)) { try { $c = $e.Current; $kind = $c.ControlType.ProgrammaticName -replace 'ControlType\.', ''; if ($kind -in 'Text', 'Button', 'CheckBox', 'RadioButton') { "$kind | $($c.Name) $(if ($c.HelpText) { "<<$($c.HelpText)>>" })"; if (++$n -ge $most) { break } } } catch { "gone" } } }
function Seen { @((Overlays) -match '\|seen\|') }
function Places { (Seen | ForEach-Object { $p = $_ -split '\|'; "$($p[0] -replace 'wesimracers ', '') $($p[2])" }) -join '; ' }
function Corners { (Seen | ForEach-Object { $p = $_ -split '\|'; "$($p[0] -replace 'wesimracers ', '') $(($p[2] -split ' ')[0])" }) -join '; ' }
function Center($title) { foreach ($line in (Overlays)) { if ($line -match "^wesimracers $title\|seen\|(-?\d+),(-?\d+) (\d+)x(\d+)") { return @(([int]$Matches[1] + [int]$Matches[3] / 2), ([int]$Matches[2] + [int]$Matches[4] / 2)) } }; Write-Host "PROBLEM not on the screen: $title"; return $null }
function Move-Overlay($title, $x, $y) { $c = Center $title; if ($c) { Drag ([int]$c[0]) ([int]$c[1]) $x $y } }
function ToFront { Start-Process $exe; Start-Sleep 2; [W]::SetForegroundWindow((Window)) | Out-Null; Start-Sleep 1 }
$script:orders = ''
function Orders-For($name) { $script:orders = "$Out/orders-$name.txt"; '' | Set-Content -Encoding ascii $script:orders }
function Order($text) { Add-Content -Encoding ascii $script:orders $text; Write-Output "--- $text" }
function Game-On($kind, $name, $more) { Orders-For $name; Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$($names[$kind]).exe" -Force; $script:running = Start-Process "$Game/$($names[$kind]).exe" -ArgumentList (@($kind) + $more + @("orders=$script:orders", "log=$Out/$name.txt")) -PassThru }
$here = 'C:\wesimracers-test'; New-Item -ItemType Directory -Force "$here\result" | Out-Null; $exe = "$here\wesimracers.exe"
Copy-Item $App $exe; Copy-Item "$PSScriptRoot/../look-at-game.ps1" $here
$own = "$env:LOCALAPPDATA\wesimracers"; $documents = [Environment]::GetFolderPath('MyDocuments')
$dist = "$env:USERPROFILE\Desktop\overlay\dist"; $forge = "$env:APPDATA\InputForge"; New-Item -ItemType Directory -Force $dist, $forge | Out-Null
@{ ui = @{ font_family = 'Consolas'; font_size = 10; row_height = 18; padding_x = 3 }
    windows = @{ relative = @{ x = 100; y = 640; width = 365; height = 166; enabled = $true; show_in_garage = $false; font_size = 0 }; standings = @{ x = 1200; y = 60; width = 500; height = 300; enabled = $true; show_in_garage = $false; font_size = 0 }
        fuel = @{ x = 760; y = 60; width = 365; height = 20; enabled = $true; show_in_garage = $false }; rpm = @{ x = 600; y = 20; width = 700; height = 12; enabled = $true }; tyres = @{ x = 620; y = 340; width = 280; height = 160; enabled = $true }
        info = @{ x = 100; y = 60; width = 365; height = 20; enabled = $true }; weather = @{ x = 100; y = 120; width = 730; height = 20; enabled = $true }; input = @{ x = 620; y = 880; width = 570; height = 135; enabled = $true } }
    race_protection = @{ enabled = $true; block_elevation = $false; input_grace_ms = 3000 } } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$dist\overlay.json"
@{ Version = 1; ActiveProfile = 'Wheel'; ToggleHotkey = 'Ctrl+Alt+F12'; Profiles = @(@{ Name = 'Wheel'; Mappings = @(
    @{ Input = 'Joy:Demo Wheel:Button 5'; Layer = 1; Action = @{ Type = 'Launch'; Path = "$dist\OverlayApp.exe" }; Block = $false; Enabled = $true }
    @{ Input = 'Mouse:Middle'; Layer = 0; Action = @{ Type = 'SendKeys'; Keys = 'Win+Tab' }; Block = $true; Enabled = $true }) }) } | ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$forge\config.json"

Say 'A1 the check in a terminal, with the mark that everything from the internet has'
Set-Content -Path $exe -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"; Set-Content -Path "$here\look-at-game.ps1" -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
Set-Location $here
$t = Get-Date; .\wesimracers.exe --check C:\wesimracers-test\result\check | Out-Null; "it took $([int]((Get-Date) - $t).TotalSeconds) s, still running: $(@(Get-Process wesimracers -ErrorAction SilentlyContinue).Count)"
Get-Content -Encoding UTF8 result\check\check.txt | Where-Object { $_ -notmatch '^OK' -or $_ -match 'Typing' }
Shot 'a1-after-the-check'
Say 'the picture'
powershell -ExecutionPolicy Bypass -File "$here\look-at-game.ps1" -Game picture -Name A1-desktop
Say 'A2 opened from a folder'
explorer.exe $exe; Start-Sleep 6; Shot 'a2-opened'; if ((Window) -eq [IntPtr]::Zero) { 'Windows asks first'; ClickAt 1151 707; Start-Sleep 1; Shot 'a2-closed'; Unblock-File $exe; Start-Process $exe; Wait-Window | Out-Null }
Say 'A3 the first start'
Click 'Only run it'; Shot 'a3-first'; Click 'Next'; Start-Sleep 1; Shot 'a3-second'; Click 'Bring them along'; Start-Sleep 1; Shot 'a3-import'
foreach ($i in 1..5) { if (@(Nodes | Where-Object { $_.Current.Name -eq 'I understand, start' }).Count) { break }; Click 'Next'; Start-Sleep 1; Shot "a3-step$i" }
Shot 'a3-last'; Click 'I understand, start'; Start-Sleep 1; Shot 'a3-home'
Say 'A4 the data folder'
Click 'Help and updates'; Start-Sleep 1; Texts 'help' 40 | Select-String 'nstall|own folder|runs from|small file|wherever'; Seek 'Open the data folder'; Start-Sleep 3; Shot 'a4-folder'; "folders open: $(@([W]::Of('CabinetWClass')) -join ' ; ')"
"installed: $(Test-Path "$env:LOCALAPPDATA\Programs\wesimracers"), in the Start menu: $(@(Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter '*wesim*').Count)"; Get-ChildItem $own | ForEach-Object { "$($_.Length) $($_.Name)" }
foreach ($page in 'Before the race', 'After the race', 'Races', 'Setup', 'Target lap', 'Overlays', 'Look', 'Race', 'Engineer', 'Buttons', 'Chat', 'Stream and phone', 'Quiet', 'General') { ToFront; Click $page; Start-Sleep 1; Shot "a6-$($page -replace ' ', '-')" }

Say 'B1 a saved replay'
Game-On 'iracing' 'replay' @('replay=yes', 'cars=42', 'race=1500', 'event=71234999', 'at=900', 'minutes=9')
for ($i = 0; $i -lt 200 -and (Seen).Count -eq 0; $i++) { Start-Sleep -Milliseconds 100 }; Start-Sleep 5; Shot 'b1-replay'; ToFront; Click 'Home'; Start-Sleep 1; Shot 'b1-home'; Texts 'home beside a replay' 8
Say 'B3 pause, back, fast, backwards, camera, session'
Order 'speed 0'; Start-Sleep 6; Shot 'b3-paused'; Texts 'home while it is paused' 6; Order 'speed 1'; Order 'jump 2 600'; Start-Sleep 3; Shot 'b3-back'
Order 'speed 16'; Start-Sleep 8; Order 'speed 1'; Start-Sleep 2; Shot 'b3-after-fast'; Order 'speed -4'; Start-Sleep 5; Order 'speed 1'; Start-Sleep 2; Shot 'b3-after-backwards'; Order 'camera 30'; Start-Sleep 2; Shot 'b3-camera'
Order 'jump 0 170'; Start-Sleep 4; Shot 'b3-practice'; Order 'next'; Start-Sleep 3; Shot 'b3-qualifying'; Order 'next'; Start-Sleep 3; Shot 'b3-race-begins'; Order 'jump 2 56'; Start-Sleep 7; Shot 'b3-green'; Order 'jump 1 200'; Start-Sleep 4; Shot 'b3-qualifying-again'; Order 'jump 2 1000'; Start-Sleep 4; Shot 'b3-race-again'
Order 'close'; Start-Sleep 3; "after closing: $(Places)"; Order 'open 5'; Start-Sleep 6; Order 'jump 2 400'; Start-Sleep 4; Shot 'b-another'
Say 'B5 what the sheet records'
powershell -ExecutionPolicy Bypass -File "$here\look-at-game.ps1" -Game iracing -Seconds 5 -Name replay; powershell -ExecutionPolicy Bypass -File "$here\look-at-game.ps1" -Game picture -Name B2-start -Seconds 1
Say 'B6 arranging'
ToFront; Click 'Home'; Start-Sleep 1; Click 'Move overlays on screen'; Start-Sleep 3; Move-Overlay 'Relative' 420 420; Move-Overlay 'Fuel' 900 300; Shot 'b6-moved'; Click 'Done moving'; Start-Sleep 1; $after = Corners; "done: $after"; Shot 'b6-done'
[W]::PostMessageW((Window), 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2; ToFront; if ((Corners) -ne $after) { "PROBLEM the overlays do not stay where they were put: $(Corners)" }
Say 'B7 hide and show'
Click 'Hide all overlays'; Start-Sleep 2; "hidden: $((Seen).Count) seen"; Shot 'b7-hidden'; Click 'Show all overlays'; Start-Sleep 2; "shown: $((Seen).Count) seen"; Shot 'b7-shown'
$running.Kill(); Start-Sleep 6; Texts 'home without a game' 6

Say 'C a test drive alone, with his own name for a corner'
Game-On 'iracing' 'drive' @("coach=$documents", 'leaves=400', 'at=0', 'minutes=5')
Start-Sleep 45; ToFront; Click 'Target lap'; Start-Sleep 1; Seek 'Ticks before the braking point'; Start-Sleep 1; Shot 'c2-target-page'
$field = @(Nodes | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $_.Current.Name -notlike 'Find*' }); "fields: $(($field | ForEach-Object { $_.Current.Name }) -join ' / ')"
Wheel 4 1000 700; Start-Sleep 1; $field = @(Nodes | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $_.Current.Name -like '*name*' }) | Select-Object -First 1
if ($field) { $r = $field.Current.BoundingRectangle; ClickAt ([int]($r.X + 60)) ([int]($r.Y + $r.Height / 2)); SendText 'Hairpin of Demo'; SendText '{ENTER}'; Start-Sleep 1; Shot 'c2-own-name'; Texts 'corners' 80 | Select-String 'Demo|hander|name' } else { 'PROBLEM no field for his own name' }
Start-Sleep 35; Shot 'c1-later'
Say 'C7 Esc to the garage and back, Standings is switched off there'
Order 'garage'; Start-Sleep 6; Shot 'c7-garage'; "in the garage: $(Places)"; Order 'drive'; Start-Sleep 4; Shot 'c7-driving'; "driving again: $(Places)"; $running.Kill(); Start-Sleep 5
Say 'C7 a race with another car, through the garage as in the real game'
Game-On 'iracing' 'race' @('cars=42', 'race=2400', 'at=1500', 'minutes=5', 'event=71230001'); Order 'garage'; Start-Sleep 9; Shot 'c7-race-garage'; "in the garage: $(Places)"; Order 'drive'; Start-Sleep 5; Shot 'c7-race'; "in the race: $(Places)"
Order 'garage'; Start-Sleep 5; Order 'drive'; Start-Sleep 4; Shot 'c7-race-again'; $iracing = Corners; $running.Kill(); Start-Sleep 5

Say 'D Le Mans Ultimate'
Game-On 'lmu' 'lmu' @('cars=42', 'race=2400', 'at=1500', 'minutes=5'); Start-Sleep 12; Shot 'd1-lmu'; "LMU for the first time: $(Places)"; ToFront; Click 'Home'; Click 'Move overlays on screen'; Start-Sleep 1; Shot 'd1-refused'
Order 'garage'; Start-Sleep 5; Click 'Move overlays on screen'; Start-Sleep 2; Move-Overlay 'Relative' 960 700; Shot 'd1-moved'; Click 'Done moving'; Start-Sleep 1; Order 'drive'; Start-Sleep 5; Shot 'd1-driving'; $lmu = Corners; "LMU afterwards: $lmu"
if ($lmu -eq $iracing) { 'PROBLEM LMU has the same places as iRacing' }; $running.Kill(); Start-Sleep 5
Game-On 'iracing' 'race2' @('cars=42', 'race=2400', 'at=1500', 'minutes=4', 'event=71230001'); Start-Sleep 12; Shot 'd5-iracing-again'; "iRacing again: $(Corners)"; if ((Corners) -ne $iracing) { "PROBLEM iRacing has other places than before: $iracing" }
$running.Kill(); Start-Sleep 5
Say 'E a setup from a shop'
New-Item -ItemType Directory -Force "$documents\iRacing\setups\bmwm4gt3" | Out-Null; $downloads = (New-Object -ComObject Shell.Application).Namespace('shell:Downloads').Self.Path; New-Item -ItemType Directory -Force $downloads | Out-Null
$sto = Get-ChildItem $Setups -Filter 'VRS_26S4CD_M4GT3*.sto' -Recurse | Select-Object -First 1; Copy-Item $sto.FullName $downloads; ToFront; Click 'Home'; Wait-For 'sort my setups' 40; Shot 'e-offer'
Click 'Yes, sort my setups'; Start-Sleep 5; Shot 'e-sorted'; Texts 'home after yes' 14; "files: $(@(Get-ChildItem "$documents\iRacing\setups\bmwm4gt3" -Recurse -File | ForEach-Object { $_.FullName.Substring($documents.Length) }) -join ', ')"
Click 'Undo'; Start-Sleep 3; Shot 'e-undone'; "after Undo: $(@(Get-ChildItem "$documents\iRacing\setups\bmwm4gt3" -Recurse -File).Count) files, in Downloads: $(@(Get-ChildItem $downloads).Count)"; Texts 'home after Undo' 12
Say 'The end: the report'
Click 'Help and updates'; Start-Sleep 1; Seek 'Read the report'; Start-Sleep 1; Shot 'report'; Seek 'Copy it'; Start-Sleep 1; $t = [System.Windows.Forms.Clipboard]::GetText(); $t | Set-Content "$here\result\report.txt"; "report: $($t.Length) letters, user name in it: $($t -match [regex]::Escape($env:USERNAME))"; $t
Say 'quit'
$p = Get-Process wesimracers; [W]::PostMessageW([W]::FindWindowW('wesimracers.host', [NullString]::Value), 0x8004, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; "ended by itself: $($p.WaitForExit(15000))"
'the log'; Get-Content "$own\logs\*.log"; Copy-Item "$here\result\*.png" $Out; Get-ChildItem "$here\result" -Recurse -File | ForEach-Object { "$($_.Length) $($_.FullName)" }
Say 'done'
EOF_FIRST
(dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u; echo program size $(stat -c %s out/app/wesimracers.exe))
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet build tools/Wsr.Strangers -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet build tools/Wsr.Lab -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll downloads out/user > /dev/null
powershell -ExecutionPolicy Bypass -File tools/tmp/t2.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Stranger $(dirname $(find tools/Wsr.Strangers/bin -name Wsr.Strangers.exe | head -1)) -Out out/t2 -Setups out/user 2>&1
for f in out/t2/*.look; do echo "== $f"; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll look "$f" every=8 2>&1 | head -70; done
rm -rf out/user out/app
