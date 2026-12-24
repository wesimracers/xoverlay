set -o pipefail
mkdir -p out
build() { rm -rf src/Wsr.App/obj src/Wsr.App/bin; dotnet publish src/Wsr.App -c Release -o build/$1 $2 $3 2>&1 | grep -E "error|warning" | sort -u | head -5; echo "$1: $(stat -c %s build/$1/wesimracers.exe) bytes"; }
build base
build size -p:OptimizationPreference=Size
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "rror\(s\)"
sed -i 's/Start-Sleep 15; \$p.Refresh()/Start-Sleep 60; $p.Refresh()/; s#/ 15 / \[Environment\]#/ 60 / [Environment]#' tools/beside-a-game.ps1
for round in 1 2 3; do for v in base size; do
  powershell -File tools/beside-a-game.ps1 -App build/$v/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out games-$v-$round > log-$v-$round.txt 2>&1 || tail -5 log-$v-$round.txt
  tr -d '\0' < games-$v-$round/cost.txt | sed "s/^/$v $round: /"
done; done
