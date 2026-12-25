set -o pipefail
mkdir -p out

dotnet publish tools/Pause -c Release -o pause -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
pause/Pause.exe background
true
