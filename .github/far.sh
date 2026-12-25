set -o pipefail
mkdir -p out
for p in Core Engineer; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "FAIL|Failed!|Passed!|error" | cut -c1-260 | sort -u; done
