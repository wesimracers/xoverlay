set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
echo "--- all tests of the app"
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "Passed|Failed|Error|Assert|Expected|Actual|   at Wsr" | cut -c1-220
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
echo "--- self-check"
out/app/wesimracers.exe --check out/check; echo "self-check ended with $?"
cut -c1-160 out/check/check.txt
echo "--- beside pretended games"
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
powershell -NoProfile -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games 2>&1 | cut -c1-220
rm -rf out/app
