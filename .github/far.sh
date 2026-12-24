set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~DayOneAttack 2>&1 | grep -v "^\s*at " | tail -120
