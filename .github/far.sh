set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-330 | head -60; for t in Core Engineer; do timeout 400 dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --blame-hang-timeout 90s --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Assert|Expected|Actual|^Total|Passed:|Failed:|Total time|running when|^Wsr|errors? |^   [A-Za-z0-9]" | grep -v "   at " | cut -c1-260 | tail -90; done
