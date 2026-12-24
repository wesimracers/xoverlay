set -o pipefail
mkdir -p out
mkdir -p out; dotnet publish tools/Wsr.Lab -c Release -p:RunAnalyzers=false -o out/lab --nologo -v q 2>&1 | grep -E "error|warn" | head; dotnet out/lab/Wsr.Lab.dll exam > out/exam.txt 2>&1; echo "exit $?"; dotnet out/lab/Wsr.Lab.dll exam service=anthropic; dotnet out/lab/Wsr.Lab.dll picture scene=S2 show=picture > out/s2.txt; dotnet out/lab/Wsr.Lab.dll picture scene=busy show=picture,lookups > out/busy.txt; grep -c . out/busy.txt
