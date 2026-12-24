set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; for i in 1 2 3 4; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "FAIL|Passed!|Failed!" | cut -c1-300; done
