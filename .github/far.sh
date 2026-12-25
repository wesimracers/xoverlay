set -o pipefail
mkdir -p out
export WSR_WORKSHOP=$(git rev-parse HEAD); dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" 2>&1 | grep -E "Error Message|Failed|Passed:|Failed:| s: |Skipped|error" -A4 | grep -v "^--$" | tail -150; test ${PIPESTATUS[0]} -eq 0
