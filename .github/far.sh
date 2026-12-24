set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -30
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~Review|FullyQualifiedName~Memory|FullyQualifiedName~Races" --logger "console;verbosity=normal" 2>&1 | grep -v "^\s*at System\|^\s*at Xunit\|^   at Invoke\|^  Passed\|\[PASS\]" | grep -E "error|FAIL|Failed|Assert|Expected|Actual|^ |Total|Passed" | cut -c1-700 | head -150
