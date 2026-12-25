set -o pipefail
mkdir -p out

dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
powershell -File tools/Meter/hog.ps1 -Meter meter
true

