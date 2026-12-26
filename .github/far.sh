set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "rror\(s\)"; for i in 1 2 3 4 5 6 7 8; do dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~QuietRaceTests" 2>&1 | grep -aE "FAIL|Passed!|Failed!|Error|Assert|Expected|Actual"; done
