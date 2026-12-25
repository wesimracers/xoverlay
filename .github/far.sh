set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx --nologo -v q 2>&1 | grep -E "error|warn|Elapsed" | sort -u | head -30; (dotnet test tests/Wsr.Engineer.Tests --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -E "Error Message|^  Failed|     Passed:|     Failed:" -A5 | tail -60) & dotnet test tests/Wsr.Core.Tests --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -E "Error Message|^  Failed|     Passed:|     Failed:" -A5 | tail -60; wait
