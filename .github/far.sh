set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v n -p:RunAnalyzers=false > out/run.txt 2>&1; grep -A90 "\[FAIL\]" out/run.txt | head -130; for i in 1 2 3; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter FullyQualifiedName~What_an_add_on 2>&1 | grep -E "FAIL|Passed!|Failed!"; done
