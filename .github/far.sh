set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out; $L views out/big scale=2; for s in busy dry drying lmu; do $L overlays out/$s.png scene=$s only=map,strategy,engineer; done; $L overlays out/wet.png scene=drying time=2600 only=map,strategy,engineer
