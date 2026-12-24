set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; ls tools/Wsr.Lab/bin/Release/; for s in busy lmu; do $L overlays out/$s.png scene=$s scale=1.27 only=relative; done; $L overlays out/busy2.png scene=busy scale=2 only=relative
