set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3 4 5; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~MemoryEvening" --logger "console;verbosity=normal" 2>&1 | grep -A12 -E "FAIL|Error Message|Passed!|Failed!|Total tests" | cut -c1-700; done; true
