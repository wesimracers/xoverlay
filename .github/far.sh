set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Pretender -c Release -v q --nologo 2>&1 | grep -E " error |rror\(s\)" | sort -u
dotnet publish src/Wsr.App -c Release -o out/app -v q --nologo 2>&1 | grep -E "error|warning" | sort -u
cat > witness.ps1 <<'P'
$ErrorActionPreference = 'Continue'
$app = "$PWD\out\app\wesimracers.exe"; $game = "$PWD\tools\Wsr.Pretender\bin\Release\net10.0-windows\win-x64"
# iRacing's page is not to be asked by a machine: its names lead to this PC. That it was asked for is seen all the same.
Add-Content C:\Windows\System32\drivers\etc\hosts "`n127.0.0.1 www.iracing.com`n127.0.0.1 iracing.com`n127.0.0.1 s100.iracing.com`n"
wevtutil sl Microsoft-Windows-DNS-Client/Operational /e:true
$docs = [Environment]::GetFolderPath('MyDocuments'); $home2 = $env:USERPROFILE; $own = "$env:LOCALAPPDATA\wesimracers"
New-Item -ItemType Directory -Force "$docs\iRacing\setups\ferrari296gt3\Monza", "$docs\iRacing\telemetry", "$docs\iRacing\lapfiles", $own, "$home2\Downloads" | Out-Null
'[Misc]' | Set-Content "$docs\iRacing\app.ini"; 'mine' | Set-Content "$docs\iRacing\setups\ferrari296gt3\Monza\mine.sto"; 'old' | Set-Content "$home2\Downloads\VRS_26S4AB_992GT3R_NECw9_Q_1Lap.sto"
'{ "general": { "firstRunDone": true } }' | Set-Content -Encoding ascii "$own\settings.json"
function Marks { Get-ChildItem "$docs\iRacing", "$home2\Downloads" -Recurse -File | ForEach-Object { "$($_.FullName) $((Get-FileHash $_.FullName).Hash.Substring(0, 12)) $($_.LastWriteTimeUtc.Ticks)" } }
$before = Marks
reg export HKCU before.reg /y | Out-Null
$start = Get-Date
$talks = @{}; $ears = @{}
function Watch($p, $seconds) {
  $end = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $end) {
    foreach ($c in Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue) { if ($c.State -eq 'Listen') { $ears["tcp $($c.LocalAddress):$($c.LocalPort)"] = 1 } else { $talks["$($c.RemoteAddress):$($c.RemotePort)"] = 1 + $talks["$($c.RemoteAddress):$($c.RemotePort)"] } }
    foreach ($u in Get-NetUDPEndpoint -OwningProcess $p.Id -ErrorAction SilentlyContinue) { $ears["udp $($u.LocalAddress):$($u.LocalPort)"] = 1 }
    Start-Sleep -Milliseconds 150
  }
}
$p = Start-Process $app -ArgumentList '--background' -PassThru
Watch $p 45
"after 45 s without a game: talks $($talks.Keys -join ', ') | ears $($ears.Keys -join ', ')"
Copy-Item "$game\Wsr.Pretender.exe" "$game\iRacingSim64DX11.exe" -Force
$g = Start-Process "$game\iRacingSim64DX11.exe" -ArgumentList 'iracing', 'at=0', 'minutes=4', 'race=150', "log=$PWD\out\game.txt" -PassThru
Watch $p 235
"after a race: talks $($talks.Keys -join ', ') | ears $($ears.Keys -join ', ')"
if (-not $g.HasExited) { $g.Kill() }
Watch $p 60
"a minute after the game: talks $($talks.Keys -join ', ') | ears $($ears.Keys -join ', ')"
$id = $p.Id
& $app --quit; Start-Sleep 8
"ended: $($p.HasExited)"
"--- names that the app has asked for"
Get-WinEvent -LogName Microsoft-Windows-DNS-Client/Operational -ErrorAction SilentlyContinue | Where-Object { $_.ProcessId -eq $id } | ForEach-Object { if ($_.Message -match 'name ([^\s,]+)') { $Matches[1] } } | Group-Object | ForEach-Object { "$($_.Count) x $($_.Name)" }
"--- his own files: changed, new or gone"
Compare-Object $before (Marks) | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }
"--- files written since the start, outside of its own folder"
Get-ChildItem $home2, $env:ProgramData, "$env:windir\Temp" -Recurse -Force -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $start -and -not $_.FullName.StartsWith($own) -and $_.FullName -notmatch '\\Microsoft\\(Windows|Diagnosis|Search|Edge|EdgeUpdate|Network|PowerShell|Event Viewer|Provisioning|SmsRouter)|\\Packages\\|NTUSER|UsrClass|\\Temp\\__PSScript|actions-runner|\\\.nuget|\\Docker|VBCSCompiler|\\WER\\|USOShared' } | ForEach-Object { $_.FullName } | Select-Object -First 60
"--- in its own folder"
Get-ChildItem $own -Recurse -File | ForEach-Object { "$($_.FullName.Substring($own.Length)) $($_.Length)" } | Select-Object -First 60
"--- registry of this user"
reg export HKCU after.reg /y | Out-Null
Compare-Object (Get-Content before.reg) (Get-Content after.reg) | Where-Object { $_.InputObject -notmatch 'UserAssist|MuiCache|FeatureUsage|Notifications|CloudStore|hex' } | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" } | Select-Object -First 60
"--- messages that the game has got"
Get-Content "$PWD\out\game.txt" | Select-Object -First 40
"--- the diary"
Get-Content "$own\logs\*.log"
"--- words that must not be in it"
Select-String -Path "$own\logs\*.log" -Pattern ([regex]::Escape($env:USERNAME)), ([regex]::Escape($env:COMPUTERNAME)) | Select-Object -First 5
P
powershell -NoProfile -ExecutionPolicy Bypass -File witness.ps1
rm -rf out/app
