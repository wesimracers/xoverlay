set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~Review|FullyQualifiedName~DemoTests" --logger "console;verbosity=normal" 2>&1 | grep -E "error CS|^  Failed|Total tests|     Passed|     Failed" | cut -c1-260 | sort -u
