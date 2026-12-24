set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20; dotnet run --project tools/Wsr.Lab -c Release --no-build -- replay demo scene=iracing time=1800 | grep -v "live "; dotnet run --project tools/Wsr.Lab -c Release --no-build -- replay demo scene=lmu time=1800 | grep -v "live "; nproc; cat /proc/cpuinfo | grep "model name" | head -1
