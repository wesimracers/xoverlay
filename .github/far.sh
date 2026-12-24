set -o pipefail
mkdir -p out
cat > scan.ps1 <<'PS'
$scanner = "$env:ProgramFiles/Windows Defender/MpCmdRun.exe"
Get-Service WinDefend | Format-List Name, Status, StartType | Out-String
Get-MpComputerStatus | Format-List AMRunningMode, AMServiceEnabled, AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureLastUpdated | Out-String
$p = Get-MpPreference
"paths: $($p.ExclusionPath) | extensions: $($p.ExclusionExtension) | processes: $($p.ExclusionProcess) | network: $($p.DisableScanningNetworkFiles)"
New-Item -ItemType Directory C:\scan | Out-Null
Copy-Item "$env:windir\System32\notepad.exe" C:\scan\clean.exe
[IO.File]::WriteAllText('C:\scan\test.txt', 'X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-' + 'ANTIVIRUS-TEST-FILE!$H+H*')
function Scan($what, $file) {
  $watch = [Diagnostics.Stopwatch]::StartNew()
  $said = & $scanner -Scan -ScanType 3 -File $file -DisableRemediation | Out-String
  "== $what : exit $LASTEXITCODE, $($watch.ElapsedMilliseconds) ms"
  ($said -split "`r?`n" | Where-Object { $_ }) -join ' | '
}
Scan 'with exclusions' 'C:\scan\clean.exe'
Remove-MpPreference -ExclusionPath 'C:\', 'D:\'
"paths now: $((Get-MpPreference).ExclusionPath)"
Scan 'back slashes' 'C:\scan\clean.exe'
Scan 'forward slashes' 'C:/scan/clean.exe'
Scan 'eicar' 'C:\scan\test.txt'
Scan 'folder' 'C:\scan'
Set-MpPreference -DisableRealtimeMonitoring $false
Start-Sleep 5
Get-MpComputerStatus | Format-List AMRunningMode, AntivirusEnabled, RealTimeProtectionEnabled | Out-String
Scan 'live on, clean' 'C:\scan\clean.exe'
Scan 'live on, eicar' 'C:\scan\test.txt'
Copy-Item "$env:windir\System32\notepad.exe" D:\a\clean.exe
Scan 'other drive' 'D:\a\clean.exe'
PS
pwsh -NoProfile -File scan.ps1 2>&1 | cut -c1-400
