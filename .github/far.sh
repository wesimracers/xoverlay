set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-400
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -v "^\s*at \|^$" | cut -c1-600
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | grep -v "^\s*at \|^$" | cut -c1-900
