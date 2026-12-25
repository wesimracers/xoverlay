set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > t.ps1 <<'XXX'
$kind = 'iracing'; $program = 'iRacingSim64DX11'
Add-Type -Namespace Win -Name Beats -MemberDefinition '[DllImport("kernel32.dll")] public static extern int QueryProcessCycleTime(IntPtr process, out ulong beats);'
$cpu = Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0'
$beat = $cpu.'~MHz' * 1e6
"processor: $($cpu.ProcessorNameString), $([Environment]::ProcessorCount) cores"
function Worked($process) { $beats = [uint64]0; [void][Win.Beats]::QueryProcessCycleTime($process.Handle, [ref]$beats); $beats / $beat }
$App = (Resolve-Path 'out/app/wesimracers.exe').Path
$Game = (Resolve-Path 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64').Path
New-Item -ItemType Directory -Force out/steps | Out-Null
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
$all = @{}
foreach ($round in 1, 2, 3) {
    foreach ($debug in $false, $true) {
        $data = "$((Resolve-Path 'out/steps').Path)/$kind-$round-$debug"
        New-Item -ItemType Directory -Force $data | Out-Null
        $on = @{}
        foreach ($id in 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer') { $on[$id] = @{ on = $true } }
        @{ general = @{ firstRunDone = $true }; limits = @{ debug = $debug }; engineer = @{ on = $true; warningAccepted = 1 }; overlays = $on } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$data/settings.json"
        $running = Start-Process "$Game/$program.exe" -ArgumentList $kind, 'cars=64', 'at=1200', 'minutes=5' -PassThru
        Start-Sleep 4
        $p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
        Start-Sleep 18
        $from = @(Get-Content "$data/logs/wesimracers.log" | Select-String ' trial ').Count
        $threads = $p.Threads.Count
        $before = Worked $p; Start-Sleep 60; $worked = ((Worked $p) - $before) / 60 * 1000; $p.Refresh()
        $steps = @(Get-Content "$data/logs/wesimracers.log" | Select-String ' trial ([\d.]+) (\d+)' | Select-Object -Skip $from | ForEach-Object { [double]$_.Matches[0].Groups[1].Value }) | Sort-Object
        $all["$debug"] = @($all["$debug"]) + $steps
        '{0} round {1}, Debug {2}: longest step of each second: half below {3:F2} ms, nine of ten below {4:F2}, the longest {5:F2}; {6:F1} ms of a core per second, {7:F1} MB, {8} threads, debug folder: {9}' -f $kind, $round, $debug, $steps[[int]($steps.Count * 0.5)], $steps[[int]($steps.Count * 0.9)], $steps[-1], $worked, ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, (Test-Path "$data/debug")
        Stop-Process $p -Force; $p.WaitForExit(); $running.Kill(); Start-Sleep 2
    }
}
foreach ($debug in 'False', 'True') {
    $steps = @($all[$debug] | Where-Object { $_ }) | Sort-Object
    'ALL {0}, Debug {1}: {2} seconds, half below {3:F2} ms, 90 % below {4:F2}, 99 % below {5:F2}, the longest {6:F2}' -f $kind, $debug, $steps.Count, $steps[[int]($steps.Count * 0.5)], $steps[[int]($steps.Count * 0.9)], $steps[[int]($steps.Count * 0.99)], $steps[-1]
}
XXX
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/steps
