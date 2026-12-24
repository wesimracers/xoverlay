set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m --no-build 2>&1 | grep "^  Failed\|Passed!\|Failed!\|error\|Expected\|Actual" | cut -c1-300 | tail -40; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v m --no-build 2>&1 | grep "^  Failed\|Passed!\|Failed!\|error\|Expected\|Actual" | cut -c1-300 | tail -40
