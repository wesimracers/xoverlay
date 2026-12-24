set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L bright out/bright.png; $L views out/blind colours=blind scale=1.5 only=map,engineer; $L views out/two scale=2 only=strategy,engineer
