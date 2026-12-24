set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~One_that_never_reads 2>&1 | grep -vE "^\s+at " | tail -30
