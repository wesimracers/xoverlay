set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > whole.ps1 <<'PS'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Win -Name Desk -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string kind, string title);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out System.Drawing.Rectangle place);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint what, int x, int y, uint data, IntPtr extra);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
'@ -ReferencedAssemblies System.Drawing
[void][Win.Desk]::SetProcessDPIAware()
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$PWD/out/$name.png")
}
function Place($title) {
    $r = New-Object System.Drawing.Rectangle
    if (-not [Win.Desk]::GetWindowRect([Win.Desk]::FindWindow('wesimracers.overlay', "wesimracers $title"), [ref]$r)) { return "$title is not there" }
    # A RECT holds the right and the lower edge where .NET keeps width and height.
    [pscustomobject]@{ X = $r.X; Y = $r.Y; Wide = $r.Width - $r.X; High = $r.Height - $r.Y }
}
function Drag([int]$x, [int]$y, [int]$dx, [int]$dy) {
    [void][Win.Desk]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200
    [Win.Desk]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 100
    1..20 | ForEach-Object { [void][Win.Desk]::SetCursorPos($x + $dx * $_ / 20, $y + $dy * $_ / 20); Start-Sleep -Milliseconds 25 }
    Start-Sleep -Milliseconds 100
    [Win.Desk]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 700
}
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
function Button($name) {
    $window = $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window'))
    $window.FindFirst('Descendants', (Having $its::NameProperty $name))
}
$data = Join-Path $PWD 'data/whole'; New-Item -ItemType Directory -Force $data | Out-Null
'{ "format": 1, "general": { "firstRunDone": true }, "look": { "textSize": 0.8 }, "overlays": { "relative": { "on": true, "placed": true, "x": 40, "y": 60, "textSize": 1.36, "showInGarage": true }, "map": { "on": true, "placed": true, "x": 640, "y": 250, "textSize": 1.3, "showInGarage": true }, "info": { "on": true, "placed": true, "x": 40, "y": 560, "textSize": 1.2, "showInGarage": true }, "weather": { "on": true, "placed": true, "x": 420, "y": 560, "textSize": 1.1, "showInGarage": true } } }' | Set-Content -Encoding ascii "$data/settings.json"
$app = Resolve-Path 'app/wesimracers.exe'
$p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 7
(Button 'Overlays').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2
(Button 'Move overlays on screen').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 3
Shot 'whole-1-arranging'
"at first      relative $(Place 'Relative')  info $(Place 'Info')  weather $(Place 'Weather')"
$r = Place 'Relative'; Drag ($r.X + $r.Wide - 3) ($r.Y + $r.High - 3) 180 65
$i = Place 'Info'; Drag ($i.X + $i.Wide - 2) ($i.Y + [int]($i.High / 2)) 40 0
$m = Place 'Map'; Drag ($m.X + 4) ($m.Y + $m.High - 4) -170 120
$m = Place 'Map'; Drag ($m.X + [int]($m.Wide / 2)) ($m.Y + 2) 0 -60
"map now $(Place 'Map')"
Shot 'whole-2-pulled'
$map = Place 'Map'; $relative = Place 'Relative'; $info = Place 'Info'; $weather = Place 'Weather'
"after pulling relative $relative  info $info  weather $weather"
(Button 'Done moving').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 4
Stop-Process $p; $p.WaitForExit()
$kept = Get-Content -Raw "$data/settings.json" | ConvertFrom-Json
"format $($kept.format), look $($kept.look.textSize)"
foreach ($id in 'relative', 'info', 'weather', 'map') { "$id $($kept.overlays.$id | Select-Object textSize, wide, high, x, y, anchor | ConvertTo-Json -Compress)" }
$p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--no-sound', '--background', '--demo' -PassThru
Start-Sleep 14
Shot 'whole-3-started-again'
"started again relative $(Place 'Relative')  info $(Place 'Info')  weather $(Place 'Weather')"
$same = "$(Place 'Relative')" -eq "$relative" -and "$(Place 'Info')" -eq "$info" -and "$(Place 'Weather')" -eq "$weather" -and "$(Place 'Map')" -eq "$map"
"the same places and sizes: $same"
Stop-Process $p; $p.WaitForExit()
Get-Content "$data/logs/*.log" | Select-String ' error | warn '
if (-not $same) { exit 1 }
PS
powershell -ExecutionPolicy Bypass -File whole.ps1
