set -o pipefail
mkdir -p out
failed=0; dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u; for part in Core Engineer; do dotnet test tests/Wsr.$part.Tests -c Release --nologo -v q --no-build || failed=1; done; exit $failed
