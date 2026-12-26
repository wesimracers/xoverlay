set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter "FullyQualifiedName~MapMeasure" 2>&1 | grep -E "error|Passed!|Failed!|Exception" | head; cat out/map-measure.txt
