set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --filter FullyQualifiedName~ReviewAttack --logger "console;verbosity=detailed" > out/attack.txt 2>&1
grep -E "error CS|\[FAIL\]|^  Passed|^  Failed|Total tests|     Passed|     Failed|Assert\.|Expected:|Actual:" out/attack.txt | cut -c1-400 | sort -u | head -80
