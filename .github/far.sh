set -o pipefail
mkdir -p out
mkdir -p out; rm -rf out/*; dotnet build tools/Wsr.Lab -c Release -p:RunAnalyzers=false -o out/lab --nologo -v q 2>&1 | grep -E "error|warn" | sort -u | head; dotnet out/lab/Wsr.Lab.dll exam only=D4 show=all > out/d4.txt 2>&1; for s in G1 G2 G4 H1 L1; do dotnet out/lab/Wsr.Lab.dll picture scene=$s show=lookups 2>&1 | grep -A1 "compare_cars" | grep -o "\"bill_[^}]*}" | sed "s/^/$s /" ; done > out/bills.txt; cat out/bills.txt | cut -c1-600; grep "D4" out/d4.txt | cut -c1-420 | head -40; rm -rf out/lab
