set -o pipefail
mkdir -p out
mkdir -p out/j4 tools/tmp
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
[W]::SetProcessDPIAware() | Out-Null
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
cat > tools/tmp/j4.ps1 <<'EOF_FIRST'
param([string]$App, [string]$Game, [string]$Out)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $App = (Resolve-Path $App).Path; $Game = (Resolve-Path $Game).Path
. "$PSScriptRoot/lib.ps1"
Write-Output "display: $([W]::Size(1920, 1080))"
function Say($what) { Write-Output "##### $what" }
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$script:port = 9300; $script:id = 0
$none = [Threading.CancellationToken]::None
function Tell($ws, $method, $params) {
    $script:id++; $mine = $script:id
    $bytes = [Text.Encoding]::UTF8.GetBytes((@{ id = $mine; method = $method; params = $params } | ConvertTo-Json -Depth 6 -Compress))
    $ws.SendAsync([ArraySegment[byte]]::new($bytes), 'Text', $true, $none).Wait()
    while ($true) {
        $all = [IO.MemoryStream]::new(); $buffer = [byte[]]::new(1MB)
        do { $got = $ws.ReceiveAsync([ArraySegment[byte]]::new($buffer), $none).Result; $all.Write($buffer, 0, $got.Count) } until ($got.EndOfMessage)
        $answer = [Text.Encoding]::UTF8.GetString($all.ToArray()) | ConvertFrom-Json
        if ($answer.id -eq $mine) { return $answer.result }
    }
}
# A browser that stays open like a phone on a stand; every picture after real time.
function Open-Page($name, $address, $width, $height, $scale, $mobile) {
    $script:port++; $p = $script:port
    $e = Start-Process $edge -ArgumentList '--headless=new', '--disable-gpu', '--no-first-run', '--hide-scrollbars', "--user-data-dir=$env:TEMP/edge-$name", "--window-size=$width,$height", "--remote-debugging-port=$p", '--remote-allow-origins=*', $address -PassThru
    for ($i = 0; $i -lt 40; $i++) { Start-Sleep -Milliseconds 500; try { $tab = @(Invoke-RestMethod "http://127.0.0.1:$p/json" | ForEach-Object { $_ } | Where-Object type -eq 'page')[0]; if ($tab) { break } } catch { } }
    $ws = [Net.WebSockets.ClientWebSocket]::new(); $ws.ConnectAsync([Uri]$tab.webSocketDebuggerUrl, $none).Wait()
    Tell $ws 'Emulation.setDeviceMetricsOverride' @{ width = $width; height = $height; deviceScaleFactor = $scale; mobile = $mobile } | Out-Null
    if ($name -like 'obs*') { Tell $ws 'Emulation.setDefaultBackgroundColorOverride' @{ color = @{ r = 70; g = 90; b = 80; a = 1 } } | Out-Null }
    @{ name = $name; ws = $ws }
}
function See($page, $when) {
    $said = (Tell $page.ws 'Runtime.evaluate' @{ expression = "document.body.className + ' | ' + document.body.innerText.replace(/\n/g, ' / ') + ' | pictures ' + document.querySelectorAll('canvas').length + ' | ' + [...document.querySelectorAll('canvas')].map(c => c.width + 'x' + c.height).join(' ') + ' | ' + location.pathname" }).result.value
    $png = (Tell $page.ws 'Page.captureScreenshot' @{ format = 'png' }).data
    [IO.File]::WriteAllBytes("$Out/$($page.name)-$when.png", [Convert]::FromBase64String($png))
    Write-Output "$($page.name) $when -> $said"
}
$data = "$Out/data"; New-Item -ItemType Directory -Force $data | Out-Null
$stream = @{ garageCover = @{ on = $true }; viewers = @{ on = $true; overlays = @{ standings = @{ on = $true }; relative = @{ on = $true } } }; phone = @{ on = $true; overlays = @{ standings = @{ on = $true }; fuel = @{ on = $true }; strategy = @{ on = $true } } }; door = $true }
@{ general = @{ firstRunDone = $true }; engineer = @{ on = $true; warningAccepted = 1 } } | ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$data/settings.json"
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru; Wait-Window | Out-Null; Start-Sleep 2
function ToFront { Start-Process $App -ArgumentList '--data', "`"$data`""; Start-Sleep 2; [W]::MoveWindow((Window), 700, 60, 1180, 900, $true) | Out-Null; [W]::SetForegroundWindow((Window)) | Out-Null; Start-Sleep 1 }
ToFront
Click 'Stream and phone'; Start-Sleep 1
foreach ($switch in 'Cover the garage', 'Overlays in OBS', 'Pit wall', 'Door sign') {
    $e = @(Nodes | Where-Object { $_.Current.Name -eq $switch -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.CheckBox' })[0]
    for ($i = 0; $i -lt 40 -and $e.Current.IsOffscreen; $i++) { Wheel 2 1300 600; $e = @(Nodes | Where-Object { $_.Current.Name -eq $switch -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.CheckBox' })[0] }
    $r = $e.Current.BoundingRectangle; ClickAt ([int]($r.Right - 25)) ([int]($r.Y + $r.Height / 2)); Start-Sleep 2
}
$text = (Nodes | ForEach-Object { $_.Current.Name; $_.Current.HelpText }) -join "`n"
$wall = [regex]::Match($text, 'http://[\d.]+:\d+/wall/\w+').Value; $door = [regex]::Match($text, 'http://[\d.]+:\d+/door/\w+').Value
Write-Output "wall $wall door $door"
$phone = Open-Page 'wall-phone' $wall 390 844 2 $true
$tablet = Open-Page 'wall-tablet' $wall 1180 820 1 $true
$sign = Open-Page 'door' $door 390 844 2 $true
$cover = Open-Page 'garage' 'http://127.0.0.1:8765/garage-cover' 1280 720 1 $false
$standings = Open-Page 'obs-standings' 'http://127.0.0.1:8765/overlay/standings' 700 500 1 $false
$relative = Open-Page 'obs-relative' 'http://127.0.0.1:8765/overlay/relative' 700 300 1 $false
$everything = $phone, $tablet, $sign, $cover, $standings, $relative
function Look-All($when) { foreach ($page in $everything) { See $page $when } }
Start-Sleep 5; Say 'no game'; Look-All 'no-game'
Say 'an invented race for viewers'
Top; $find = { @(Nodes | Where-Object { $_.Current.Name -eq 'Show an invented race for 10 minutes' })[0] }; $e = & $find
for ($i = 0; $i -lt 40 -and $e.Current.IsOffscreen; $i++) { Wheel 2 1300 600; $e = & $find }
$r = $e.Current.BoundingRectangle; ClickAt ([int]($r.X + 60)) ([int]($r.Y + 15)); Start-Sleep 6; Look-All 'invented'; Shot 'invented'
Say 'a race'
Play 'iracing' @('scene=busy', 'at=1500', 'minutes=6'); Look-All 'race'
Start-Sleep 60; Look-All 'race-later'
Say 'a new code while a phone looks at the old one'
ToFront; Click 'Stream and phone'; Start-Sleep 1
Top; $find = { @(Nodes | Where-Object { $_.Current.Name -eq 'Make a new code' })[0] }; $e = & $find
for ($i = 0; $i -lt 40 -and $e.Current.IsOffscreen; $i++) { Wheel 2 1300 600; $e = & $find }
$r = $e.Current.BoundingRectangle; ClickAt ([int]($r.X + 40)) ([int]($r.Y + 15)); Start-Sleep 4; See $phone 'old-code'; Shot 'new-code'
Say 'the game ends'
End-Game; Start-Sleep 3; Look-All 'after'; Start-Sleep 35; Look-All 'after-a-while'
Say 'the app ends'
Stop-Process $p; $p.WaitForExit(); Start-Sleep 6; Look-All 'app-gone'
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru; Start-Sleep 9; Look-All 'app-again'
Stop-Process $p; $p.WaitForExit(); Get-Content "$data/logs/*.log"
Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item "$data/recordings" -Recurse -Force -ErrorAction SilentlyContinue
EOF_FIRST
true
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u
echo program size $(stat -c %s out/app/wesimracers.exe)
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet run --project tools/Wsr.Lab -c Release -- downloads out/user > /dev/null
powershell -ExecutionPolicy Bypass -File tools/tmp/j4.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/j4  2>&1
rm -rf out/user out/app
