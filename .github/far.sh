set -o pipefail
mkdir -p out
build() { rm -rf src/Wsr.App/obj src/Wsr.App/bin; dotnet publish src/Wsr.App -c Release -o build/$1 -p:OptimizationPreference=$2 2>&1 | grep -E "error|warning" | sort -u | head -5; echo "$1: $(stat -c %s build/$1/wesimracers.exe) bytes"; }
build speed Speed
build size Size
cat > demo.ps1 <<'P'
foreach ($round in 1..4) { foreach ($v in 'speed','size') {
  $p = Start-Process "build/$v/wesimracers.exe" -ArgumentList '--data', "$PWD/data-$v-$round", '--demo' -PassThru
  Start-Sleep 25; $p.Refresh(); $before = $p.TotalProcessorTime; Start-Sleep 60; $p.Refresh()
  '{0} {1}: demo {2:F3} % of the PC, private {3:F1} MB, working set {4:F1} MB' -f $v, $round, (($p.TotalProcessorTime - $before).TotalSeconds / 60 / [Environment]::ProcessorCount * 100), ($p.PrivateMemorySize64 / 1MB), ($p.WorkingSet64 / 1MB)
  Stop-Process $p; Start-Sleep 2
} }
P
powershell -File demo.ps1
