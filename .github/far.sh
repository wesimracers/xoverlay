set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build 2>&1 | grep -E "FAIL|Failed|Passed!|Error Message|Expected|Actual|Range|Assert|line [0-9]+" | cut -c1-300 | head -80; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build | tail -3
