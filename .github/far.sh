set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll comeback demo 3000 falls=1750,2900 away=0; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll comeback demo 1500 falls=1450 away=0
