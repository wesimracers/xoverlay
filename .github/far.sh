set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v n -p:RunAnalyzers=false --filter FullyQualifiedName~What_an_add_on 2>&1 | grep -A100 "\[FAIL\]" | head -110
