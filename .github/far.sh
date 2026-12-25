set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build 2>&1 | grep -E "\[FAIL\]|^Total|Passed:|Failed:|Error Message" -A3 | cut -c1-260 | tail -40
cat > plain.ps1 <<'P'
$place = 'C:\Users\Public\wsr'; New-Item -ItemType Directory -Force $place | Out-Null
icacls $place /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null
Copy-Item "$PWD\tests\Wsr.App.Tests\bin\Release\net10.0-windows\win-x64" "$place\bin" -Recurse
$dotnet = (Get-Command dotnet).Source
$word = ConvertTo-SecureString ("Aa1!" + [guid]::NewGuid().ToString('N').Substring(0, 20)) -AsPlainText -Force
New-LocalUser 'anna' -Password $word -AccountNeverExpires | Out-Null; Add-LocalGroupMember -SID 'S-1-5-32-545' -Member 'anna'
@"
@echo off
set TEMP=$place\tmp
set TMP=%TEMP%
set USERPROFILE=C:\Users\anna
set LOCALAPPDATA=C:\Users\anna\AppData\Local
set APPDATA=C:\Users\anna\AppData\Roaming
set DOTNET_CLI_HOME=%TEMP%
mkdir %TEMP% 2>nul
cd /d $place\bin
"$dotnet" vstest Wsr.App.Tests.dll --TestCaseFilter:"FullyQualifiedName~Whoever_was_let_go|FullyQualifiedName~A_shared_folder" --logger:"console;verbosity=normal" > $place\plain.txt 2>&1
"@ | Set-Content -Encoding ascii "$place\go.cmd"
Start-Process cmd.exe -Credential (New-Object PSCredential("$env:COMPUTERNAME\anna", $word)) -LoadUserProfile -WorkingDirectory $place -ArgumentList '/c', "$place\go.cmd" -Wait
"--- as a user without administrator rights"; Get-Content "$place\plain.txt" | Select-Object -Last 25
P
powershell -NoProfile -ExecutionPolicy Bypass -File plain.ps1
true
