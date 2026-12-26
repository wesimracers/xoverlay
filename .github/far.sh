set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
git fetch -q --depth 1 origin dacc5ed218ecc3fb6e2fdce8064cd4eeb6e039a7 && git worktree add -q --detach ../before FETCH_HEAD && (cd ../before && dotnet publish src/Wsr.App -c Release -o app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u)
cp -r ../before/app app-before
cat > cost.ps1 <<'PS'
$ErrorActionPreference = 'Stop'
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class C {
  [DllImport("kernel32")] public static extern bool QueryProcessCycleTime(IntPtr process, out ulong beats);
  [DllImport("kernel32")] public static extern bool QueryThreadCycleTime(IntPtr thread, out ulong beats);
}
'@
$cores = [Environment]::ProcessorCount
# How many beats a busy thread has in a second here: the number of the registry can be another one.
$one = [Diagnostics.Process]::GetCurrentProcess(); $a = [uint64]0; $b = [uint64]0
[void][C]::QueryProcessCycleTime($one.Handle, [ref]$a); $clock = [Diagnostics.Stopwatch]::StartNew(); $u = $one.TotalProcessorTime; while ($clock.Elapsed.TotalSeconds -lt 3) { }
[void][C]::QueryProcessCycleTime($one.Handle, [ref]$b); $one.Refresh(); $beat = ($b - $a) / ($one.TotalProcessorTime - $u).TotalSeconds
"$cores cores, $([Math]::Round($beat / 1e9, 2)) thousand million beats a second"
$ids = 'relative', 'standings', 'fuel', 'info', 'weather', 'sectors', 'tyres', 'strategy', 'map', 'engineer', 'now', 'alerts', 'rpm', 'delta', 'inputs', 'heart', 'wind'
$size = @{ relative = 1.36; standings = 1.3; info = 1; weather = 1.1; tyres = 1.5; map = 2; heart = 1.5; wind = 1.2 }
function Settings($which) {
    $on = @{}; $x = 0; $y = 0
    foreach ($id in $ids) { $s = if ($size[$id]) { $size[$id] } else { 1 }; $on[$id] = @{ on = $which -eq 'all' -or ($which -eq 'his' -and $id -ne 'inputs') -or ($which -eq 'nomap' -and $id -notin 'inputs', 'map') -or ($which -eq 'map' -and $id -eq 'map'); placed = $true; showInGarage = $true; textSize = $s; x = $x; y = $y }; $x += 230; if ($x -gt 800) { $x = 0; $y += 150 } }
    @{ format = 1; general = @{ firstRunDone = $true }; look = @{ textSize = 0.8 }; overlays = $on } | ConvertTo-Json -Depth 5
}
function Weigh($program, $which, $round) {
    $data = Join-Path $PWD "data/$([IO.Path]::GetFileName((Split-Path $program)))-$which-$round"; New-Item -ItemType Directory -Force $data | Out-Null
    Settings $which | Set-Content -Encoding ascii "$data/settings.json"
    $p = Start-Process $program -ArgumentList '--data', "`"$data`"", '--no-sound', '--demo', '--background' -PassThru; $h = $p.Handle
    # The first lap is driven, and the map is there.
    Start-Sleep 25
    $a = [uint64]0; [void][C]::QueryProcessCycleTime($h, [ref]$a); $clock = [Diagnostics.Stopwatch]::StartNew(); Start-Sleep 40
    $b = [uint64]0; [void][C]::QueryProcessCycleTime($h, [ref]$b); $p.Refresh()
    $share = ($b - $a) / $beat / $clock.Elapsed.TotalSeconds * 100
    '{0,-12} {1,-4} round {2}: {3:F2} % of one core, {4:F3} % of the PC, private memory {5:F0} MB' -f (Split-Path (Split-Path $program) -Leaf), $which, $round, $share, ($share / $cores), ($p.PrivateMemorySize64 / 1MB)
    Stop-Process $p -Force; $p.WaitForExit()
}
$new = (Resolve-Path 'app/wesimracers.exe').Path; $old = (Resolve-Path 'app-before/wesimracers.exe').Path
foreach ($round in 1, 2) { foreach ($which in 'none', 'map', 'nomap', 'his') { Weigh $old $which $round; Weigh $new $which $round } }
PS
powershell -ExecutionPolicy Bypass -File cost.ps1
rm -rf app app-before
