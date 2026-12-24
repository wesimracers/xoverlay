set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; for i in 1 2 3; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build; done; true
