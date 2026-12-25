set -o pipefail
mkdir -p out
for t in Core Engineer; do
dotnet build tests/Wsr.$t.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | cut -c1-300 | head
dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Debug" --logger "console;verbosity=normal" 2>&1 | grep -v "^  Passed\|^\s*at System\|^\s*at Xunit\|^\[xUnit\|^\s*$" | cut -c1-500 | tail -60
done
