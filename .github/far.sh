set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out/one; $L views out/blind scale=1.5 colours=blind; $L views out/bright scale=1.5 ground=bright; $L views out/dark scale=1 ground=dark; $L pages out/pages only=overlays-strategy,overlays-map,overlays-strip,overlays-engineer size=1180x820; ls out/pages
