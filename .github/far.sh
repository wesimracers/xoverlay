set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~Shops 2>&1 | grep -vE "^\s+at " | tail -80; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~Shops 2>&1 | grep -vE "^\s+at " | tail -40
