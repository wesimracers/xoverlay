set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sed -E 's/ \[.*//' | sort -u | head -60
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at (Xunit|System|Interp)" | tail -60
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at (Xunit|System|Interp)" | tail -80
