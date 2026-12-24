set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
export SAID="$(pwd -W)/said.txt"
cat > fall.ps1 <<'PS'
param($how)
"WER: $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting' -ErrorAction SilentlyContinue | Out-String).Trim())"
Get-Service WerSvc | Out-String
$p = Start-Process "$pwd\out\app\wesimracers.exe" -ArgumentList $how -PassThru
$p.WaitForExit(30000); "ended with $('{0:x}' -f $p.ExitCode)"
Start-Sleep 12
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-3) } -ErrorAction SilentlyContinue | Select-Object -First 6 | ForEach-Object { "$($_.ProviderName) $($_.Id): $($_.Message -replace '\s+', ' ')".Substring(0, [Math]::Min(400, "$($_.ProviderName) $($_.Id): $($_.Message -replace '\s+', ' ')".Length)) }
PS
for how in --fall --fall-hard; do
  echo "== $how"
  pwsh -NoProfile -File fall.ps1 $how 2>&1 | grep -v "^$" | cut -c1-500
  dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Trial" 2>&1 | grep -E "Passed!|Failed!|Assert|error" | cut -c1-200
  cut -c1-2600 said.txt
done
echo "== links"
LINKS=1 dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Trial" 2>&1 | grep -E "Passed!|Failed!|Assert|error" | cut -c1-200
grep address said.txt
rm -rf out/app
