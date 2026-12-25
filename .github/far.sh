set -o pipefail
mkdir -p out
dotnet build src/Wsr.Engineer --nologo -v q 2>&1 | grep -E " error |warn" | sort -u | head -20; dotnet test tests/Wsr.Core.Tests --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~TurnZones|FullyQualifiedName~Memory|FullyQualifiedName~Page" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A9 | grep -v "^  Passed" | tail -60
