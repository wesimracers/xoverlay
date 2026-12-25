set -o pipefail
mkdir -p out

dotnet publish tools/Pause -c Release -o pause -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
SERVER=1 dotnet publish tools/Pause -c Release -o pause-server -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
ls -la pause/Pause.exe pause-server/Pause.exe; nproc
for b in 0 4 8; do
  for m in lowest lowest-noeco lowest-intime normal; do pause/Pause.exe $m 40 $b; done
  pause-server/Pause.exe lowest-server 40 $b
done
true
