set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-330 | head -40; for t in Core App; do timeout 700 dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Assert\.|Expected|Actual|^Total|Passed:|Failed:|cs:line" | grep -v "xUnit.net 00" | cut -c1-240 | tail -60; done
