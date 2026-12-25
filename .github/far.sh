set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.Core.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build 2>&1 | grep -E "\[FAIL\]|^Total|Passed:|Failed:|Error Message" -A3 | cut -c1-260 | tail -40
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build 2>&1 | grep -E "\[FAIL\]|^Total|Passed:|Failed:|Error Message" -A3 | cut -c1-260 | tail -40
true
