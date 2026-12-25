set -o pipefail
mkdir -p out

dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
for i in 1 2 3 4; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~On_a_busy_PC" 2>&1 | grep -E "Passed!|Failed|Error Message|stood still|Assert|after|\[FAIL" | head -12; done
echo "--- as it was"
git apply -R --whitespace=nowarn mine.patch && dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
for i in 1 2 3 4; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~On_a_busy_PC" 2>&1 | grep -E "Passed!|Failed|Error Message|stood still|Assert|after|\[FAIL" | head -12; done
true
