# The free ears of the engineer in the finished program on real Windows, like a driver uses them: fetched with the button on the page, cut off
# in the middle, tried, asked beside a pretend race with the talk button, killed, damaged, and gone with the app.
# Needs the internet, 2 GB of room, and sound files with spoken questions (16 kHz, one channel): en\01.wav, en\02.wav, ... and the same for other languages.
# powershell tools/free-ears.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Spoken spoken -Out out/ears
param([string]$App, [string]$Game, [string]$Spoken, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Hand {
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(uint what, int x, int y, int wheel, UIntPtr extra);
  [DllImport("user32")] public static extern void keybd_event(byte key, byte scan, uint what, UIntPtr extra);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Mode {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Turned, Fixed;
    public short Color, Duplex, YResolution, Option, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Pixels;
    public int Bits, Width, Height, Flags, Frequency, A, B, C, D, E, F, G, H; }
  [DllImport("user32", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref Mode mode, int flags);
  public static int Screen(int width, int height) { var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode)); mode.Fields = 0x180000; mode.Width = width; mode.Height = height; return ChangeDisplaySettingsW(ref mode, 0); }
}
'@
[Hand]::SetProcessDPIAware() | Out-Null
[Hand]::Screen(1920, 1080) | Out-Null
(New-Object -ComObject Shell.Application).MinimizeAll()
New-Item -ItemType Directory -Force $Out | Out-Null
$App = Resolve-Path $App; $Game = Resolve-Path $Game; $Spoken = Resolve-Path $Spoken; $Out = Resolve-Path $Out
# The library that reads the files cannot open every name: this one is as bad as they come.
$data = "$Out/Meus dados $([char]0xE9)$([char]0x4E2D)$([char]0x0416)"
$ears = "$data/better-ears"
$failed = @()
$its = [Windows.Automation.AutomationElement]

function Say($text) { $line = '{0:HH:mm:ss.fff} {1}' -f (Get-Date), $text; Write-Host $line; Add-Content "$Out/proof.txt" $line }
function Problem($text) { $script:failed += $text; Say "PROBLEM $text" }
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$Out/$name.png")
}
function Settings($language) {
    New-Item -ItemType Directory -Force $data | Out-Null
    $talk = @{ input = 'Key:F9'; action = @{ kind = 'app'; command = 'talk' } }
    @{ general = @{ firstRunDone = $true }; engineer = @{ on = $true; warningAccepted = 1; language = $language }; buttons = @{ always = @($talk) }; overlays = @{ engineer = @{ on = $true } } } |
        ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$data/settings.json"
}
function Start-App($spoken, [switch]$hidden) {
    $arguments = @('--data', "`"$data`"", '--no-sound', '--spoken', "`"$spoken`"")
    if ($hidden) { $arguments += '--background' }
    $script:running = Start-Process $App -ArgumentList $arguments -PassThru
    Start-Sleep 4
}
trap { End-App; Get-Process iRacingSim64DX11 -ErrorAction SilentlyContinue | Stop-Process; break }
function End-App { if ($script:running -and -not $script:running.HasExited) { Stop-Process $script:running -Force; $script:running.WaitForExit() } }
function Window { $its::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition($its::ClassNameProperty, 'wesimracers.window'))) }
function Things { @((Window).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) }
# A button is named like its text, and a heading above it may contain the same words.
function Find($name) { Things | Where-Object { $_.Current.Name -like "*$name*" -or $_.Current.HelpText -like "*$name*" } | Sort-Object { $_.Current.Name -cne $name } | Select-Object -First 1 }
function Wait-For($name, $seconds) {
    for ($end = (Get-Date).AddSeconds($seconds); (Get-Date) -lt $end; Start-Sleep -Milliseconds 250) { if ($found = Find $name) { return $found } }
    Problem "nothing says ""$name"" after $seconds s"
}
function Open-Page { (Things | Where-Object { $_.Current.Name -eq 'Engineer' } | Select-Object -First 1).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1 }
function Point($thing) { $r = $thing.Current.BoundingRectangle; [Hand]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 150 }
function Hold-Mouse($seconds) { [Hand]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds ($seconds * 1000); [Hand]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
function Hold-Key($seconds) { [Hand]::keybd_event(0x78, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds ($seconds * 1000); [Hand]::keybd_event(0x78, 0, 2, [UIntPtr]::Zero) }
function Length-Of($file) { ((Get-Item $file).Length - 44) / 32000 }
function Helper { Get-CimInstance Win32_Process -Filter "ParentProcessId=$($script:running.Id)" | Where-Object { $_.CommandLine -like '*--ears*' } | Select-Object -First 1 }
function Log { @(Get-ChildItem "$data/logs" -Filter *.log -ErrorAction SilentlyContinue | ForEach-Object { $s = New-Object IO.StreamReader([IO.File]::Open($_.FullName, 'Open', 'Read', 'ReadWrite')); $s.ReadToEnd() -split "`r?`n"; $s.Close() }) }
# A list of files shows old sizes as long as somebody writes.
function Here { $sum = 0; if (Test-Path $ears) { foreach ($file in [IO.Directory]::GetFiles($ears)) { try { $open = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite, Delete'); $sum += $open.Length; $open.Close() } catch { } } }; $sum }
function Understood { @((Log) -match 'free ears: .* took').Count }
# By the clock of the log: this script may get its own turn much later.
function Delay($lines, $up) { if (($lines -match 'free ears: .* took')[-1] -match '(\d\d:\d\d:\d\d\.\d+) info') { ([datetime]::ParseExact($Matches[1], 'HH:mm:ss.fff', $null) - $up).TotalSeconds } }
function Wait-Understood($before, $what) {
    for ($up = Get-Date; ((Get-Date) - $up).TotalSeconds -lt 60; Start-Sleep -Milliseconds 100) { if ((Understood) -gt $before) { Say ('{0} was understood {1:F1} s after the button' -f $what, (Delay @(Log) $up)); return } }
    Problem "$what was never understood"
}
function Costs($seconds, $what) {
    $all = @(, @('app', $script:running.Id)); if ($helper = Helper) { $all += , @('helper', $helper.ProcessId) }
    $before = $all | ForEach-Object { (Get-Process -Id $_[1]).TotalProcessorTime.TotalSeconds }
    Start-Sleep $seconds
    $i = 0
    foreach ($one in $all) {
        $p = Get-Process -Id $one[1]
        Say ('{0}, {1}: processor {2:F2} % of the whole PC, working set {3:F0} MB, private {4:F0} MB, {5} threads, priority {6}' -f $what, $one[0], (($p.TotalProcessorTime.TotalSeconds - @($before)[$i++]) / $seconds / [Environment]::ProcessorCount * 100), ($p.WorkingSet64 / 1MB), ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, $p.PriorityClass)
    }
}

# ---- the download, cut off in the middle ----
Settings 'en'
Start-App "$Spoken/en"
Open-Page
Shot 'page-new'
(Wait-For 'Get his free ears' 5).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
$began = Get-Date
$shown = @()
while ((Here) -lt 150MB -and ((Get-Date) - $began).TotalSeconds -lt 300) {
    try { $shown += [int](Things | Where-Object { $_.Current.Name -eq 'His free ears' } | Select-Object -First 1).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value } catch { }
}
End-App
$cut = Here
Say "the page has shown $(($shown | Select-Object -Unique) -join ', ') %"
Say ('the app was killed after {0:F1} s with {1:F0} MB: {2}' -f ((Get-Date) - $began).TotalSeconds, ($cut / 1MB), ((Get-ChildItem $ears | ForEach-Object { "$($_.Name) $($_.Length)" }) -join ', '))
if (Test-Path "$ears/encoder-model.int8.onnx") { Problem 'a file that is not finished has its last name' }
Start-App "$Spoken/en"
$again = $script:running.StartTime
Open-Page
Shot 'page-coming'
Wait-For 'ears are on this PC' 900 | Out-Null
Say ('the app was started again, and at the latest {0:F0} s later everything was there' -f ((Get-Date) - $again).TotalSeconds)
$goesOn = (Log) -match 'goes on after'
if ($goesOn) { $goesOn | ForEach-Object { Say "    $_" } } else { Problem 'the download has begun again' }
Get-ChildItem $ears | ForEach-Object { Say "  $($_.Name) $($_.Length)" }

# ---- the try on the page ----
$file = Get-ChildItem "$Spoken/en" | Sort-Object Name | Select-Object -First 1
Point (Wait-For 'Hold and speak' 5)
$pressed = Get-Date
Hold-Mouse ((Length-Of $file.FullName) + 0.2)
$heard = Wait-For 'You: "' 90
Say ('the try-out, helper started for it: {0:F1} s from the press to the text, {1:F1} s of them spoken. {2}' -f ((Get-Date) - $pressed).TotalSeconds, (Length-Of $file.FullName), ($heard.Current.Name + ' ' + $heard.Current.HelpText))
Shot 'page-tried'
$helper = Helper
if (-not $helper) { Problem 'there is no helper' }
Say "helper: $($helper.CommandLine -replace '.*\\', '')"
(Get-Process -Id $helper.ProcessId).Modules | Where-Object { $_.ModuleName -match 'onnx|dxgi|dbghelp|sherpa' } | ForEach-Object { Say "  loaded $($_.FileName -replace '.*ears', '...ears')" }
Costs 30 'at rest'

# ---- beside a race ----
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
foreach ($language in (Get-ChildItem $Spoken -Directory | Sort-Object { $_.Name -ne 'en' }, Name).Name) {
    End-App
    Settings $language
    $race = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'scene=busy', 'at=1500', 'minutes=20' -PassThru
    Start-Sleep 4
    Start-App "$Spoken/$language" -hidden
    $since = Get-Date
    while (-not (Helper) -and ((Get-Date) - $since).TotalSeconds -lt 60) { Start-Sleep -Milliseconds 200 }
    if (-not (Helper)) { Problem "${language}: nobody woke the ears beside the race" }
    Say ('{0}: the helper was started {1:F0} s after the app' -f $language, ((Get-Date) - $script:running.StartTime).TotalSeconds)
    Start-Sleep 20
    if ($language -eq 'en') {
        Costs 30 'beside a race, silent'
        if ((Get-Process -Id (Helper).ProcessId).PriorityClass -ne 'Idle') { Problem 'the helper does not stand behind everybody else' }
    }
    $number = 0
    foreach ($file in Get-ChildItem "$Spoken/$language" -Filter *.wav | Sort-Object Name) {
        $number++
        $old = @(Log).Count
        Hold-Key ((Length-Of $file.FullName) + 0.15)
        $up = Get-Date
        Start-Sleep 7
        Shot "$language-$number"
        $news = @(Log | Select-Object -Skip ($old - 1) | Where-Object { $_ -match 'free ears|engineer:' })
        Say ('{0} {1} {2:F2} s after the button' -f $language, $file.Name, (Delay @($news) $up))
        $news | ForEach-Object { Say "    $_" }
    }
    if ($language -eq 'en') {
        # A second start shows the window of the first.
        Start-Process $App -ArgumentList '--data', "`"$data`""; Start-Sleep 5
        Say (Wait-For 'This app uses' 10).Current.Name
        Shot 'home'
    }
    Costs 20 "$language, after the questions"
    Log | Where-Object { $_ -match ' error ' } | ForEach-Object { Problem $_ }
    Stop-Process $race; Start-Sleep 1
}

# ---- the helper is killed, then the app, and between that a PC whose cores are all taken ----
End-App
New-Item -ItemType Directory -Force "$Out/same" | Out-Null
$first = (Get-ChildItem "$Spoken/en" | Sort-Object Name | Select-Object -First 1).FullName
1..6 | ForEach-Object { Copy-Item $first "$Out/same/$_.wav" }
# The second one is long, so that there is time to end the helper while it thinks.
$long = (Get-ChildItem "$Spoken/en" -Filter *.wav | Sort-Object Length | Select-Object -Last 1).FullName
Copy-Item $long "$Out/same/2.wav"
Settings 'en'
$race = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'scene=busy', 'at=1500', 'minutes=20' -PassThru
Start-Sleep 4
Start-App "$Out/same" -hidden
while (-not (Helper)) { Start-Sleep -Milliseconds 200 }
Start-Sleep 15
Stop-Process -Id (Helper).ProcessId -Force; Say 'the helper was killed between two questions'
$before = Understood
Hold-Key ((Length-Of $first) + 0.15)
Wait-Understood $before 'the question after that'
Start-Sleep 6
Hold-Key ((Length-Of $long) + 0.05); Start-Sleep -Milliseconds 450
if ($thinks = Helper) { Stop-Process -Id $thinks.ProcessId -Force; Say 'the helper was killed while it was thinking' }
Wait-Understood ($before + 1) 'the same question, given to a new helper'
Start-Sleep 6
Shot 'killed-while-thinking'
Log | Where-Object { $_ -match 'free ears|engineer:' } | Select-Object -Last 8 | ForEach-Object { Say "    $_" }
# As many threads as there are cores, and none of them ever gives way.
$greedy = 'public static class Greedy { public static void Run(int cores) { for (int i = 0; i < cores; i++) new System.Threading.Thread(() => { while (true) { } }).Start(); } }'
$busy = Start-Process powershell -ArgumentList '-NoProfile', '-Command', "`"Add-Type '$greedy'; [Greedy]::Run($([Environment]::ProcessorCount)); Start-Sleep 900`"" -WindowStyle Hidden -PassThru
Start-Sleep 8
$had = (Get-Process -Id $busy.Id).TotalProcessorTime.TotalSeconds; Start-Sleep 5
Say ('the greedy program has {0:F0} % of the whole PC' -f (((Get-Process -Id $busy.Id).TotalProcessorTime.TotalSeconds - $had) / 5 / [Environment]::ProcessorCount * 100))
1..4 | ForEach-Object { $before = Understood; Hold-Key ((Length-Of $first) + 0.15); Wait-Understood $before 'beside a program that takes every core, a question'; Start-Sleep 5 }
Log | Where-Object { $_ -match 'free ears: .* took' } | Select-Object -Last 4 | ForEach-Object { Say "    $_" }
$busy | Stop-Process -Force
$last = Helper
if (-not $last) { Problem 'no helper after the second kill' }
Stop-Process $script:running -Force; $script:running.WaitForExit(); $gone = Get-Date
while ((Get-Process -Id $last.ProcessId -ErrorAction SilentlyContinue) -and ((Get-Date) - $gone).TotalSeconds -lt 20) { Start-Sleep -Milliseconds 20 }
if (Get-Process -Id $last.ProcessId -ErrorAction SilentlyContinue) { Problem 'the helper lives longer than the app' } else { Say ('the app was killed, the helper was gone {0:F2} s later' -f ((Get-Date) - $gone).TotalSeconds) }

# ---- others write into the folder ----
Copy-Item "$env:SystemRoot/System32/version.dll" "$ears/dxgi.dll"; Copy-Item "$env:SystemRoot/System32/version.dll" "$ears/dbghelp.dll"
Start-App "$Out/same" -hidden
while (-not (Helper)) { Start-Sleep -Milliseconds 200 }
Start-Sleep 12
(Get-Process -Id (Helper).ProcessId).Modules | Where-Object { $_.ModuleName -match 'onnx|dxgi|dbghelp|version' } | ForEach-Object { Say "  beside foreign files: loaded $($_.FileName -replace '.*ears', '...ears')"; if ($_.FileName -match 'ears.(dxgi|dbghelp)') { Problem 'a foreign library was loaded' } }
try { [IO.File]::Open("$ears/encoder-model.int8.onnx", 'Open', 'Write', 'ReadWrite').Close(); Problem 'a file in use can be changed' } catch { Say 'a file in use cannot be changed' }
End-App; Start-Sleep 1
$stream = [IO.File]::Open("$ears/encoder-model.int8.onnx", 'Open', 'ReadWrite'); $stream.Position = 300000000; $byte = $stream.ReadByte(); $stream.Position = 300000000; $stream.WriteByte($byte -bxor 1); $stream.Close()
Start-App "$Out/same" -hidden
Start-Sleep 25
Say "one byte was changed: files left $(@(Get-ChildItem $ears -ErrorAction SilentlyContinue).Count)"
if ((Test-Path "$ears/encoder-model.int8.onnx") -or -not (Test-Path "$ears/decoder-model.int8.onnx")) { Problem 'not the changed file is gone, and only that one' }
if (-not (Log | Select-Object -Last 12 | Select-String 'encoder-model.int8.onnx is damaged')) { Problem 'the log does not name the changed file' }
End-App; Stop-Process $race
if ($failed) { $failed | ForEach-Object { Write-Output "PROBLEM $_" }; exit 1 }
