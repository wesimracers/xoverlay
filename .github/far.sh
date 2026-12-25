set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u
cat > try.ps1 <<'PS'
$app = (Resolve-Path out/app/wesimracers.exe).Path
$data = Join-Path (Get-Location) 'out/data'
New-Item -ItemType Directory -Force $data | Out-Null
icacls $data /grant 'Users:(OI)(CI)F' | Out-Null
$first = Start-Process $app -ArgumentList '--data', $data, '--no-sound', '--background' -PassThru
Start-Sleep 5
"first runs: $(-not $first.HasExited), id $($first.Id), elevated: $(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))"
$began = Get-Date
$out = Join-Path (Get-Location) 'out/second.txt'
# As a normal user, like a double click beside a copy that was started as administrator.
$command = "cmd /c `"`"$app`" --data `"$data`" --no-sound & echo %errorlevel% > `"$out`"`""
Set-Content second.cmd "@echo off`r`nwhoami /groups | findstr Mandatory > `"$out`"`r`n`"$app`" --data `"$data`" --no-sound`r`necho ended with %errorlevel% >> `"$out`"`r`n"
runas /trustlevel:0x20000 "$((Resolve-Path second.cmd).Path)"
Start-Sleep 15
"second:"; Get-Content $out -ErrorAction SilentlyContinue
"copies now: $((Get-Process wesimracers -ErrorAction SilentlyContinue | Measure-Object).Count)"
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t); [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr w); [DllImport("user32")] public static extern IntPtr GetForegroundWindow(); [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr w, out uint p); }'
$p = 0; [void][W]::GetWindowThreadProcessId([W]::GetForegroundWindow(), [ref]$p); "in front: $((Get-Process -Id $p).ProcessName) $p"
"errors in the log of Windows:"
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $began } -ErrorAction SilentlyContinue | Where-Object { $_.LevelDisplayName -eq 'Error' } | ForEach-Object { $_.Message.Substring(0, [Math]::Min(700, $_.Message.Length)) }
"the same once more, with full rights:"
$third = Start-Process $app -ArgumentList '--data', $data, '--no-sound' -PassThru; Start-Sleep 5; "third ended: $($third.HasExited) with $($third.ExitCode)"
$p = 0; [void][W]::GetWindowThreadProcessId([W]::GetForegroundWindow(), [ref]$p); "in front: $((Get-Process -Id $p).ProcessName) $p"
Get-Content out/data/logs/*.log | Select-Object -Last 12
Stop-Process -Id $first.Id
PS
powershell -NoProfile -ExecutionPolicy Bypass -File try.ps1
rm -rf out/app out/data
