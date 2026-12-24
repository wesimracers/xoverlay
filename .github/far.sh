set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3; do dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~MemoryEveningTests" 2>&1 | tail -40; done
