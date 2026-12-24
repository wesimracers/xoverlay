set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=detailed" > out/core.txt 2>&1; grep -E "^  Failed|Total tests|     Passed|     Failed" out/core.txt | cut -c1-300
grep -v "^\s*at System\|^\s*at Xunit" out/core.txt | grep -A12 "Error Message" | cut -c1-600 | head -80
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -12 | cut -c1-600
