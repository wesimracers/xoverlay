set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out/one 1; $L views out/two 2; $L views out/blind 1.5 colours=blind; for s in busy dry drying lmu; do $L overlays out/$s.png scene=$s only=strategy,map,engineer,relative scale=1.5; done; ls -R out | head -40
