set -o pipefail
mkdir -p out
DOTNET_TieredPGO=0 DOTNET_TieredCompilation=0 dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~MapCostTests 2>&1 | tail -2; cat out/map-cost.txt; dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter FullyQualifiedName!~MapCostTests 2>&1 | grep -vE "^\s+at |Warnung|warning" | cut -c1-300 | tail -90
