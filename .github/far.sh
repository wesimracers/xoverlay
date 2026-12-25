set -o pipefail
mkdir -p out

dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
for s in busy lmu rf2 rain; do for t in 900 3000; do dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll picture scene=$s time=$t show=picture,lookups > out/$s-$t.txt 2>&1; echo "$s $t: $(grep -a "microseconds" out/$s-$t.txt)"; grep -a " us, " out/$s-$t.txt | sed "s/^/    /"; done; done
true
