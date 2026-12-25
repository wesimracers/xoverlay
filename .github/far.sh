set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; for p in Core Engineer App; do [ -d tests/Wsr.$p.Tests ] && dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build 2>&1 | cut -c1-700; done
