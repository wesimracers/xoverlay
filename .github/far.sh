set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)|Elapsed" | sort -u; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; time $L overlays out/busy.png scene=busy; $L overlays out/lmu.png scene=lmu
