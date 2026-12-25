$ErrorActionPreference = 'Continue'
try { Confirm-SecureBootUEFI } catch { "secure boot: $_" }
bcdedit /enum '{current}' | Select-String 'testsigning|hypervisor|description'
Invoke-WebRequest 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe' -OutFile vigem.exe
Get-AuthenticodeSignature vigem.exe | Format-List Status, SignerCertificate
$p = Start-Process ./vigem.exe -ArgumentList '/quiet', '/norestart', '/log', 'vigem.log' -PassThru
if (-not $p.WaitForExit(120000)) { 'the installer hangs'; $p.Kill() }
"installer said $($p.ExitCode)"
Get-Content vigem.log* -Tail 30 -ErrorAction SilentlyContinue
Get-PnpDevice | Where-Object { $_.FriendlyName -match 'ViGEm|Virtual Gamepad|Nefarius' } | Format-List Status, FriendlyName, InstanceId, Problem
pnputil /enum-drivers | Select-String -Context 3,6 'Nefarius|ViGEm'
E2=1
