# Two Windows accounts use the finished program at the same time, each in his own Windows session with his own game, and share settings, laps and races.
# The second one is LocalService: an account that every Windows has, without rights of an administrator.
param([string]$app, [string]$games, [string]$out, [double]$minutes = 12, [int]$seed = 1)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $out | Out-Null
$out = (Resolve-Path $out).Path
$begin = Get-Date
$random = [Random]::new($seed)
$problems = [System.Collections.Generic.List[string]]::new()
function Say([string]$text) { $line = '{0,7:F2} {1}' -f ((Get-Date) - $begin).TotalMinutes, $text; Write-Host $line; Add-Content "$out\two.txt" $line }
function Problem([string]$text) { $problems.Add($text); Say "PROBLEM $text" }

$place = 'C:\two'
New-Item -ItemType Directory -Force $place | Out-Null
Copy-Item $app "$place\wesimracers.exe"
Copy-Item "$games\*" $place -Recurse -Force
Copy-Item "$place\Wsr.Pretender.exe" "$place\iRacingSim64DX11.exe"
icacls $place /grant '*S-1-5-32-545:(OI)(CI)RX' /Q | Out-Null

$me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$two = 'S-1-5-19'
$mine = "$env:LOCALAPPDATA\wesimracers"
$his = "$env:windir\ServiceProfiles\LocalService\AppData\Local\wesimracers"
$shared = "$env:ProgramData\wesimracers"
New-Item -ItemType Directory -Force $mine, $his | Out-Null
Set-Content "$mine\place.json" '{"Shares":true}'
Set-Content "$his\place.json" '{"Shares":true}'
$all = 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer', 'radar', 'wind'
$overlays = ($all | ForEach-Object { "`"$_`": { `"on`": true }" }) -join ', '
Set-Content "$mine\settings.json" "{ `"general`": { `"firstRunDone`": true, `"startHidden`": true, `"checkForUpdates`": false }, `"overlays`": { $overlays }, `"engineer`": { `"on`": true, `"warningAccepted`": 1, `"talkLevel`": `"Talkative`" }, `"stream`": { `"page`": { `"on`": true }, `"port`": 8765 } }"

# As the page General makes it: exactly these people, Windows itself and administrators.
$rights = [System.Security.AccessControl.DirectorySecurity]::new()
$rights.SetAccessRuleProtection($true, $false)
$rights.SetOwner([System.Security.Principal.SecurityIdentifier]::new($me))
foreach ($id in $me, $two, 'S-1-5-18', 'S-1-5-32-544') { $rights.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new([System.Security.Principal.SecurityIdentifier]::new($id), 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')) }
New-Item -ItemType Directory -Force $shared | Out-Null
Set-Acl $shared $rights

schtasks /create /f /tn wsr-app /ru 'NT AUTHORITY\LocalService' /sc once /st 23:59 /tr "$place\wesimracers.exe --background --no-sound" | Out-Null
# On this machine only the account of the test knows where .NET lies, and the pretend game needs it.
$net = if ($env:DOTNET_ROOT) { $env:DOTNET_ROOT } else { Split-Path (Get-Command dotnet).Source }
Set-Content "$place\game.cmd" "@set DOTNET_ROOT=$net`r`n@$place\iRacingSim64DX11.exe iracing scene=busy seed=7 event=8001 at=400 race=3600 minutes=600 window=no log=$place\his\game.txt"
New-Item -ItemType Directory -Force "$place\his" | Out-Null
icacls "$place\his" /grant '*S-1-5-19:(OI)(CI)M' /Q | Out-Null
icacls $net /grant '*S-1-5-32-545:(OI)(CI)RX' /Q | Out-Null
Say "dotnet at $net"
schtasks /create /f /tn wsr-game /ru 'NT AUTHORITY\LocalService' /sc once /st 23:59 /tr "$place\game.cmd" | Out-Null

function His([string]$name) { Get-Process $name -ErrorAction SilentlyContinue | Where-Object SessionId -eq 0 | Select-Object -First 1 }
function Mine([string]$name) { Get-Process $name -ErrorAction SilentlyContinue | Where-Object SessionId -ne 0 | Select-Object -First 1 }
function StartMine { Start-Process "$place\wesimracers.exe" '--background', '--no-sound' }
function StartHis { schtasks /run /tn wsr-app | Out-Null }
function Lives([string]$who) {
    for ($i = 0; $i -lt 40; $i++) { if ($who -eq 'mine') { $one = Mine wesimracers } else { $one = His wesimracers }; if ($one) { return $one }; Start-Sleep -Milliseconds 500 }
    return $null
}

# What does his account see of his game?
Set-Content "$place\look.ps1" @'
Add-Type -Namespace W -Name K -MemberDefinition '[DllImport("kernel32", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name); [DllImport("kernel32", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr OpenEventW(uint access, bool inherit, string name); [DllImport("user32", SetLastError=true)] public static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr handles, uint milliseconds, uint wake, uint flags); [DllImport("user32", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowW(string type, string name);'
$say = { param($t) Add-Content 'C:\two\his\look.txt' $t }
& $say ('session ' + [Diagnostics.Process]::GetCurrentProcess().SessionId + ' as ' + [Security.Principal.WindowsIdentity]::GetCurrent().Name)
for ($i = 0; $i -lt 12; $i++) {
  $m = [W.K]::OpenFileMappingW(4, $false, 'Local\IRSDKMemMapFileName'); $e = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
  $v = [W.K]::OpenEventW(0x100000, $false, 'Local\IRSDKDataValidEvent'); $f = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
  $w = [W.K]::MsgWaitForMultipleObjectsEx(0, [IntPtr]::Zero, 20, 0x1CFF, 4); $g = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
  $h = [W.K]::FindWindowW('wesimracers.host', $null)
  $p = (Get-Process iRacingSim64DX11, wesimracers -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + ' ' + $_.Id + ' in ' + $_.SessionId }) -join ', '
  & $say ('memory ' + $m + ' error ' + $e + '; event ' + $v + ' error ' + $f + '; wait ' + $w + ' error ' + $g + '; host window ' + $h + '; ' + $p)
  Start-Sleep 5
}
'@
schtasks /create /f /tn wsr-look /ru 'NT AUTHORITY\LocalService' /sc once /st 23:59 /tr "powershell -NoProfile -ExecutionPolicy Bypass -File $place\look.ps1" | Out-Null
Start-Process "$place\iRacingSim64DX11.exe" 'iracing', 'scene=busy', 'seed=7', 'event=8001', 'at=400', 'race=3600', 'minutes=600'
schtasks /run /tn wsr-game | Out-Null
StartMine
schtasks /run /tn wsr-look | Out-Null
Start-Sleep 6
StartHis
Start-Sleep 10
Say "mine: $((Lives mine).Id) in session $((Lives mine).SessionId); his: $((Lives his).Id) in session $((Lives his).SessionId); his game: $((His iRacingSim64DX11).Id)"
Say "marks: $((Get-ChildItem $shared -Filter 'used by *').Name -join ', ')"
if ((Get-ChildItem $shared -Filter 'used by *').Count -ne 2) { Problem 'not both use the shared folder' }

while (((Get-Date) - $begin).TotalMinutes -lt $minutes) {
    Start-Sleep $random.Next(12, 45)
    $what = $random.Next(6)
    switch ($what) {
        0 { Say 'mine is killed'; (Mine wesimracers) | Stop-Process -Force; Start-Sleep -Milliseconds $random.Next(0, 4000); StartMine }
        1 { Say 'his is killed'; (His wesimracers) | Stop-Process -Force; Start-Sleep -Milliseconds $random.Next(0, 4000); StartHis }
        2 { Say 'both are killed and start at the same moment'; Get-Process wesimracers -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1; StartMine; StartHis }
        3 { Say 'my game is closed and begins another race'; (Mine iRacingSim64DX11) | Stop-Process -Force; Start-Sleep 3; Start-Process "$place\iRacingSim64DX11.exe" 'iracing', 'scene=dry', "seed=$($random.Next(50))", "event=$($random.Next(8002, 8999))", 'at=700', 'race=1800', 'minutes=600' }
        4 { Say 'his game is closed and begins again'; (His iRacingSim64DX11) | Stop-Process -Force; Start-Sleep 3; schtasks /run /tn wsr-game | Out-Null }
        5 { Say 'nothing happens' }
    }
    if (-not (Lives mine)) { Problem 'my app does not run' }
    if (-not (Lives his)) { Problem 'his app does not run' }
}

foreach ($who in 'mine', 'his') { $one = Lives $who; if ($one) { Say "$who at the end: private $([int]($one.PrivateMemorySize64 / 1MB)) MB, $($one.HandleCount) handles, $($one.Threads.Count) threads" } }
Get-Process wesimracers, iRacingSim64DX11 -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 2
$files = Get-ChildItem $shared -Recurse -File
Say "$($files.Count) files in the shared folder"
foreach ($file in $files | Where-Object Extension -eq '.json') {
    try { Get-Content $file.FullName -Raw | ConvertFrom-Json | Out-Null } catch { Problem "$($file.FullName.Substring($shared.Length)) is damaged: $($_.Exception.Message)" }
    $people = (Get-Acl $file.FullName).Access | ForEach-Object { $_.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value }
    if ($two -notin $people -or $me -notin $people) { Problem "$($file.FullName.Substring($shared.Length)) is not open to both: $($people -join ' ')" }
}
foreach ($one in @(@('mine', $mine), @('his', $his))) {
    $log = Get-ChildItem "$($one[1])\logs" -Filter *.log -ErrorAction SilentlyContinue
    if (-not $log) { Problem "$($one[0]): no log"; continue }
    Copy-Item $log.FullName "$out\$($one[0]).log"
    $lines = Get-Content $log.FullName
    Say "$($one[0]): $(($lines | Select-String 'wesimracers 1').Count) starts, $(($lines | Select-String 'taken up').Count) times taken up, connected $(($lines | Select-String 'connected to').Count) times"
    $lines | Select-String ' error | warn ' | ForEach-Object { ($_.Line -replace '^[0-9: .-]+', '') } | Group-Object | Sort-Object Count -Descending | ForEach-Object { Say "   $($_.Count) x $($_.Name)" }
}
Get-ChildItem $shared -Recurse -File | Select-Object -First 200 | ForEach-Object { Add-Content "$out\files.txt" "$($_.Length) $($_.FullName.Substring($shared.Length))" }
Copy-Item "$place\his\game.txt" "$out\his-game.txt" -ErrorAction SilentlyContinue
Copy-Item "$place\his\look.txt" "$out\his-look.txt" -ErrorAction SilentlyContinue
if (Test-Path "$his\crash.json") { Problem 'his app has fallen over'; Copy-Item "$his\crash.json" "$out\his-crash.json" }
if (Test-Path "$mine\crash.json") { Copy-Item "$mine\crash.json" "$out\my-crash.json"; Say 'mine has a note about a crash' }
Say "$($problems.Count) problems"
exit [Math]::Min(1, $problems.Count)
