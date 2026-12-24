set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L tables costs; $L tables out/t scale=1 only=busy,lmu,told; $L tables out/m scale=1.5 only=lmu,dark; $L pages out/p only=overlays size=1180x820
