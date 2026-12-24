set -o pipefail
mkdir -p out
build() { rm -rf src/Wsr.App/obj src/Wsr.App/bin; dotnet publish src/Wsr.App -c Release -o build/$1 $2 $3 2>&1 | grep -E "error|warning" | sort -u | head -5; echo "$1: $(stat -c %s build/$1/wesimracers.exe) bytes"; }
build base
build size -p:OptimizationPreference=Size
build fold -p:IlcFoldIdenticalMethodBodies=true
build both -p:OptimizationPreference=Size -p:IlcFoldIdenticalMethodBodies=true
for round in 1 2 3; do for v in base size fold both; do
  ./build/$v/wesimracers.exe --bench "$(pwd -W)/out/$v$round" || echo "bench $v failed $?"
  tr -d '\0' < out/$v$round/*.txt | grep -a -E "per overlay|cpu" | tr '\n' ' ' | sed "s/^/$v $round: /"; echo
done; done
cat > demo.ps1 <<'P'
foreach ($round in 1..2) { foreach ($v in 'base','size','fold','both') {
  $p = Start-Process "build/$v/wesimracers.exe" -ArgumentList '--data', "$PWD/data-$v-$round", '--demo' -PassThru
  Start-Sleep 25; $p.Refresh(); $before = $p.TotalProcessorTime; Start-Sleep 30; $p.Refresh()
  '{0} {1}: demo {2:F3} % of the PC, {3:F1} MB' -f $v, $round, (($p.TotalProcessorTime - $before).TotalSeconds / 30 / [Environment]::ProcessorCount * 100), ($p.PrivateMemorySize64 / 1MB)
  Stop-Process $p; Start-Sleep 2
} }
P
powershell -File demo.ps1
