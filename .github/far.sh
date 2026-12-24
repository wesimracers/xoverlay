set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head; for i in 1 2 3 4 5 6 7 8; do dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~EdgesWeb|FullyQualifiedName~LmuMemory|FullyQualifiedName~GameAccess" --logger "console;verbosity=minimal" 2>&1 | grep -E "FAIL|Passed!|Failed!|Error Message|closed" ; done
