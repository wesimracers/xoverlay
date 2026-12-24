set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out/bright scale=1.5 ground=bright; $L views out/dark scale=1 ground=dark; $L views out/blind scale=1.5 colours=blind; for s in busy dry drying lmu; do $L overlays out/$s.png scene=$s time=1500 only=strategy,map,engineer; done; ls out
