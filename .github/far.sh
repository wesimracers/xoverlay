set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~StrategyPlannerTests --logger 'console;verbosity=detailed' 2>&1 | grep -v '^\s*$' | tail -60
