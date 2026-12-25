set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arn.*\(s\)" | sort -u; for t in Core Engineer; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^\[xUnit\|  Passed " | cut -c1-900 | tail -60; done
