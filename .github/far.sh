set -o pipefail
mkdir -p out

dotnet publish tools/Pause -c Release -o pause -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
for b in 0 4 8; do
  for o in nobody asks; do for p in Normal AboveNormal; do pause/Pause.exe ticks wait $p $o $b; pause/Pause.exe ticks timer $p $o $b; done; done
  for p in Normal AboveNormal; do pause/Pause.exe ticks event $p events $b; done
done
true
