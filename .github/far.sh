set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3 4 5; do dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Nothing_is_allocated_while_the_race_runs|FullyQualifiedName~MemoryEveningTests" 2>&1 | grep -E "Failed |Passed!|Failed!|Actual|HHmm"; done
