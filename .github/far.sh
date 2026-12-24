set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -40; for p in Wsr.Core.Tests Wsr.Engineer.Tests; do dotnet test tests/$p -c Release --no-build --nologo -v q 2>&1 | grep -E "\[FAIL\]|Error Message|Assert|Expected|Actual|Passed!|Failed!" | head -60; done
