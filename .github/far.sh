set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > t.ps1 <<'EOF'
$ErrorActionPreference = 'Stop'
$App = Resolve-Path out/app/wesimracers.exe; $Game = Resolve-Path tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64
New-Item -ItemType Directory -Force out/run | Out-Null; $Out = Resolve-Path out/run
Add-Type -Namespace Win -Name Beats -MemberDefinition '[DllImport("kernel32.dll")] public static extern int QueryProcessCycleTime(IntPtr process, out ulong beats);'
$beat = (Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0').'~MHz' * 1e6
"processor: $((Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0').ProcessorNameString), $([Environment]::ProcessorCount) cores"
function Worked($process) { $beats = [uint64]0; [void][Win.Beats]::QueryProcessCycleTime($process.Handle, [ref]$beats); $beats / $beat }
foreach ($kind in @(@('iracing', 'iRacingSim64DX11'), @('lmu', 'Le Mans Ultimate'), @('rf2', 'rFactor2'))) {
    $name, $program = $kind
    Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
    $running = Start-Process "$Game/$program.exe" -ArgumentList $name, 'at=1200', 'minutes=6', "log=$Out/$name.txt" -PassThru
    Start-Sleep 4
    foreach ($debug in $false, $true) {
        $data = "$Out/$name-$debug"
        New-Item -ItemType Directory -Force $data | Out-Null
        $on = @{}
        foreach ($id in 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer') { $on[$id] = @{ on = $true } }
        @{ general = @{ firstRunDone = $true }; limits = @{ debug = $debug }; engineer = @{ warningAccepted = 1; talkLevel = 'Talkative' }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
        $p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
        Start-Sleep 15
        $before = Worked $p; $t = Get-Date; Start-Sleep 40; $worked = (Worked $p) - $before; $seconds = ((Get-Date) - $t).TotalSeconds; $p.Refresh()
        '{0} debug {1}: {2:F1} ms of a core per second, {3:F3} % of this PC, private {4:F1} MB, working set {5:F1} MB, {6} threads, {7} handles' -f $name, $debug, ($worked / $seconds * 1000), ($worked / $seconds / [Environment]::ProcessorCount * 100), ($p.PrivateMemorySize64 / 1MB), ($p.WorkingSet64 / 1MB), $p.Threads.Count, $p.HandleCount
        if ($debug -and $name -eq 'iracing') {
            # somebody wants to delete the folder while it is being written
            $folder = (Get-ChildItem "$data/debug")[0].FullName
            try { Rename-Item $folder "$folder-x" -ErrorAction Stop; 'the folder can be renamed while it is in use' } catch { "rename: $($_.Exception.Message)" }
        }
        # as a person closes it
        Start-Process $App -ArgumentList '--close' -Wait
        if (-not $p.WaitForExit(20000)) { 'it did not end'; Stop-Process $p }
        Get-ChildItem -Recurse "$data/debug" -ErrorAction SilentlyContinue | Where-Object { -not $_.PSIsContainer } | ForEach-Object { '   {0,10}  {1}' -f $_.Length, $_.FullName.Substring($data.Length) }
        Select-String -Path "$data/logs/*.log" -Pattern ' error | warn ' | ForEach-Object { $_.Line }
        Get-Content "$data/logs/wesimracers.log" | Select-String 'costs per second' | Select-Object -Last 2 | ForEach-Object { $_.Line.Substring(0, 220) }
        foreach ($wsr in Get-ChildItem "$data/recordings" -ErrorAction SilentlyContinue) { "links of $($wsr.Name): "; fsutil hardlink list $wsr.FullName }
    }
    $running.Kill(); Start-Sleep 2
}
EOF
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/run/*-False; for f in $(find out/run -name '*.log' -path '*logs*'); do :; done
