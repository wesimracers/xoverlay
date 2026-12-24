set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; for t in Core Engineer; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\[xUnit|^\s+at (Xunit|System|Microsoft)|^$|^ *Stack Trace|Error Message:" | cut -c1-1500 | tail -60; done
