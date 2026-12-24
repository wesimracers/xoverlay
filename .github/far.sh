set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build 2>&1 | grep -E "\[FAIL\]|Failed!|Passed!" | cut -c1-200; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build 2>&1 | grep -E "\[FAIL\]|Failed!|Passed!|Expected|Actual|Range" | cut -c1-200 | head -40
