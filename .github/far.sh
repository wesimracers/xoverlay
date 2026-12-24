set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out only=map; $L views out/big only=map scale=2; for s in busy dry drying lmu; do $L overlays out/$s.png scene=$s time=1300 only=map; done; cp -r tools/Wsr.Lab/bin/Release/net10.0 out/lab
