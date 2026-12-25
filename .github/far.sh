set -o pipefail
mkdir -p out
dotnet build src/Wsr.Core --nologo -v q 2>&1 | grep -E " error |warn" | sort -u | head -20; dotnet test tests/Wsr.Core.Tests --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~TurnZones|FullyQualifiedName~MemoryHistory" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A9 | tail -100
