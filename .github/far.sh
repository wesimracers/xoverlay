set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u
bad=0; for i in $(seq 1 20); do dotnet test tests/Wsr.App.Tests -c Release --no-build --filter 'FullyQualifiedName~EngineerServiceTests' 2>&1 | grep -E 'FAIL|did not happen|Passed!|Failed!' | cut -c1-200; done
