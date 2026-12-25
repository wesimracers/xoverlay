set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -40
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "Passed!|Failed|\[FAIL\]|error" | head -40
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "Passed!|Failed|\[FAIL\]|error" | head -40
