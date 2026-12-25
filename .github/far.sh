set -o pipefail
mkdir -p out
mkdir -p out/f2 tools/tmp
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
cat > tools/tmp/f2.ps1 <<'EOF_FIRST'
param([string]$App, [string]$Game, [string]$Out)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $App = (Resolve-Path $App).Path; $Game = (Resolve-Path $Game).Path
. "$PSScriptRoot/lib.ps1"
Add-Type 'using System; using System.Runtime.InteropServices; public static class R { [DllImport("user32")] public static extern void mouse_event(uint f,int x,int y,int d,UIntPtr e); [DllImport("user32")] public static extern bool SetCursorPos(int x,int y); public static void Right(int x,int y) { SetCursorPos(x,y); System.Threading.Thread.Sleep(200); mouse_event(8,0,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(60); mouse_event(16,0,0,0,UIntPtr.Zero); } }'
Write-Output "display: $([W]::Size(1920, 1080))"
function Texts($title) { Write-Output "=== $title"; foreach ($e in (Nodes)) { try { $c = $e.Current; $kind = $c.ControlType.ProgrammaticName -replace 'ControlType\.', ''; if ($kind -in 'Text', 'Button', 'ListItem', 'CheckBox') { "$kind | $($c.Name) $(if ($c.HelpText) { "<<$($c.HelpText)>>" })" } } catch { "gone" } } }
function Names { @(Nodes | ForEach-Object { try { $_.Current.Name } catch {} }) }
$data = "$Out/data"; New-Item -ItemType Directory -Force $data | Out-Null; $data = (Resolve-Path $data).Path
$on = @{}; foreach ($id in 'relative', 'standings', 'fuel', 'info', 'weather') { $on[$id] = @{ on = $true } }
@{ general = @{ firstRunDone = $true }; engineer = @{ on = $false }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
Start-Process $App -ArgumentList '--data', "`"$data`""; Wait-Window | Out-Null; $r = New-Object W+R; [W]::GetWindowRect((Window), [ref]$r) | Out-Null; "window from $($r.L) to $($r.Rr)"
Write-Output '##### a silent game, and when each part says so'
Copy-Item "$env:SystemRoot/System32/PING.EXE" "$Game/$($names['lmu']).exe" -Force
$silent = Start-Process "$Game/$($names['lmu']).exe" -ArgumentList '-n', '100', '127.0.0.1' -PassThru -WindowStyle Minimized
$began = Get-Date; $head = $null; $tile = $null
while (((Get-Date) - $began).TotalSeconds -lt 85 -and -not ($head -and $tile)) { $all = Names; $t = [int]((Get-Date) - $began).TotalSeconds; if (-not $head -and ($all -match 'it sends no data')) { $head = $t }; if (-not $tile -and ($all -contains 'No data from the game')) { $tile = $t }; Start-Sleep -Milliseconds 700 }
"Home says it after $head s, the check after $tile s"; Shot 'silent'
$silent.Kill(); $began = Get-Date
while (((Get-Date) - $began).TotalSeconds -lt 25) { $all = Names; if (-not ($all -match 'Before you race|One thing needs you')) { break }; Start-Sleep -Milliseconds 500 }
"after closing it, Home is calm again after $([int]((Get-Date) - $began).TotalSeconds) s"; Shot 'silent-closed'; Texts 'closed' | Select-Object -First 7
Play 'lmu' @('at=1200', 'minutes=3'); Start-Process $App -ArgumentList '--data', "`"$data`""; Start-Sleep 3; Shot 'answers'; Texts 'it answers' | Select-Object -First 8; "still 'Earlier': $(@(Names | Where-Object { $_ -like 'Earlier*' }).Count)"; End-Game
Write-Output '##### a race, then erased'
Play 'iracing' @('scene=busy', 'race=300', 'at=60', 'minutes=6', 'speed=4') 95; End-Game; Start-Sleep 12
Start-Process $App -ArgumentList '--data', "`"$data`""; Start-Sleep 2; Click 'Races'; Start-Sleep 3; Shot 'races'; Texts 'races' | Select-Object -First 9
Seek 'Erase this session'; Start-Sleep 1; Click 'Erase for good'; Start-Sleep 1; Shot 'erased'; Texts 'one second after erasing' | Select-Object -First 12
Write-Output '##### moving, with the keyboard only'
Click 'Home'; Click 'Move overlays on screen'; Start-Sleep -Milliseconds 700; "text: $(Names | Where-Object { $_ -like 'Drag every*' })"; Shot 'moving'; Click 'Done moving'
Write-Output '##### the menu beside the clock'
[W]::PostMessageW((Window), 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2
$root = [Windows.Automation.AutomationElement]::RootElement
$bar = $root.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, 'Shell_TrayWnd')))
$arrow = @($bar.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.Name -match 'idden icons' } | Select-Object -First 1
if ($arrow) { $r = $arrow.Current.BoundingRectangle; ClickAt ([int]($r.X + $r.Width / 2)) ([int]($r.Y + $r.Height / 2)); Start-Sleep 2 }
$sign = $null
foreach ($top in @($root.FindAll('Children', [Windows.Automation.Condition]::TrueCondition))) { if ($sign) { break }; if ($top.Current.ClassName -match 'Overflow|TrayWnd') { $sign = @($top.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.Name -like 'wesimracers*' } | Select-Object -First 1 } }
if ($sign) { $r = $sign.Current.BoundingRectangle; [R]::Right([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)); Start-Sleep 2; Shot 'menu'; Key 0x1B }
Get-Process wesimracers | Stop-Process; Start-Sleep 2; Get-Content "$data/logs/*.log"
Remove-Item "$data/recordings" -Recurse -Force -ErrorAction SilentlyContinue
EOF_FIRST
true
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u
echo program size $(stat -c %s out/app/wesimracers.exe)
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet run --project tools/Wsr.Lab -c Release -- downloads out/user > /dev/null
powershell -ExecutionPolicy Bypass -File tools/tmp/f2.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/f2  2>&1
rm -rf out/user out/app
