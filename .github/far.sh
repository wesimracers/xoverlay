set -o pipefail
mkdir -p out
mkdir -p out/t3 tools/tmp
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
cat > tools/tmp/t3.ps1 <<'EOF_FIRST'
# What the first two journeys could not show, then all tests.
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
Copy-Item $App $exe
$own = "$env:LOCALAPPDATA\wesimracers"; $documents = [Environment]::GetFolderPath('MyDocuments')
New-Item -ItemType Directory -Force $own | Out-Null
@{ general = @{ firstRunDone = $true }; overlays = @{ relative = @{ on = $true }; standings = @{ on = $true; showInGarage = $false }; fuel = @{ on = $true }; info = @{ on = $true }; weather = @{ on = $true }; inputs = @{ on = $true }; rpm = @{ on = $true }; tyres = @{ on = $true }; map = @{ on = $true } } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$own\settings.json"
# Click on something that has to be on the screen as a whole.
function Reach($name, $kind = '') {
    for ($i = 0; $i -lt 40; $i++) {
        $e = @(Nodes | Where-Object { $_.Current.Name -eq $name -and ($kind -eq '' -or $_.Current.ControlType.ProgrammaticName -eq "ControlType.$kind") -and ($kind -ne '' -or $_.Current.ControlType.ProgrammaticName -ne 'ControlType.Text') }) | Select-Object -First 1
        if (-not $e) { Write-Host "PROBLEM not found: $name"; return $false }
        $r = $e.Current.BoundingRectangle; $w = New-Object W+R; [W]::GetWindowRect((Window), [ref]$w) | Out-Null
        if ($r.Y -gt $w.T + 40 -and $r.Y + $r.Height -lt $w.B - 10) { ClickAt ([int]($r.X + [Math]::Min(80, $r.Width / 2))) ([int]($r.Y + $r.Height / 2)); return $true }
        Wheel 2 1000 600
    }
    Write-Host "PROBLEM never on the screen: $name"; return $false
}
function Folder-Windows($seconds) { for ($i = 0; $i -lt $seconds * 2; $i++) { $open = @([W]::Of('CabinetWClass')); if ($open.Count) { return "after $($i / 2) s: $($open -join ' ; ')" }; Start-Sleep -Milliseconds 500 }; "nothing in $seconds s" }
function Close-Folders { foreach ($line in @([W]::Of('CabinetWClass'))) { $h = [W]::FindWindowW('CabinetWClass', [NullString]::Value); if ($h -ne [IntPtr]::Zero) { [W]::PostMessageW($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null } }; Start-Sleep 1 }

Say 'the data folder'
Start-Process $exe; Wait-Window | Out-Null; ToFront; Click 'Help and updates'; Start-Sleep 1; [void](Reach 'Open the data folder'); "the app, $own`: $(Folder-Windows 15)"; Shot 'folder-app'
Close-Folders; Invoke-Item $own; "PowerShell, the same folder: $(Folder-Windows 15)"; Shot 'folder-powershell'
Close-Folders; ToFront; Click 'Help and updates'; Start-Sleep 1; [void](Reach 'Open the data folder'); "the app once more: $(Folder-Windows 15)"; Shot 'folder-app-again'; Close-Folders
Say 'the report'
ToFront; Click 'Help and updates'; Start-Sleep 1; [void](Reach 'Read the report'); Start-Sleep 1; [System.Windows.Forms.Clipboard]::Clear(); [void](Reach 'Copy it'); Start-Sleep 1; Shot 'report'; $t = [System.Windows.Forms.Clipboard]::GetText(); "report: $($t.Length) letters, user name in it: $($t -match [regex]::Escape($env:USERNAME))"; $t

Say 'B a saved replay, all its sessions'
Game-On 'iracing' 'replay' @('replay=yes', 'cars=42', 'race=1500', 'event=71234999', 'at=900', 'minutes=6')
for ($i = 0; $i -lt 200 -and (Seen).Count -eq 0; $i++) { Start-Sleep -Milliseconds 100 }; Start-Sleep 5; Shot 'b1-replay'
Order 'jump 0 170'; Start-Sleep 4; Shot 'b3-practice'; Order 'next'; Start-Sleep 3; Shot 'b3-qualifying'; Order 'next'; Start-Sleep 3; Shot 'b3-race-begins'; Order 'jump 2 56'; Start-Sleep 7; Shot 'b3-green'
Order 'jump 1 200'; Start-Sleep 4; Shot 'b3-qualifying-again'; Order 'jump 2 1000'; Start-Sleep 4; Shot 'b3-race-again'; Order 'speed 0'; Order 'jump 0 100'; Start-Sleep 4; Shot 'b3-paused-in-practice'; Order 'jump 2 700'; Start-Sleep 4; Shot 'b3-paused-in-the-race'; Order 'speed 1'
Order 'close'; Start-Sleep 3; "after closing: $(Places)"; Order 'open 5'; Start-Sleep 6; Order 'jump 2 400'; Start-Sleep 4; Shot 'b-another'
Say 'B6 arranging, hiding, showing'
ToFront; Click 'Home'; Start-Sleep 1; Click 'Move overlays on screen'; Start-Sleep 3; Move-Overlay 'Relative' 420 420; Move-Overlay 'Fuel' 900 300; Shot 'b6-moved'; Click 'Done moving'; Start-Sleep 1; $after = Corners; "done: $after"; Shot 'b6-done'
[W]::PostMessageW((Window), 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2; ToFront; if ((Corners) -ne $after) { "PROBLEM the overlays do not stay where they were put: $(Corners)" }
Click 'Hide all overlays'; Start-Sleep 2; "hidden: $((Seen).Count) seen"; Click 'Show all overlays'; Start-Sleep 2; "shown: $((Seen).Count) seen"; Shot 'b7-shown'; $running.Kill(); Start-Sleep 6

Say 'C his own name for a corner'
Game-On 'iracing' 'drive' @("coach=$documents", 'leaves=400', 'at=0', 'minutes=4')
Start-Sleep 60; ToFront; Click 'Target lap'; Start-Sleep 1
if (Reach 'Your own name for it' 'Edit') { SendText 'Hairpin of Demo'; Start-Sleep 1; SendText '{ENTER}'; Start-Sleep 2; Shot 'c2-own-name'; Texts 'corners' 80 | Select-String 'Demo|hander|name' }
Click 'Home'; Click 'Target lap'; Start-Sleep 1; Wheel 6 1000 600; Shot 'c2-own-name-later'; $running.Kill(); Start-Sleep 4
$p = Get-Process wesimracers; [W]::PostMessageW([W]::FindWindowW('wesimracers.host', [NullString]::Value), 0x8004, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; "ended by itself: $($p.WaitForExit(15000))"
'the log'; Get-Content "$own\logs\*.log"; Select-String 'Hairpin of Demo' -Path "$own\*.json", "$own\knowledge\*" -ErrorAction SilentlyContinue | ForEach-Object { "kept in $(Split-Path $_.Path -Leaf)" }
Say 'done'
EOF_FIRST
(dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u; echo program size $(stat -c %s out/app/wesimracers.exe))
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
mkdir -p out/user
powershell -ExecutionPolicy Bypass -File tools/tmp/t3.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Stranger out/user -Out out/t3 -Setups out/user 2>&1
rm -rf out/user tools/tmp
for part in App Core Engineer; do echo "== $part $(date +%H:%M:%S)"; dotnet build tests/Wsr.$part.Tests -c Release -v q --nologo 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u | head; dotnet test tests/Wsr.$part.Tests -c Release --nologo -v q --no-build --logger 'console;verbosity=minimal' 2>&1 | grep -v 'VSTEST' | tail -30; done
out/app/wesimracers.exe --check out/check; echo check ended with $?; grep -v '^OK' out/check/check.txt
rm -rf out/app
