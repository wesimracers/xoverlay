set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E " error |rror\(s\)" | sort -u
cat > accounts.ps1 <<'P'
$ErrorActionPreference = 'Continue'
$place = 'C:\Users\Public\wsr'; New-Item -ItemType Directory -Force $place | Out-Null
icacls $place /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null
Copy-Item "$PWD\tests\Wsr.App.Tests\bin\Release\net10.0-windows\win-x64" "$place\bin" -Recurse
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
$shared = 'C:\ProgramData\wesimracers'
Go 'eve-plants' 'eve'; Go 'anna-finds-it' 'anna'
takeown /f $shared /r /d y | Out-Null; icacls $shared /reset /t | Out-Null; Remove-Item $shared -Recurse -Force
Go 'eve-plants-an-invitation' 'eve'; Go 'anna-finds-it' 'anna'
takeown /f $shared /r /d y | Out-Null; icacls $shared /reset /t | Out-Null; Remove-Item $shared -Recurse -Force
Go 'anna-shares' 'anna'
"--- the list of the shared folder"; icacls $shared
Go 'eve-looks' 'eve'; Go 'ben-joins' 'ben'
"--- the list after ben has joined"; icacls $shared; (Get-Acl $shared).Owner
Go 'anna-sees-it' 'anna'; Go 'anna-closes-the-door' 'anna'
"--- the list after ben had to go"; icacls $shared; (Get-Acl $shared).Owner; icacls "$shared\settings.json"
Go 'ben-is-out' 'ben'
"--- what they said"; Get-Content "$place\accounts.txt"
P
powershell -NoProfile -ExecutionPolicy Bypass -File accounts.ps1
