set -o pipefail
mkdir -p out
export DOTNET_TieredPGO=0 DOTNET_TieredCompilation=0; T="dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~MapCostTests"; echo AFTER > out/map-cost.txt; $T 2>&1 | tail -2; git apply -R --whitespace=nowarn base.patch; echo BEFORE >> out/map-cost.txt; $T 2>&1 | tail -2; cat out/map-cost.txt
