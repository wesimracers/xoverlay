set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L tables out/one scale=1 only=told,lmu-told; $L tables out/two scale=2 only=told,lmu-told
