$ErrorActionPreference = "Stop"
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
if (Get-Process wesimracers -ErrorAction Ignore | Where-Object { -not $_.WaitForExit(1500) }) { throw 'It was closed, but it does not end.' }

