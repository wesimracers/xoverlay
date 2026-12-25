param([string]$App, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Plan -Name Win -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string c, string t); [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr w, uint m, IntPtr a, IntPtr b); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w); [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr w, int x, int y, int cx, int cy, bool r);'
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Out = Resolve-Path $Out
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$Out/$name.png")
}
$data = "$Out/data"
New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true }; limits = @{ debug = $true } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 6
$its = [Windows.Automation.AutomationElement]
function Having($property, $value) { New-Object Windows.Automation.PropertyCondition($property, $value) }
function Window { $its::RootElement.FindFirst('Children', (Having $its::ClassNameProperty 'wesimracers.window')) }
function Names($w) { @($w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { '{0} [{1}]' -f $_.Current.Name, $_.Current.ControlType.ProgrammaticName.Replace('ControlType.', '') }) }
$w = Window
if ($null -eq $w) { 'no window'; exit 1 }
$menu = @($w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $o = $null; $_.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$o) } | ForEach-Object { $_.Current.Name })
"menu: $($menu -join ' | ')"
$foldNames = "^(More|Read the report|If this version gives you trouble|Exact values|How it is counted|Licences of others|Other games|The code for the others|The last tick comes too late\?|What it costs|Who does what, devices|All corners|The other corners|Add another key|All of them|Every one of them|All \d+ settings|Of other cars.*)$"; $done = @()
$menu | Select-Object -Unique | Where-Object { $env:WALK } | ForEach-Object {
    $name = $_
    $item = $w.FindFirst('Descendants', (Having $its::NameProperty $name))
    if ($null -eq $item) { "gone: $name"; return }
    try { $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { "cannot open ${name}: $_"; return }
    Start-Sleep -Milliseconds 700
    $file = $name -replace '[^A-Za-z]', '-'
    Shot "page-$file"
    Names $w | Set-Content "$Out/page-$file.txt"
    # Everything folded is opened once, one after the other.
    $folds = 0
    foreach ($round in 1..2) {
        foreach ($it in @($w.FindAll('Descendants', (Having $its::ControlTypeProperty ([Windows.Automation.ControlType]::Button))) | Where-Object { $_.Current.Name -match $foldNames })) {
            $id = "$name/$($it.Current.Name)/$round"
            if ($round -eq 2 -and $done -contains "$name/$($it.Current.Name)/1") { continue }
            $done += "$name/$($it.Current.Name)/1"
            try { $it.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); $folds++ } catch { "cannot unfold $($it.Current.Name): $_" }
            Start-Sleep -Milliseconds 250
        }
    }
    if ($folds) { Start-Sleep -Milliseconds 300; Shot "page-$file-open"; Names $w | Set-Content "$Out/page-$file-open.txt" }
    "{0}: {1} things, {2} unfolded" -f $name, @(Names $w).Count, $folds
}
# Home, then the window is closed for the first time: Windows tells where the app is. A click on that opens the window as it was.
$w.FindFirst('Descendants', (Having $its::NameProperty 'Home')).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep 1
$handle = [IntPtr]$w.Current.NativeWindowHandle
[Plan.Win]::PostMessageW($handle, 0x10, 0, 0) | Out-Null
Start-Sleep 3
Shot 'closed'
"window after closing: $($null -ne (Window))"
$tray = [Plan.Win]::FindWindowExW([IntPtr]::Zero, [IntPtr]::Zero, 'wesimracers.host', 'wesimracers host')
"host window: $tray"
[Plan.Win]::PostMessageW($tray, 0x8001, 0, 0x405) | Out-Null
Start-Sleep 3
Shot 'after-click'
$w = Window
if ($null -eq $w) { 'the click opened nothing' } else {
    $chosen = @($w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $o = $null; $_.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$o) -and $o.Current.IsSelected } | ForEach-Object { $_.Current.Name })
    "open after the click on the notification: $($chosen -join ', ')"
}
Stop-Process $p; $p.WaitForExit()
Get-Content "$data/logs/*.log" | Select-Object -Last 40
Get-ChildItem -Recurse $data | ForEach-Object { $_.FullName.Substring($data.Length) }
