set -o pipefail
mkdir -p out
mkdir -p out/j5 tools/tmp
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
cat > tools/tmp/j5.ps1 <<'EOF_FIRST'
param([string]$App, [string]$Game, [string]$Out)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $App = (Resolve-Path $App).Path; $Game = (Resolve-Path $Game).Path
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class D {
  [DllImport("user32")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
  [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32", SetLastError=true)] public static extern bool SystemParametersInfoW(uint a, int p, IntPtr v, uint f);
  [DllImport("user32")] public static extern uint GetDpiForSystem();
  [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32")] public static extern IntPtr MonitorFromPoint(long p, uint f);
  [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr m, int t, out uint x, out uint y);
  [StructLayout(LayoutKind.Sequential)] public struct SetScale { public int type, size; public uint low; public int high; public uint id; public int rel; }
  [StructLayout(LayoutKind.Sequential)] public struct GetScale { public int type, size; public uint low; public int high; public uint id; public int min, cur, max; }
  [DllImport("user32")] public static extern int DisplayConfigSetDeviceInfo(ref SetScale s);
  [DllImport("user32")] public static extern int DisplayConfigGetDeviceInfo(ref GetScale s);
  [DllImport("user32")] public static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
  [DllImport("user32")] public static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] p, ref uint modes, byte[] m, IntPtr t);
  public static string Now() { uint x, y; GetDpiForMonitor(MonitorFromPoint(0, 1), 0, out x, out y); return "monitor " + x + " dpi, system " + GetDpiForSystem(); }
  public static string Scale(int rel) {
    uint paths, modes; var a = GetDisplayConfigBufferSizes(2, out paths, out modes); var p = new byte[72 * paths]; var m = new byte[64 * modes];
    var b = QueryDisplayConfig(2, ref paths, p, ref modes, m, IntPtr.Zero); if (paths == 0) return "no paths " + a + " " + b;
    var g = new GetScale { type = -3, size = Marshal.SizeOf(typeof(GetScale)), low = BitConverter.ToUInt32(p, 0), high = BitConverter.ToInt32(p, 4), id = BitConverter.ToUInt32(p, 8) };
    var c = DisplayConfigGetDeviceInfo(ref g);
    var s = new SetScale { type = -4, size = Marshal.SizeOf(typeof(SetScale)), low = g.low, high = g.high, id = g.id, rel = rel };
    var d = DisplayConfigSetDeviceInfo(ref s);
    return "ask " + c + " min " + g.min + " now " + g.cur + " max " + g.max + ", set " + rel + ": " + d;
  }
}
'@
Write-Output "aware: $([D]::SetProcessDpiAwarenessContext([IntPtr]::new(-4)))"
. "$PSScriptRoot/lib.ps1"
Write-Output "display: $([W]::Size(1920, 1080)); 2560: $([W]::Size(2560, 1440)); 3840: $([W]::Size(3840, 2160))"
Write-Output "screen: $([System.Windows.Forms.Screen]::PrimaryScreen.Bounds) before: $([D]::Now())"
function Scale($rel) { Write-Output ([D]::Scale($rel)); Start-Sleep 3; if ($rel -gt 0 -and [D]::Now() -like 'monitor 96*') { Write-Output "the other way: $([D]::SystemParametersInfoW(0x009F, $rel, [IntPtr]::Zero, 1))"; Start-Sleep 3 }; Write-Output "after asking for ${rel}: $([D]::Now())" }
function Say($what) { Write-Output "##### $what" }
function Where-Is { $r = New-Object W+R; [W]::GetWindowRect((Window), [ref]$r) | Out-Null; Write-Output "window $($r.L),$($r.T) $($r.Rr - $r.L)x$($r.B - $r.T), dpi $([D]::GetDpiForWindow((Window))), work area $([System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea)" }
Say '150 %'; Scale 2
$data = "$Out/data"; New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true }; engineer = @{ on = $true; warningAccepted = 1 } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru; Wait-Window | Out-Null; Start-Sleep 2; Where-Is; Shot 'home-150'
Click 'Overlays'; Start-Sleep 1
foreach ($name in 'Relative on', 'Standings on', 'Fuel on', 'Map on', 'Now on', 'RPM on') { $e = @(Nodes | Where-Object { $_.Current.Name -eq $name })[0]; $t = $null; try { $t = $e.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState } catch { }; if ("$t" -eq 'Off') { Seek $name; Start-Sleep -Milliseconds 300 } }
Shot 'overlays-150'
Say 'a game at 150 %'
Play 'iracing' @('scene=dry', 'at=1500', 'minutes=9'); Shot 'race-150'; Overlays
Start-Process $App -ArgumentList '--data', "`"$data`""; Start-Sleep 2; Where-Is; Click 'Setup'; Start-Sleep 1; Shot 'setup-150'
Say 'the scale changes while the app runs'
Scale 0; Where-Is; Shot 'race-100'; Overlays
Scale 1; Where-Is; Shot 'race-125'; Overlays
Scale 2; Where-Is; Shot 'race-150-again'; Overlays
Say 'moving at 150 %'
End-Game; Play 'lmu' @('at=2645', 'speed=0.0005', 'minutes=6'); Overlays
Start-Process $App -ArgumentList '--data', "`"$data`""; Start-Sleep 2; Click 'Overlays'; Start-Sleep 1; Click 'Move overlays on screen'; Start-Sleep 2; Shot 'moving-150'
$line = (Overlays | Where-Object { $_ -like 'wesimracers Relative|seen*' }); if ($line -match '\|(-?\d+),(-?\d+) (\d+)x(\d+)') { $x = [int]$Matches[1] + 60; $y = [int]$Matches[2] + 60; Drag $x $y ($x - 200) ($y - 90) }
Shot 'moved-150'; Overlays; Click 'Done moving'; Start-Sleep 1
End-Game; Start-Sleep 2
Stop-Process $p; $p.WaitForExit(); Get-Content "$data/logs/*.log"
Remove-Item "$data/recordings" -Recurse -Force -ErrorAction SilentlyContinue
EOF_FIRST
true
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u
echo program size $(stat -c %s out/app/wesimracers.exe)
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet run --project tools/Wsr.Lab -c Release -- downloads out/user > /dev/null
powershell -ExecutionPolicy Bypass -File tools/tmp/j5.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/j5  2>&1
rm -rf out/user out/app
