set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20
lab="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"
mkdir -p out
run() { name=$1; shift; $lab engineer "$@" > out/$name.txt 2>&1 || echo "FAILED $name"; }
( run iracing scene=iracing why=yes minutes=90; run lmu scene=lmu why=yes minutes=90 ) &
( run busy scene=busy why=yes minutes=90; run gt3 scene=gt3 why=yes minutes=90 ) &
( run drying scene=drying why=yes; run rain scene=rain why=yes ) &
( run trouble scene=trouble why=yes; run talkative scene=busy level=talkative ) &
wait
for f in out/*.txt; do echo "== $f"; grep -E "SAID|calls of his own|by kind|forecasts|FAULT" $f | cut -c1-230; done
