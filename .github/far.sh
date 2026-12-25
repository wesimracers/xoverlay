set -o pipefail
mkdir -p out
mkdir -p out/g2 tools/tmp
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
cat > tools/tmp/g2.ps1 <<'EOF_FIRST'
param([string]$App, [string]$Game, [string]$Out)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $App = (Resolve-Path $App).Path; $Game = (Resolve-Path $Game).Path
. "$PSScriptRoot/lib.ps1"
Add-Type 'using System; using System.Runtime.InteropServices; public static class R { [DllImport("user32")] public static extern void mouse_event(uint f,int x,int y,int d,UIntPtr e); [DllImport("user32")] public static extern bool SetCursorPos(int x,int y); public static void Right(int x,int y) { SetCursorPos(x,y); System.Threading.Thread.Sleep(200); mouse_event(8,0,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(60); mouse_event(16,0,0,0,UIntPtr.Zero); } }'
Write-Output "display: $([W]::Size(1920, 1080))"
function Texts($title) { Write-Output "=== $title"; foreach ($e in (Nodes)) { try { $c = $e.Current; $kind = $c.ControlType.ProgrammaticName -replace 'ControlType\.', ''; if ($kind -in 'Text', 'Button', 'CheckBox', 'RadioButton', 'ComboBox', 'Slider') { $value = ''; try { $value = $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value } catch {}; "$kind | $($c.Name) $(if ($value -ne '') { "= $value" }) $(if ($c.HelpText) { "<<$($c.HelpText)>>" })" } } catch { "gone" } } }
$data = "$Out/data"; New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true }; engineer = @{ on = $false } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
Start-Process $App -ArgumentList '--data', "`"$data`""; Wait-Window | Out-Null
Write-Output '##### games that do not answer'
foreach ($kind in 'lmu', 'rf2', 'iracing') {
    Copy-Item "$env:SystemRoot/System32/PING.EXE" "$Game/$($names[$kind]).exe" -Force
    $silent = Start-Process "$Game/$($names[$kind]).exe" -ArgumentList '-n', '40', '127.0.0.1' -PassThru -WindowStyle Minimized
    Start-Sleep 5; Texts "$kind, just started" | Select-Object -First 8
    Start-Sleep 24; Shot "silent-$kind"; Texts "$kind, silent" | Select-Object -First 40
    if (-not $silent.HasExited) { $silent.Kill() }; Start-Sleep 6; Texts "$kind has closed" | Select-Object -First 8
}
Write-Output '##### the sign beside the clock'
[W]::PostMessageW((Window), 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 3; Shot 'closed'
$root = [Windows.Automation.AutomationElement]::RootElement
$bar = $root.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, 'Shell_TrayWnd')))
$arrow = @($bar.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.Name -match 'hidden icons|Hidden icons' } | Select-Object -First 1
if ($arrow) { $r = $arrow.Current.BoundingRectangle; ClickAt ([int]($r.X + $r.Width / 2)) ([int]($r.Y + $r.Height / 2)); Start-Sleep 2; Shot 'hidden-icons' } else { 'no arrow' }
$sign = $null
foreach ($top in @($root.FindAll('Children', [Windows.Automation.Condition]::TrueCondition))) { if ($sign) { break }; if ($top.Current.ClassName -match 'Overflow|TrayWnd') { $sign = @($top.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.Name -like 'wesimracers*' } | Select-Object -First 1 } }
if ($sign) {
    "sign: $($sign.Current.Name)"; $r = $sign.Current.BoundingRectangle; $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    [R]::SetCursorPos($x, $y) | Out-Null; Start-Sleep 2; Shot 'sign-hover'; [R]::Right($x, $y); Start-Sleep 2; Shot 'sign-menu'
    $menu = $root.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, '#32768')))
    if ($menu) { @($menu.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) | ForEach-Object { "menu: $($_.Current.Name)" } }
    Key 0x1B; Start-Sleep 1; ClickAt $x $y; Start-Sleep 2; "after a click on it: $([W]::Text([W]::GetForegroundWindow()))"; Shot 'sign-clicked'
} else { 'PROBLEM no sign found' }
Get-Process wesimracers | Stop-Process; Start-Sleep 2; Get-Content "$data/logs/*.log"
Write-Output '##### a stick'
$stick = "$Out/stick"; New-Item -ItemType Directory -Force $stick | Out-Null; Copy-Item $App $stick; New-Item "$stick/portable.txt" | Out-Null
$before = Test-Path "$env:LOCALAPPDATA/wesimracers"
Start-Process "$stick/wesimracers.exe"; Wait-Window | Out-Null; Shot 'stick'; Texts 'portable, first start' | Select-Object -First 30
Click 'Skip the rest'; Start-Sleep 1; Click 'Help and updates'; Start-Sleep 1; Shot 'stick-help'; Texts 'portable, help'
Get-Process wesimracers | Stop-Process; Start-Sleep 2
"in the usual place: before $before, now $(Test-Path "$env:LOCALAPPDATA/wesimracers"), list of apps $(Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\wesimracers')"
Get-ChildItem $stick -Recurse -File | ForEach-Object { $_.FullName.Substring($stick.Length + 1) }
Remove-Item "$stick/wesimracers.exe"
Write-Output '##### the first start in the middle of a race'
$down = "$env:USERPROFILE/Downloads"; New-Item -ItemType Directory -Force $down | Out-Null; Copy-Item $App "$down/wesimracers.exe" -Force
Play 'lmu' @('at=1200', 'minutes=6'); Start-Process "$down/wesimracers.exe"; Wait-Window | Out-Null; Start-Sleep 3; Shot 'race-question'; Texts 'question in a race'; Overlays
Click 'Only run it'; Click 'Next'; Start-Sleep 5; Wait-Window | Out-Null; Shot 'race-first'; Texts 'first page in a race'; Overlays
Click 'Skip the rest'; Start-Sleep 3; Shot 'race-home'; Texts 'home in a race' | Select-Object -First 30; Overlays
End-Game; Get-Process wesimracers | Stop-Process; Start-Sleep 2; Get-Content "$env:LOCALAPPDATA/wesimracers/logs/*.log"
EOF_FIRST
true
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|rror\(s\)' | sort -u
echo program size $(stat -c %s out/app/wesimracers.exe)
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
dotnet run --project tools/Wsr.Lab -c Release -- downloads out/user > /dev/null
powershell -ExecutionPolicy Bypass -File tools/tmp/g2.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/g2  2>&1
rm -rf out/user out/app
