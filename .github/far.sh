set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
# The version before one size counted for all: from the 25th, 20:55.
git fetch -q --depth 1 origin dacc5ed218ecc3fb6e2fdce8064cd4eeb6e039a7 && git worktree add -q --detach ../before FETCH_HEAD && (cd ../before && dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u)
cp -r ../before/app app-before; ls -la app/wesimracers.exe app-before/wesimracers.exe
cat > whole.ps1 <<'PS'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rr, B; }
  public delegate bool Each(IntPtr window, IntPtr l);
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(uint what, int x, int y, int d, UIntPtr extra);
  [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string kind, string title);
  [DllImport("user32")] public static extern bool GetWindowRect(IntPtr window, out R place);
  [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32")] public static extern bool EnumWindows(Each each, IntPtr l);
  [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr window, StringBuilder text, int most);
  [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr window, StringBuilder text, int most);
  [DllImport("user32")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
  public static string[] Overlays() {
    var found = new List<string>();
    EnumWindows((window, l) => {
      var text = new StringBuilder(200); GetClassNameW(window, text, 200);
      if (text.ToString() != "wesimracers.overlay" || !IsWindowVisible(window)) return true;
      GetWindowTextW(window, text, 200); R r; GetWindowRect(window, out r);
      if (!text.ToString().EndsWith("(name)")) found.Add(text.ToString().Substring(12) + ": " + r.L + "," + r.T + " " + (r.Rr - r.L) + " x " + (r.B - r.T));
      return true; }, IntPtr.Zero);
    found.Sort(StringComparer.Ordinal); return found.ToArray(); }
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
function Drag([int]$x, [int]$y, [int]$dx, [int]$dy, [switch]$holds, [int]$steps = 24) {
    [void][W]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200; Down; Start-Sleep -Milliseconds 80
    for ($i = 1; $i -le $steps; $i++) { [void][W]::SetCursorPos([int]($x + $dx * $i / $steps), [int]($y + $dy * $i / $steps)); Start-Sleep -Milliseconds 30 }
    if (-not $holds) { Start-Sleep -Milliseconds 100; Up; Start-Sleep -Milliseconds 700 }
}
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
function Window { $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window')) }
function Things($name) { $w = Window; if ($w) { @($w.FindAll('Descendants', (Having $its::NameProperty $name))) } else { @() } }
function Press($name) { $one = @(Things $name); if ($one.Count) { $one[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 } else { "PROBLEM no button $name" | Out-Host } }
function Choose($name) { foreach ($one in Things $name) { try { $one.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1; return } catch { } }; "PROBLEM cannot choose $name" | Out-Host }
function Value($name) { foreach ($one in Things $name) { try { return $one.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value } catch { } }; 'nothing' }
# His sizes as the version before wrote them.
$on = @{}
foreach ($one in @(@('relative', 1.36, 40, 640), @('standings', 1.3, 1250, 60), @('fuel', 1, 700, 960), @('info', 1, 40, 60), @('weather', 1.1, 40, 140), @('tyres', 1, 40, 900), @('map', 2, 760, 420), @('heart', 1.5, 560, 60), @('now', 1, 520, 200), @('inputs', 1, 1200, 900), @('delta', 1, 900, 900))) {
    $on[$one[0]] = @{ on = $true; placed = $true; showInGarage = $true; textSize = $one[1]; x = $one[2]; y = $one[3] } }
$his = @{ format = 1; general = @{ firstRunDone = $true }; look = @{ textSize = 0.8 }; overlays = $on } | ConvertTo-Json -Depth 5
function Folder($name, $from) { $d = Join-Path $PWD "data/$name"; New-Item -ItemType Directory -Force $d | Out-Null; if ($from) { Copy-Item "$from/settings.json" "$d/settings.json" } else { $his | Set-Content -Encoding ascii "$d/settings.json" }; $d }
$new = Resolve-Path 'app/wesimracers.exe'; $old = Resolve-Path 'app-before/wesimracers.exe'
function Start-It($program, $data, $more = @()) { $script:p = Start-Process $program -ArgumentList (@('--data', "`"$data`"", '--no-sound') + $more) -PassThru; $null = $script:p.Handle; Start-Sleep 7 }
function Faults($data) { Get-Content "$data/logs/*.log" -ErrorAction SilentlyContinue | Select-String ' error | warn |crash' | Select-Object -First 10 | ForEach-Object { "LOG $($_.Line)" } }
function Arrange { Choose 'Overlays'; Press 'Move overlays on screen'; Start-Sleep 3 }

"=== closed in the middle of pulling, as another program does it"
$data = Folder 'closing'
Start-It $new $data; Choose 'Overlays'; Choose 'Info'; Press 'Move overlays on screen'; Start-Sleep 3
$i = Place 'Info'; Drag ($i.Right - 3) ($i.Bottom - 3) 260 30
$first = Say 'Info'; "pulled once: $first, the page says $(Value 'Size') %, $(Value 'Width') x $(Value 'Height')"
$i = Place 'Info'; Drag ($i.Right - 3) ($i.Bottom - 3) -120 -14 -holds
"in his hand: $(Say 'Info')"
taskkill /PID $p.Id | Out-Host
$ended = $p.WaitForExit(15000); Up
"ended: $ended, code $($p.ExitCode); overlays left: $(([W]::Overlays()).Count)"
if (-not $ended) { Stop-Process $p -Force; $p.WaitForExit() }
$kept = Get-Content -Raw "$data/settings.json" | ConvertFrom-Json
"the file: format $($kept.format), look $($kept.look.textSize), info $($kept.overlays.info | Select-Object textSize, wide, high, x, y, anchor | ConvertTo-Json -Compress)"
Start-It $new $data; Arrange
"started again: $(Say 'Info')"
"=== killed in the middle of pulling"
$before = Say 'Weather'; $w = Place 'Weather'; Drag ($w.Right - 3) ($w.Bottom - 3) 90 12 -holds
"$before, in his hand $(Say 'Weather')"
Stop-Process $p -Force; $p.WaitForExit(); Up
Start-It $new $data; Choose 'Overlays'; Choose 'Weather'; Press 'Move overlays on screen'; Start-Sleep 3
"started again: $(Say 'Weather')"
"=== two clicks on its name"
$w = Place 'Weather'; [void][W]::SetCursorPos($w.X + 20, $w.Y - 10); Start-Sleep -Milliseconds 300; Down; Up; Down; Up; Start-Sleep 1
"$(Say 'Weather'); the page says $(Value 'Size') %"
"=== done moving, by the keyboard, while he holds it"
$w = Place 'Weather'; Drag ($w.Right - 3) ($w.Bottom - 3) 200 26 -holds
$inHand = Say 'Weather'; Press 'Done moving'; Up; Start-Sleep 2
Press 'Move overlays on screen'; Start-Sleep 2; "in his hand $inHand, arranging again $(Say 'Weather')"
"=== all four corners and edges of the map, over the edges of the screen"
foreach ($pull in @(@(-3, -3, 900, 800), @(3, 3, -900, -800), @(-3, 3, 700, -700), @(3, -3, -1100, 900))) {
    $m = Place 'Map'; $x = if ($pull[0] -lt 0) { $m.Right + $pull[0] } else { $m.X + $pull[0] }; $y = if ($pull[1] -lt 0) { $m.Bottom + $pull[1] } else { $m.Y + $pull[1] }
    Drag $x $y $pull[2] $pull[3]; "pulled by $($pull[2]), $($pull[3]): $(Say 'Map')"; $m = Place 'Map'
    if ($m.X -lt 0 -or $m.Y -lt 0 -or $m.Right -gt 1920 -or $m.Bottom -gt 1080) { 'PROBLEM it leaves the screen' }
}
Shot '1-the-map-as-large-as-the-screen'
[void][W]::SetCursorPos(100, 1000); Press 'Done moving'
Stop-Process $p; $p.WaitForExit(); Faults $data

"=== the old program and the new file"
$a = Folder 'a'; Start-It $old $a @('--demo', '--background'); Start-Sleep 8; $was = [W]::Overlays(); "the old one with his file:"; $was; Shot '2-old-program'; Stop-Process $p; $p.WaitForExit()
$b = Folder 'b'; Start-It $new $b @('--demo', '--background'); Start-Sleep 8; $now = [W]::Overlays(); Shot '3-new-program'; Stop-Process $p; $p.WaitForExit()
"the new one with the same file:"; Compare-Object $was $now | ForEach-Object { "  $($_.SideIndicator) $($_.InputObject)" }
# Something is changed in the new one, so that it writes the file.
Start-It $new $b; Arrange; $t = Place 'Tyres'; Drag ($t.X + 40) ($t.Y + 30) 300 0; $f = Place 'Fuel'; Drag ($f.Right - 3) ($f.Y + 12) 100 0; "moved and pulled: $(Say 'Tyres'), $(Say 'Fuel')"; Press 'Done moving'; Start-Sleep 3; Stop-Process $p; $p.WaitForExit()
"format $((Get-Content -Raw "$b/settings.json" | ConvertFrom-Json).format)"
$c = Folder 'c' $b; Start-It $old $c @('--demo', '--background'); Start-Sleep 8; $then = [W]::Overlays(); Shot '4-old-program-with-the-new-file'
"the old one with the new file runs: $(-not $p.HasExited)"; Compare-Object $was $then | ForEach-Object { "  $($_.SideIndicator) $($_.InputObject)" }
Stop-Process $p; $p.WaitForExit(); Faults $c
# And it writes the file too.
Start-It $old $c; Arrange; $h = Place 'Heart rate'; Drag ($h.X + 40) ($h.Y + 20) 0 300; "moved with the old one: $(Say 'Heart rate')"; Press 'Done moving'; Start-Sleep 3; Stop-Process $p; $p.WaitForExit()
$d = Folder 'd' $c; Start-It $new $d @('--demo', '--background'); Start-Sleep 8; $last = [W]::Overlays(); Shot '5-new-program-after-the-old-one'
"the new one after the old one has written the file:"; Compare-Object $now $last | ForEach-Object { "  $($_.SideIndicator) $($_.InputObject)" }
Stop-Process $p; $p.WaitForExit(); Faults $d
PS
powershell -ExecutionPolicy Bypass -File whole.ps1
rm -rf app app-before
