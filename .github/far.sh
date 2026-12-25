set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > t.ps1 <<'XXX'
$kind = 'iracing'; $program = 'iRacingSim64DX11'
$App = (Resolve-Path 'out/app/wesimracers.exe').Path
$Game = (Resolve-Path 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64').Path
New-Item -ItemType Directory -Force out/steps | Out-Null
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/$program.exe" -Force
$all = @{ True = @(); False = @() }; $own = @()
foreach ($round in 1, 2) {
    foreach ($debug in $true, $false) {
        $data = "$((Resolve-Path 'out/steps').Path)/$kind-$round-$debug"
        New-Item -ItemType Directory -Force $data | Out-Null
        $on = @{}
        foreach ($id in 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer') { $on[$id] = @{ on = $true } }
        @{ general = @{ firstRunDone = $true }; limits = @{ debug = $debug }; engineer = @{ on = $true; warningAccepted = 1 }; overlays = $on } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$data/settings.json"
        $running = Start-Process "$Game/$program.exe" -ArgumentList $kind, 'cars=64', 'at=1200', 'minutes=9' -PassThru
        Start-Sleep 4
        $p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
        Start-Sleep 190
        $before = $null
        $rows = @(Get-Content "$data/logs/wesimracers.log" | Select-String '^(\S+ \S+) info  trial ([\d.]+) ([\d.]+) (\d+) (\d+) (\d+) ([\d.]+) ([\d.]+)' | ForEach-Object { $g = $_.Matches[0].Groups; [pscustomobject]@{ At = $g[1].Value; Step = [double]$g[2].Value; Own = [double]$g[3].Value; G0 = [int]$g[4].Value; G1 = [int]$g[5].Value; G2 = [int]$g[6].Value; Pause = [double]$g[7].Value; Busy = [double]$g[8].Value } })
        for ($i = 12; $i -lt $rows.Count; $i++) {
            $row = $rows[$i]; $old = $rows[$i - 1]
            $all["$debug"] += $row.Step
            if ($debug) { $own += $row.Own }
            if ($row.Step -gt 2) { '   {0} Debug {1}: step {2:F2} ms, of it Debug {3:F3}, clean-ups {4}/{5}/{6} with {7:F2} ms, worker {8:F1} ms' -f $row.At, $debug, $row.Step, $row.Own, ($row.G0 - $old.G0), ($row.G1 - $old.G1), ($row.G2 - $old.G2), ($row.Pause - $old.Pause), ($row.Busy - $old.Busy) }
        }
        Stop-Process $p -Force; $p.WaitForExit(); $running.Kill(); Start-Sleep 2
    }
}
foreach ($debug in 'False', 'True') {
    $steps = @($all[$debug]) | Sort-Object
    'ALL {0}, Debug {1}: {2} seconds, half below {3:F2} ms, 90 % below {4:F2}, 99 % below {5:F2}, the longest {6:F2}' -f $kind, $debug, $steps.Count, $steps[[int]($steps.Count * 0.5)], $steps[[int]($steps.Count * 0.9)], $steps[[int]($steps.Count * 0.99)], $steps[-1]
}
$own = $own | Sort-Object
'OF IT DEBUG ITSELF, the longest piece of every second: half below {0:F3} ms, 90 % below {1:F3}, 99 % below {2:F3}, the longest {3:F3}' -f $own[[int]($own.Count * 0.5)], $own[[int]($own.Count * 0.9)], $own[[int]($own.Count * 0.99)], $own[-1]
XXX
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/steps
