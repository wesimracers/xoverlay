set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll tables out/last scale=1.27 only=late,lmu
