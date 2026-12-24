set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter 'FullyQualifiedName~Talk|FullyQualifiedName~OtherAiServices' 2>&1 | grep -v '^\s*$'
