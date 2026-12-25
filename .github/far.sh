set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > whole.ps1 <<'PS'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rr, B; }
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(uint what, int x, int y, int d, UIntPtr extra);
  [DllImport("user32")] public static extern void keybd_event(byte key, byte scan, uint what, UIntPtr extra);
  [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string kind, string title);
  [DllImport("user32")] public static extern bool GetWindowRect(IntPtr window, out R place);
  [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
  [DllImport("kernel32")] public static extern bool QueryProcessCycleTime(IntPtr process, out ulong beats);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Mode {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Turned, Fixed;
    public short Color, Duplex, YResolution, Option, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Pixels;
    public int Bits, Width, Height, Flags, Frequency, A, B, C, D, E, F, G, H; }
  [DllImport("user32", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref Mode mode, int flags);
  public static int Screen(int width, int height) { var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode)); mode.Fields = 0x180000; mode.Width = width; mode.Height = height; return ChangeDisplaySettingsW(ref mode, 0); }
}
'@
[void][W]::SetProcessDPIAware()
"screen: $([W]::Screen(1920, 1080)), now $([System.Windows.Forms.Screen]::PrimaryScreen.Bounds)"
Start-Sleep 2
(New-Object -ComObject Shell.Application).MinimizeAll()
$its = [Windows.Automation.AutomationElement]
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$PWD/out/$name.png")
}
function Place($title) {
    $r = New-Object W+R
    if (-not [W]::GetWindowRect([W]::FindWindowW('wesimracers.overlay', "wesimracers $title"), [ref]$r)) { return $null }
    [pscustomobject]@{ X = $r.L; Y = $r.T; Wide = $r.Rr - $r.L; High = $r.B - $r.T; Right = $r.Rr; Bottom = $r.B }
}
function Say($title) { $p = Place $title; if ($p) { "$title $($p.X),$($p.Y) $($p.Wide) x $($p.High)" } else { "$title is not there" } }
function Down { [W]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero) }
function Up { [W]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
# Takes hold there and pulls. Says how far the edge is behind the mouse 30 ms after every step.
function Drag([int]$x, [int]$y, [int]$dx, [int]$dy, $watch = '', [switch]$holds, [int]$steps = 24) {
    [void][W]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200; Down; Start-Sleep -Milliseconds 80
    $late = @(); $from = if ($watch) { Place $watch }
    for ($i = 1; $i -le $steps; $i++) {
        [void][W]::SetCursorPos([int]($x + $dx * $i / $steps), [int]($y + $dy * $i / $steps)); Start-Sleep -Milliseconds 30
        if ($watch) { $now = Place $watch; $late += [Math]::Abs(($now.Right - $from.Right) - [int]($dx * $i / $steps)) }
    }
    if ($watch) { Write-Host "  behind the mouse, pixels: $($late -join ' ')" }
    if (-not $holds) { Start-Sleep -Milliseconds 100; Up; Start-Sleep -Milliseconds 700 }
}
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
function Window { $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window')) }
function Things($name) { @((Window).FindAll('Descendants', (Having $its::NameProperty $name))) }
function Press($name) { (Things $name)[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
function Choose($name) { foreach ($one in Things $name) { try { $one.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1; return } catch { } }; Write-Host "PROBLEM cannot choose $name" }
function Value($name) { foreach ($one in Things $name) { try { return $one.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value } catch { } try { return $one.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { } }; 'nothing' }
$data = Join-Path $PWD 'data/whole'; New-Item -ItemType Directory -Force $data | Out-Null
# His sizes as the version before wrote them.
$on = @{}
foreach ($one in @(@('relative', 1.36, 40, 640), @('standings', 1.3, 1250, 60), @('fuel', 1, 700, 960), @('info', 1, 40, 60), @('weather', 1.1, 40, 140), @('tyres', 1, 40, 900), @('map', 2, 760, 420), @('heart', 1.5, 560, 60), @('now', 1, 520, 200))) {
    $on[$one[0]] = @{ on = $true; placed = $true; showInGarage = $true; textSize = $one[1]; x = $one[2]; y = $one[3] } }
@{ format = 1; general = @{ firstRunDone = $true }; look = @{ textSize = 0.8 }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$app = Resolve-Path 'app/wesimracers.exe'
function Start-It { $script:p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru; $null = $script:p.Handle; Start-Sleep 6 }
Start-It
Choose 'Overlays'; Choose 'Info'
Press 'Move overlays on screen'; Start-Sleep 3
Shot '1-arranging'
"at first: $(Say 'Relative'); $(Say 'Standings'); $(Say 'Info'); $(Say 'Weather'); $(Say 'Map'); $(Say 'Heart rate')"
"the page says of Info: size $(Value 'Size'), width $(Value 'Width'), height $(Value 'Height')"

"--- the strong corner of the frame, two pixels outside of Info"
$i = Place 'Info'; Drag ($i.Right + 2) ($i.Bottom + 2) 260 30 'Info' -holds
Shot '2-in-the-middle-of-pulling'
Up; Start-Sleep 1
"$(Say 'Info'); the page says: size $(Value 'Size'), width $(Value 'Width'), height $(Value 'Height')"
"--- the name of the relative, like the title of a window"
$r = Place 'Relative'; Drag ($r.X + 20) ($r.Y - 10) 300 -100
$n = Place 'Relative'; "moved by $($n.X - $r.X), $($n.Y - $r.Y); $(Say 'Relative')"
"--- standings: over the right edge of the screen, and over the left one with its other side"
$s = Place 'Standings'; Drag ($s.Right - 3) ($s.Y + 200) 900 0 'Standings'; Say 'Standings'
$r = Place 'Relative'; Drag ($r.X + 2) ($r.Y + 60) -900 0; Say 'Relative'
"--- the lower edge of the standings in line with the lower edge of the map, by the mouse alone"
$s = Place 'Standings'; $m = Place 'Map'; Drag ($s.X + 60) ($s.Bottom - 2) 0 ($m.Bottom - $s.Bottom + 6); $s = Place 'Standings'; "standings end at $($s.Bottom), the map at $((Place 'Map').Bottom)"
Shot '3-pulled'

"--- all sizes in one go: what the processor and the memory have to give for it"
$m = Place 'Map'; $beat = (Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0').'~MHz' * 1e6
$p.Refresh(); $before = $p.PrivateMemorySize64; $a = [uint64]0; [void][W]::QueryProcessCycleTime($p.Handle, [ref]$a); $clock = [Diagnostics.Stopwatch]::StartNew()
$r = Place 'Relative'
for ($k = 0; $k -lt 3; $k++) { Drag ($r.Right - 3) ($r.Bottom - 3) 700 260 -steps 60; Drag ((Place 'Relative').Right - 3) ((Place 'Relative').Bottom - 3) -900 -330 -steps 60; $r = Place 'Relative' }
$b = [uint64]0; [void][W]::QueryProcessCycleTime($p.Handle, [ref]$b); $p.Refresh()
'{0:F1} % of one core while he pulls, private memory {1:F1} MB before and {2:F1} MB after' -f (($b - $a) / $beat / $clock.Elapsed.TotalSeconds * 100), ($before / 1MB), ($p.PrivateMemorySize64 / 1MB)

"--- the app is closed while he pulls"
$held = Place 'Info'
Drag ($held.Right - 3) ($held.Bottom - 3) -120 -14 'Info' -holds
"in his hand: $(Say 'Info')"
$places = @{}; foreach ($t in 'Relative', 'Standings', 'Map', 'Weather', 'Heart rate') { $places[$t] = Say $t }
taskkill /PID $p.Id | Out-Host
$ended = $p.WaitForExit(15000); Up
"ended: $ended, code $($p.ExitCode); windows left: $(@('Info', 'Info (name)', 'Relative') | Where-Object { [W]::FindWindowW('wesimracers.overlay', "wesimracers $_") -ne [IntPtr]::Zero })"
$kept = Get-Content -Raw "$data/settings.json" | ConvertFrom-Json
"the file: format $($kept.format), look $($kept.look.textSize), info $($kept.overlays.info | Select-Object textSize, wide, high, x, y, anchor | ConvertTo-Json -Compress)"
Start-It
Choose 'Overlays'; Choose 'Info'; Press 'Move overlays on screen'; Start-Sleep 3
"started again: $(Say 'Info') (before the last pull $($held.X),$($held.Y) $($held.Wide) x $($held.High))"
foreach ($t in $places.Keys) { $now = Say $t; if ($now -ne $places[$t]) { "PROBLEM $($places[$t]) and now $now" } }
"--- killed while he pulls"
$held = Place 'Weather'; Drag ($held.Right - 3) ($held.Bottom - 3) 90 12 -holds
Stop-Process $p -Force; $p.WaitForExit(); Up
Start-It
Choose 'Overlays'; Choose 'Weather'; Press 'Move overlays on screen'; Start-Sleep 3
"started again: $(Say 'Weather') (before the last pull $($held.X),$($held.Y) $($held.Wide) x $($held.High))"
"--- back to the start size by a double click on the name"
$w = Place 'Weather'; [void][W]::SetCursorPos($w.X + 20, $w.Y - 10); Start-Sleep -Milliseconds 300; Down; Up; Down; Up; Start-Sleep 1
"$(Say 'Weather'); the page says size $(Value 'Size')"
"--- arranging ends by the keyboard while he pulls"
$held = Place 'Weather'; Drag ($held.Right - 3) ($held.Bottom - 3) 200 26 -holds
$inHand = Say 'Weather'; Press 'Done moving'; Up; Start-Sleep 2
"in his hand $inHand, afterwards $(Say 'Weather')"
Press 'Move overlays on screen'; Start-Sleep 2; "and arranging again $(Say 'Weather')"
Shot '4-at-the-end'
Press 'Done moving'
Stop-Process $p; $p.WaitForExit()
"--- log"; Get-Content "$data/logs/*.log" | Select-String ' error | warn ' | Select-Object -First 20
PS
powershell -ExecutionPolicy Bypass -File whole.ps1
rm -rf app
