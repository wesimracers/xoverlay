set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out/blind colours=blind scale=1.5 only=map,engineer; $L views out/two scale=2; $L pages out/pages only=overlays-map,overlays-strip,overlays-strategy,overlays-engineer,first-overlays size=1180x820; for s in busy lmu dry; do $L overlays out/$s-start.png scene=$s time=20; $L overlays out/$s-late.png scene=$s time=2400; done
