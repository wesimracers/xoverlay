set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | tail -3; for i in 1 2 3 4 5 6 7 8; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~What_an_add_on|FullyQualifiedName~ShopsDesk" 2>&1 | grep -E "FAIL|Passed!|Failed!"; done; true
