# The PC shuts down while the app runs: does the backup of today get done in time, and does the app end by itself?
# Windows is not really switched off. The window of the app gets the two messages that Windows sends then, and nothing outside of the folder is touched.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$App = (Resolve-Path $App).Path
if (Test-Path $Out) { throw "$Out is there already. Choose a new folder." }
$Out = (New-Item -ItemType Directory $Out).FullName
$data = "$Out\data"; $safe = "$Out\safe"
New-Item -ItemType Directory $data, $safe, "$data\Documents\iRacing\setups\car" | Out-Null
'[Graphics]' | Set-Content "$data\Documents\iRacing\app.ini"
1..3000 | ForEach-Object { "setup $_" * 40 | Set-Content "$data\Documents\iRacing\setups\car\$_.sto" }
@{ to = 1; folder = $safe; 'at-the-end' = $true } | ConvertTo-Json | Set-Content "$data\backup.json"

Add-Type -Namespace Ends -Name Windows -MemberDefinition @'
[DllImport("user32", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string name, string title);
[DllImport("user32")] public static extern System.IntPtr SendMessageTimeout(System.IntPtr window, uint message, System.IntPtr w, System.IntPtr l, uint flags, uint milliseconds, out System.IntPtr answer);
[DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool ShutdownBlockReasonQuery(System.IntPtr window, System.Text.StringBuilder reason, ref uint length);
'@
$p = Start-Process $App -ArgumentList '--data', $data, '--background', '--no-sound' -PassThru
$window = [IntPtr]::Zero
foreach ($try in 1..100) {
    # $null would become an empty title.
    $window = [Ends.Windows]::FindWindow('wesimracers.host', [NullString]::Value)
    if ($window -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 100
}
if ($window -eq [IntPtr]::Zero) { Get-Content "$data\logs\*.log"; throw 'The app has no window.' }
Start-Sleep 3
$answer = [IntPtr]::Zero
[void][Ends.Windows]::SendMessageTimeout($window, 0x11, [IntPtr]::Zero, [IntPtr]::Zero, 0, 5000, [ref]$answer)
if ($answer -ne [IntPtr]1) { throw "Windows may not end: $answer" }
$reason = New-Object System.Text.StringBuilder 256; $length = [uint32]256
if (-not [Ends.Windows]::ShutdownBlockReasonQuery($window, $reason, [ref]$length)) { throw 'The driver does not hear why it takes a moment.' }
"Windows shows: $reason"
$watch = [Diagnostics.Stopwatch]::StartNew()
[void][Ends.Windows]::SendMessageTimeout($window, 0x16, [IntPtr]1, [IntPtr]::Zero, 0, 60000, [ref]$answer)
if (-not $p.WaitForExit(15000)) { $p.Kill(); throw 'The app does not end.' }
'{0:F1} seconds from the message to the end' -f $watch.Elapsed.TotalSeconds
Get-Content "$data\logs\*.log"
$found = Get-ChildItem $safe -Recurse -Filter *.zip
$found | Select-Object @{ n = 'Program'; e = { $_.Directory.Name } }, Name, Length | Format-Table -AutoSize
if ($found.Directory.Name -notcontains 'iRacing') { throw 'There is no backup of iRacing.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead(($found | Where-Object { $_.Directory.Name -eq 'iRacing' }).FullName)
if ($zip.Entries.Count -ne 3002) { throw "$($zip.Entries.Count) files are in it, and not 3002." }
$zip.Dispose()
if ((Get-Content "$data\backup.json" -Raw | ConvertFrom-Json).'is-open') { throw 'It counts as cut short.' }
'The backup was done in time.'
