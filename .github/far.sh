set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" 2>&1 | grep -aE "Error Message|^  Failed|     Passed:|     Failed:| error " -A7 | grep -av "^--$\|^  Passed" | tail -100; test ${PIPESTATUS[0]} -eq 0
