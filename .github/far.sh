set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "^\s+(Failed|X) |Failed!|Passed!|\[FAIL\]" | cut -c1-200 | sort -u; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "^\s+(Failed|X) |Failed!|Passed!|\[FAIL\]" | cut -c1-200 | sort -u
