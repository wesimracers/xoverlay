set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; (dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll comeback demo 21600 falls=10700,21400 away=0 | tail -14)
