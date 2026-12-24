set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter 'FullyQualifiedName~Tables' 2>&1 | grep -vE '^\s+at |^\s*$' | cut -c1-400 | head -150
