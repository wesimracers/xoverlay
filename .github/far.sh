set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -p:RunAnalyzers=false --nologo --filter "FullyQualifiedName~EngineerServiceTests" --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+Passed |\[xUnit" | cut -c1-600 | tail -40
