set -o pipefail
mkdir -p out
export SAID="$(pwd -W)/said.txt"
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~UpdateInstall|FullyQualifiedName~Trial" --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed|^  Passed|Passed:|Failed:|Assert|Expected|Actual|Exception|Test.*line" | cut -c1-260
cat said.txt; echo
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > two.ps1 <<'PS'
New-Item -ItemType Directory C:\two | Out-Null
icacls C:\two /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' '*S-1-5-32-545:(CI)(WD,AD,WEA,WA)' '*S-1-3-0:(OI)(CI)(IO)F' | Out-Null
$built = (Get-ChildItem tests/Wsr.App.Tests/bin/Release -Recurse -Filter Wsr.App.Tests.dll | Select-Object -First 1).DirectoryName
Copy-Item -Recurse $built C:\two\tests
$word = ConvertTo-SecureString 'Throw-Away-2026!' -AsPlainText -Force
foreach ($name in 'anna', 'ben', 'carl') {
  $user = New-LocalUser $name -Password $word
  Add-LocalGroupMember -SID S-1-5-32-545 -Member $name -ErrorAction SilentlyContinue
  $user.SID.Value | Set-Content "C:\two\$name.id"
}
$dotnet = (Get-Command dotnet).Source
function As($name, $step) {
  $step | Set-Content C:\two\step.txt
  $who = New-Object System.Management.Automation.PSCredential $name, $word
  $p = Start-Process $dotnet -ArgumentList 'vstest', 'C:\two\tests\Wsr.App.Tests.dll', '--TestCaseFilter:FullyQualifiedName~TwoAccounts', '--logger:console;verbosity=normal' -Credential $who -LoadUserProfile -UseNewEnvironment -WorkingDirectory C:\two -RedirectStandardOutput "C:\two\out-$name.txt" -RedirectStandardError "C:\two\err-$name.txt" -PassThru
  if (-not $p.WaitForExit(120000)) { "${step}: hangs"; $p.Kill(); return }
  $said = Get-Content "C:\two\out-$name.txt" -Raw
  if ($said -match 'Passed!|Test Run Successful') { "${step}: ok" } else { "${step}: NOT OK"; $said; Get-Content "C:\two\err-$name.txt" -Raw }
}
As 'anna' 'anna shares'
As 'ben' 'ben joins'
As 'anna' 'anna goes on'
As 'anna' 'anna invites carl as it was'
As 'carl' 'carl tries'
As 'anna' 'anna invites carl'
As 'carl' 'carl joins'
As 'anna' 'anna reads carl'
As 'carl' 'carl looks in'
As 'ben' 'ben shuts anna out'
As 'anna' 'anna is out'
As 'ben' 'ben leaves'
As 'carl' 'carl makes it first'
As 'anna' 'anna does not trust it'
Get-Content C:\two\said-*.txt | Where-Object { $_ -match 'AGAIN|stays closed|after|^shared|^knowledge|^settings|^pace' }
PS
echo "--- three accounts"
pwsh -NoProfile -File two.ps1 2>&1 | cut -c1-900
