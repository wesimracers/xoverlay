set -o pipefail
mkdir -p out
git worktree add -q ../base HEAD && cp old.patch ../base/ && (cd ../base && git apply old.patch) || exit 1
(cd ../base && dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u)
dotnet publish src/Wsr.App -c Release -o app-new -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > cost.ps1 <<'PS'
$ErrorActionPreference = 'Stop'
Add-Type -Namespace Win -Name Beats -MemberDefinition '[DllImport("kernel32.dll")] public static extern int QueryProcessCycleTime(IntPtr process, out ulong beats);'
$beat = (Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0').'~MHz' * 1e6
function Worked($process) { $beats = [uint64]0; [void][Win.Beats]::QueryProcessCycleTime($process.Handle, [ref]$beats); $beats / $beat }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$PWD/out/$name.png")
}
$game = Resolve-Path 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64'
$ids = 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer'
$sums = @{}
foreach ($round in 1, 2, 3) {
    foreach ($kind in @(@('iracing', 'iRacingSim64DX11'), @('lmu', 'Le Mans Ultimate'))) {
        foreach ($what in @(@('old', '../base/app/wesimracers.exe', $false), @('new, same settings', 'app-new/wesimracers.exe', $false), @('new, start sizes', 'app-new/wesimracers.exe', $true))) {
            $name, $program = $kind; $title, $exe, $start = $what
            $data = Join-Path $PWD "data/$round-$name-$($title -replace '[ ,]','')"
            New-Item -ItemType Directory -Force $data | Out-Null
            $on = @{}
            foreach ($id in $ids) { $on[$id] = @{ on = $true }; if ($start) { $on[$id].textSize = $(switch ($id) { 'map' { 1.6 } 'tyres' { 1.2 } default { 1.1 } }) } }
            @{ format = 1; general = @{ firstRunDone = $true }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
            Copy-Item "$game/Wsr.Pretender.exe" "$game/$program.exe" -Force
            $running = Start-Process "$game/$program.exe" -ArgumentList $name, 'at=1200', 'minutes=5' -PassThru
            Start-Sleep 5
            $p = Start-Process (Resolve-Path $exe) -ArgumentList '--data', "`"$data`"", '--background' -PassThru
            Start-Sleep 12
            $before = Worked $p; Start-Sleep 20; $worked = (Worked $p) - $before; $p.Refresh()
            $percent = $worked / 20 / [Environment]::ProcessorCount * 100
            $key = "$name $title"
            if (-not $sums[$key]) { $sums[$key] = @() }
            $sums[$key] += $percent
            '{0} round {1}: {2:F3} % of the whole PC, private memory {3:F1} MB' -f $key, $round, $percent, ($p.PrivateMemorySize64 / 1MB)
            if ($round -eq 1) { Shot "$name-$($title -replace '[ ,]','')" }
            Stop-Process $p; $running.Kill(); Start-Sleep 2
            Get-Content "$data/logs/*.log" | Select-String ' error '
        }
    }
}
foreach ($key in $sums.Keys | Sort-Object) { '{0}: {1:F3} % (middle of three)' -f $key, ($sums[$key] | Sort-Object)[1] }
PS
powershell -ExecutionPolicy Bypass -File cost.ps1
