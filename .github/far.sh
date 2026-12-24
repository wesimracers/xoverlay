set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; for t in 1700 2000 2300 2600 2900 3200; do $L overlays out/d$t.png scene=drying time=$t only=map,relative scale=1.5; done; $L overlays out/rain.png scene=drying time=60 scale=1.5 only=map
