set -o pipefail
mkdir -p out
date -u; dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|Elapsed|rror\(s\)" | tail -5; date -u; for part in App Core Engineer; do dotnet test "tests/Wsr.$part.Tests" -c Release --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "Error Message|^  Failed|     Passed:|     Failed:|Total time" -A7 | grep -v "^  Passed\|^--" | tail -40; date -u; done
