set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -60; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll tables out/t scale=2 only=told,lmu-told,busy,pits,rain,flag
