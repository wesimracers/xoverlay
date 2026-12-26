set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter 'FullyQualifiedName~EngineerTryTests' --logger 'console;verbosity=normal' 2>&1 | grep -vE '^\s+at ' | tail -60
