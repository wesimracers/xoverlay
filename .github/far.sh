set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out/v scale=1.5; $L overlays out/busy.png scene=busy time=1500 scale=1; $L overlays out/lmu.png scene=lmu time=1500 scale=1; $L pages out/pages only=overlays-strategy,overlays-map,overlays-strip,overlays-engineer size=1180x820; ls out
