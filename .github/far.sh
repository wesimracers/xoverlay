set -o pipefail
mkdir -p out
export WSR_WORKSHOP=$GITHUB_SHA; dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=detailed" -p:RunAnalyzers=false --filter "FullyQualifiedName~WorkshopToolsTests" 2>&1 | grep -vE "^\s+at |warning" | tail -60
