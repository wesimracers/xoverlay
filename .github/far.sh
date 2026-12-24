set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -60; L="dotnet run --project tools/Wsr.Lab -c Release --no-build -- "; $L picture scene=busy time=1800 show=picture,lookups > out/busy.txt 2>&1; $L picture scene=lmu time=2700 show=picture,lookups > out/lmu.txt 2>&1; $L picture scene=drying time=2900 show=picture,lookups > out/drying.txt 2>&1; ls out
