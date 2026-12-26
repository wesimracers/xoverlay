set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~Half_an_hour_with_traps
