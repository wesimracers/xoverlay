set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -E "error|\[FAIL\]|Assert|Expected|Actual|Passed!|Failed!" | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --filter "FullyQualifiedName~Target|FullyQualifiedName~Blap|FullyQualifiedName~DayOne|FullyQualifiedName~LmuRecording|FullyQualifiedName~Ibt" 2>&1 | grep -E "error|\[FAIL\]|Assert|Expected|Actual|Passed!|Failed!" | head -40; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q 2>&1 | grep -E "error|\[FAIL\]|Assert|Expected|Actual|Passed!|Failed!" | head -40
