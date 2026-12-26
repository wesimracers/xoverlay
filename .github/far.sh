set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx --nologo -v q 2>&1 | grep -aE "error|warn|Elapsed" | sort -u | head -60; test ${PIPESTATUS[0]} -eq 0
