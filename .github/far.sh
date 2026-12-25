set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -m:4 -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~DebugServiceTests|FullyQualifiedName~ChatSoundTests|FullyQualifiedName~EngineerServiceTests" --logger "console;verbosity=normal" 2>&1 | grep -E "Failed|Error Message|Assert|Total|Passed:|Failed:|How_the_engineer|Debug_keeps|A_press|whole_evening" | cut -c1-600
dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > t.ps1 <<'XXX'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Win -Name Dots -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[void][Win.Dots]::SetProcessDPIAware()
$App = (Resolve-Path 'out/app/wesimracers.exe').Path
$Game = (Resolve-Path 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64').Path
New-Item -ItemType Directory -Force out/driver | Out-Null
$Out = (Resolve-Path 'out/driver').Path
$data = "$Out/data"; New-Item -ItemType Directory -Force $data | Out-Null
$its = [Windows.Automation.AutomationElement]
function Say($text) { '{0:HH:mm:ss} {1}' -f (Get-Date), $text }
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size); $picture.Save("$Out/$name.png")
}
function Things { $window = $its::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition($its::ClassNameProperty, 'wesimracers.window'))); if ($window) { @($window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) } }
function Find($name) { Things | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1 }
function Shows($word) { @(Things | Where-Object { $_.Current.Name -like "*$word*" } | ForEach-Object { $_.Current.Name } | Select-Object -Unique) -join ' | ' }
function Press($name) {
    $all = @(Things | Where-Object { $_.Current.Name -eq $name -and $_.Current.ControlType.ProgrammaticName -ne 'ControlType.Text' }); $thing = $all[0]
    if (-not $thing) { Say "PROBLEM nothing is called ""$name"""; return }
    $pattern = $null
    foreach ($kind in [Windows.Automation.InvokePattern]::Pattern, [Windows.Automation.TogglePattern]::Pattern, [Windows.Automation.SelectionItemPattern]::Pattern) {
        if ($thing.TryGetCurrentPattern($kind, [ref]$pattern)) { if ($kind -eq [Windows.Automation.InvokePattern]::Pattern) { $pattern.Invoke() } elseif ($kind -eq [Windows.Automation.TogglePattern]::Pattern) { $pattern.Toggle() } else { $pattern.Select() }; Start-Sleep -Milliseconds 700; return }
    }
    Say "PROBLEM ""$name"" cannot be pressed"
}
function Folder { $all = @(Get-ChildItem "$data/debug" -Recurse -File -ErrorAction SilentlyContinue); "$(@(Get-ChildItem "$data/debug" -Directory -ErrorAction SilentlyContinue).Count) folders, $($all.Count) files" }
@{ general = @{ firstRunDone = $true }; engineer = @{ on = $true; warningAccepted = 1 }; overlays = @{ relative = @{ on = $true }; info = @{ on = $true }; standings = @{ on = $true } } } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$data/settings.json"
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
$race = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'cars=40', 'at=1200', 'minutes=8', 'window=no' -PassThru
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 15
Say "off at first: threads $($p.Threads.Count), folder: $(Test-Path "$data/debug"), the menu says: '$(Shows 'Debug')'"
Press 'General'; Shot '1-general'
Say "the switch: '$(Shows 'Keep everything')'"
Press 'Keep everything for finding a fault'
Start-Sleep 2
Say "switched on: '$(Shows 'Debug is')' '$(Shows 'Saved so far')'"
Start-Sleep 70
Shot '2-on'
Say "after a minute: '$(Shows 'Debug is')' '$(Shows 'Saved so far')', $(Folder)"
Press 'Home'; Shot '3-home'; Say "Home: '$(Shows 'Debug is')' '$(Shows 'Everything is kept')'"
Press 'Show'; Say "Show leads to: '$(Shows 'Keep everything')'"
Press 'Keep everything for finding a fault'; Start-Sleep 2; Shot '4-asks'
Say "switched off: '$(Shows 'Delete what')', the menu: '$(Shows 'Debug is')'"
Press 'Keep'; Say "Keep: '$(Shows 'Saved so far')' '$(Shows 'Delete what')', $(Folder)"
$size = (Get-ChildItem "$data/debug" -Recurse -File | Measure-Object Length -Sum).Sum; Start-Sleep 8
Say "nothing more is written: $(((Get-ChildItem "$data/debug" -Recurse -File | Measure-Object Length -Sum).Sum) - $size) bytes in 8 seconds"
Copy-Item "$data/debug" "$Out/kept" -Recurse
Press 'Delete'; Say "Delete: '$(Shows 'Delete what')', $(Folder)"
Press 'Delete'; Start-Sleep 2; Shot '5-deleted'; Say "Delete again: '$(Shows 'Saved so far')' '$(Shows 'Delete what')', $(Folder), recordings: $(@(Get-ChildItem "$data/recordings" -File).Count)"
Press 'Help and updates'; Say "help: '$(Shows 'It happens only')'"
Stop-Process $p -Force; $race.Kill()

# The chat in the memory of LMU, with the finished program.
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/Le Mans Ultimate.exe" -Force
$data = "$Out/lmu"; New-Item -ItemType Directory -Force $data | Out-Null
@{ general = @{ firstRunDone = $true }; limits = @{ debug = $true }; engineer = @{ on = $true; warningAccepted = 1 }; overlays = @{ relative = @{ on = $true }; alerts = @{ on = $true } } } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$data/settings.json"
$running = Start-Process "$Game/Le Mans Ultimate.exe" -ArgumentList 'lmu', 'cars=40', 'at=1200', 'minutes=4', 'window=no' -PassThru
Start-Sleep 4
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
Start-Sleep 60
Stop-Process $p -Force; $running.Kill()
XXX
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/driver/*/recordings out/driver/*/knowledge
