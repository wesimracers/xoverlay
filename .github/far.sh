set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m --no-build 2>&1 | grep -v "^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit" | tail -60; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v m --no-build 2>&1 | grep -v "^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit" | tail -40
