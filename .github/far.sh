set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
export SAID="$(pwd -W)/said.txt"
cat > fall.ps1 <<'PS'
$how = $env:HOW
"starting with $how"
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting' ForceQueue 0
Start-Service WerSvc
$p = Start-Process "$pwd\out\app\wesimracers.exe" -ArgumentList $how -PassThru
$h = $p.Handle
$watch = [Diagnostics.Stopwatch]::StartNew()
"ended: $($p.WaitForExit(60000)) after $($watch.Elapsed.TotalSeconds) s with $('{0:x}' -f $p.ExitCode)"
Get-Process WerFault -ErrorAction SilentlyContinue | Out-String
Start-Sleep 15
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error', 'Windows Error Reporting', '.NET Runtime', 'Application Hang'; StartTime = (Get-Date).AddMinutes(-5) } -ErrorAction SilentlyContinue | ForEach-Object { "$($_.TimeCreated) $($_.ProviderName) $($_.Id): $($_.Message -replace '\s+', ' ')" }
PS
for how in --fall-hard --fall; do
  echo "== $how"
  HOW=$how pwsh -NoProfile -File fall.ps1 2>&1 | grep -v "^$" | cut -c1-500
  dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Trial" 2>&1 | grep -E "Passed!|Failed!|Assert|error" | cut -c1-200
  grep -E "^entry|^fault" said.txt | cut -c1-2600
done
rm -rf out/app
