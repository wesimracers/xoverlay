set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Views" 2>&1 | grep -vE "^\s+at (Xunit|System|Microsoft)|^$|^ *Stack Trace" | cut -c1-900 | head -220
