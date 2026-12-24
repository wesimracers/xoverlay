set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L tables out/t scale=1.27 only=rf2,lmu-told,told; $L pages out/p only=overlays-standings,overlays-info,overlays-weather,overlays-sectors,overlays-tyres,overlays-fuel size=1180x820 2>&1 | tail -20
