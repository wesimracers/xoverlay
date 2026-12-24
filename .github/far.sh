set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20
lab="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"
mkdir -p out
for s in iracing gt3 busy lmu; do $lab engineer scene=$s numbers=yes held=no > out/n-$s.txt 2>&1 & done
wait
for s in iracing gt3 busy lmu; do echo "== $s"; cut -c1-230 out/n-$s.txt | grep -vE "stop.count" ; done
