set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
echo "--- all tests of the app"
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName!~TwoAccounts" 2>&1 | grep -E "Passed|Failed|Error|Assert|Expected|Actual|   at Wsr" | cut -c1-220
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
As 'carl' 'carl looks in'
As 'ben' 'ben shuts anna out'
As 'anna' 'anna is out'
As 'ben' 'ben leaves'
As 'carl' 'carl makes it first'
As 'anna' 'anna does not trust it'
PS
echo "--- three accounts"
pwsh -NoProfile -File two.ps1 2>&1 | cut -c1-300
echo "--- the program"
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
ls -l out/app/wesimracers.exe
cat > install.ps1 <<'PS'
$ErrorActionPreference = 'stop'
function Run($file, $arguments) {
  $p = Start-Process $file -ArgumentList $arguments -PassThru
  if (-not $p.WaitForExit(60000)) { $p.Kill(); throw "'$arguments' did not finish." }
  $p.ExitCode
}
$program = "$env:LOCALAPPDATA/Programs/wesimracers/wesimracers.exe"
$places = $program, "$env:APPDATA/Microsoft/Windows/Start Menu/Programs/wesimracers.lnk", 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/wesimracers'
if ((Run out/app/wesimracers.exe '--hello') -ne 77) { throw 'It does not start.' }
# In a folder with downloads anything may lie beside it, also libraries with the names of Windows' own.
$strange = New-Item -ItemType Directory "$env:RUNNER_TEMP/strange"
Copy-Item out/app/wesimracers.exe $strange
foreach ($name in 'version', 'bcrypt', 'crypt32', 'iphlpapi', 'winhttp', 'dwmapi') { 'no library' | Set-Content "$strange/$name.dll" }
if ((Run "$strange/wesimracers.exe" '--hello') -ne 77) { throw 'It takes libraries from its own folder.' }
if ((Run out/app/wesimracers.exe '--install', '--silent') -ne 0) { throw 'It could not be installed.' }
if ((Test-Path $places) -contains $false) { throw 'Something is missing after installing.' }
Start-Process $program
Start-Sleep 5
if ((Run $program '--uninstall', '--silent', '--delete-data') -ne 0) { throw 'It could not be removed.' }
if ((Test-Path ($places + "$env:LOCALAPPDATA/wesimracers")) -contains $true) { throw 'Something was left behind.' }
'installed, started, removed'
PS
pwsh -NoProfile -File install.ps1 2>&1 | cut -c1-300
cat > scan.ps1 <<'PS'
$ErrorActionPreference = 'stop'
$scanner = "$env:ProgramFiles/Windows Defender/MpCmdRun.exe"
# With any other slashes in the path it answers "was skipped", and nobody has looked at the program.
$said = & $scanner -Scan -ScanType 3 -File "$pwd\out\app\wesimracers.exe" -DisableRemediation | Out-String
Write-Output $said
if ($said -notmatch 'found no threats') { throw 'The virus scanner did not call the program clean. Do not release it.' }
exit 0
PS
pwsh -NoProfile -File scan.ps1 2>&1 | cut -c1-300; echo "scanner step: $?"
rm -rf out/app
