set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L pages out only=overlays-strategy,overlays-map,overlays-strip,overlays-engineer,first-overlays size=1180x820; $L views out only=strategy colours=blind
