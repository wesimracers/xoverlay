set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~BlitCostTests 2>&1 | tail -5; cat out/blit.txt; nproc; systeminfo | grep -i "processor" 
