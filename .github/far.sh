set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E " error |rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~UpdateInstall" 2>&1 | tail -12 | cut -c1-300
dotnet publish src/Wsr.App -c Release -o new -v q --nologo 2>&1 | grep -E "error|warning" | sort -u
cp src/Wsr.Core/Util/SharedLogins.cs keep1; cp src/Wsr.App/Host/AppHost.cs keep2
perl -0pi -e 's/if \(own\.Read\(CodeName\) is not \{ \} code \|\| SafeFile\.WrittenAt\(_path\) is not \{ \} written\) return null;/if (own.Read(CodeName) is not { } code) return null;\n            var written = File.GetLastWriteTimeUtc(_path);/' src/Wsr.Core/Util/SharedLogins.cs
perl -0pi -e 's/ServiceState state;\s*try\s*\{\s*service\.Check\(\);\s*isWatched \|= service\.NeedsEveryFrame;\s*state = service\.State;\s*\}\s*catch \(Exception error\)\s*\{.*?\}\s*if \(state/service.Check();\n            isWatched |= service.NeedsEveryFrame;\n            var state = service.State;\n            if (state/s' src/Wsr.App/Host/AppHost.cs
git diff --stat; git diff | head -60
dotnet publish src/Wsr.App -c Release -o old -v q --nologo 2>&1 | grep -E "error|warning" | sort -u
cp keep1 src/Wsr.Core/Util/SharedLogins.cs; cp keep2 src/Wsr.App/Host/AppHost.cs
cat > accounts.ps1 <<'P'
$ErrorActionPreference = 'Continue'
$place = 'C:\Users\Public\wsr'; New-Item -ItemType Directory -Force $place | Out-Null
icacls $place /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null
Copy-Item "$PWD\tests\Wsr.App.Tests\bin\Release\net10.0-windows\win-x64" "$place\bin" -Recurse
Copy-Item "$PWD\new" "$place\new" -Recurse; Copy-Item "$PWD\old" "$place\old" -Recurse
$dotnet = (Get-Command dotnet).Source
$word = ConvertTo-SecureString ("Aa1!" + [guid]::NewGuid().ToString('N').Substring(0, 20)) -AsPlainText -Force
$who = @{}
foreach ($name in 'anna', 'ben', 'eve') { New-LocalUser $name -Password $word -AccountNeverExpires | Out-Null; Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $name; $who[$name] = New-Object PSCredential("$env:COMPUTERNAME\$name", $word) }
@"
@echo off
set ROLE=%1
set TEMP=$place\tmp-%2
set TMP=%TEMP%
set USERPROFILE=C:\Users\%2
set LOCALAPPDATA=C:\Users\%2\AppData\Local
set APPDATA=C:\Users\%2\AppData\Roaming
set DOTNET_CLI_HOME=%TEMP%
mkdir %TEMP% 2>nul
cd /d $place\bin
"$dotnet" vstest Wsr.App.Tests.dll --TestCaseFilter:FullyQualifiedName~TemporaryAccounts > $place\log-%1.txt 2>&1
"@ | Set-Content -Encoding ascii "$place\go.cmd"
function Go($role, $name) {
  $p = Start-Process cmd.exe -Credential $who[$name] -LoadUserProfile -WorkingDirectory $place -ArgumentList '/c', "$place\go.cmd", $role, $name -PassThru -Wait
  if (-not (Select-String -Path "$place\accounts.txt" -Pattern "^${role}: " -Quiet -ErrorAction SilentlyContinue)) { "$role said nothing, exit $($p.ExitCode)"; Get-Content "$place\log-$role.txt" -ErrorAction SilentlyContinue | Select-Object -Last 15 }
}
@"
@echo off
set TEMP=$place\tmp-%2
set TMP=%TEMP%
set USERPROFILE=C:\Users\%2
set LOCALAPPDATA=C:\Users\%2\AppData\Local
set APPDATA=C:\Users\%2\AppData\Roaming
mkdir %TEMP% 2>nul
if not exist %LOCALAPPDATA%\wesimracers mkdir %LOCALAPPDATA%\wesimracers
echo { "general": { "firstRunDone": true }, "engineer": { "on": true, "warningAccepted": 9 } } > %LOCALAPPDATA%\wesimracers\settings.json
del /q %LOCALAPPDATA%\wesimracers\logs\*.log 2>nul
start "" $place\%1\wesimracers.exe --background --no-sound
ping -n 26 127.0.0.1 >nul
taskkill /f /im wesimracers.exe >nul 2>&1
ping -n 3 127.0.0.1 >nul
copy /b %LOCALAPPDATA%\wesimracers\logs\*.log $place\diary-%1.txt >nul
"@ | Set-Content -Encoding ascii "$place\app.cmd"
function App($which, $name) {
  Start-Process cmd.exe -Credential $who[$name] -LoadUserProfile -WorkingDirectory $place -ArgumentList '/c', "$place\app.cmd", $which, $name -Wait
  "--- the diary of $name with the $which program"; Get-Content "$place\diary-$which.txt" -ErrorAction SilentlyContinue | ForEach-Object { $_.Substring(0, [Math]::Min(260, $_.Length)) } | Select-Object -First 30
}
$shared = 'C:\ProgramData\wesimracers'
function Clean { takeown /f $shared /r /d y | Out-Null; icacls $shared /reset /t | Out-Null; Remove-Item $shared -Recurse -Force }
Go 'eve-plants' 'eve'; Go 'anna-finds-it' 'anna'; Clean
Go 'eve-plants-an-invitation' 'eve'; Go 'anna-finds-it' 'anna'; Clean
Go 'eve-plants-for-everybody' 'eve'; Go 'anna-finds-it' 'anna'; Clean
Go 'anna-shares' 'anna'
Go 'eve-looks' 'eve'; Go 'ben-joins' 'ben'
Go 'anna-sees-it' 'anna'; Go 'anna-closes-the-door' 'anna'
Go 'ben-is-out' 'ben'
"--- what they said"; Get-Content "$place\accounts.txt"
App 'old' 'ben'
App 'new' 'ben'
P
powershell -NoProfile -ExecutionPolicy Bypass -File accounts.ps1
dotnet run --project tools/Wsr.Lab -c Release -- pages out/pages only=first-invited,first-people 2>&1 | tail -5
