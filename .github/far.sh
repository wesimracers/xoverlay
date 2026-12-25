set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -60; for p in App Engineer Core; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "VSTEST|^$" | tail -30; done
