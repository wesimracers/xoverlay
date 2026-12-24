set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-330 | head -60; for t in Core Engineer Setup; do [ -d tests/Wsr.$t.Tests ] || continue; timeout 400 dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Assert|Expected|Actual|Range|^Total|Passed:|Failed:|Total time|Tests.*cs:line|Exception| bytes" | cut -c1-260 | tail -120; done
