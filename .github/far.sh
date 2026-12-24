set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L everything out/hd.png 1920 1080 14; $L everything out/garage.png 1920 1080 14 garage; $L views out/v scale=2 only=strategy; ls out
