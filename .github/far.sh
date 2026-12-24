set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)|Elapsed" | sort -u | head -30; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L track out/track.png dry; $L track out/lmu.png lmu; $L overlays out/busy.png scene=busy
