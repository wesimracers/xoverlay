set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L views out only=engineer,strategy,map; $L views out/one only=engineer,strategy,map scale=1.5
