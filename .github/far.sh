set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-300 | head -40
for t in Core Engineer; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^  Passed\|^\s*at System\|^\s*at Xunit\|^\[xUnit\|^\s*$" | cut -c1-400 | tail -50; done
