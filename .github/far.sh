set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3; do dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll target out/t.png | grep "per second"; done; rm -f out/t.png
