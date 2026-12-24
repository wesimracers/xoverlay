set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -60; L="dotnet run --project tools/Wsr.Lab -c Release --no-build -- "; $L picture scene=busy time=1500 > out/busy.txt 2>&1; $L picture scene=lmu time=1500 > out/lmu.txt 2>&1; $L picture scene=drying time=2600 > out/drying.txt 2>&1; $L picture scene=rf2 time=2400 > out/rf2.txt 2>&1; tail -3 out/*.txt
