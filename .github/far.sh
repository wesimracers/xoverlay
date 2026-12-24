set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --filter FullyQualifiedName~ReviewAttack --logger "console;verbosity=detailed" 2>&1 | grep -v "^\s*at System\|^\s*at Xunit\|^   at Invoke" | grep -E "error|FAIL|PASS|Failed |Passed |Assert|Expected|Actual|Standard Output|^ |ms for|Total|leader" | cut -c1-900 | head -230
