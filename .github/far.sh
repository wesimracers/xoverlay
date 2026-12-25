set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; for t in App Core Engineer; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "VSTEST_ARTIFACTS|^\s*$" | tail -60; done
