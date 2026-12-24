set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter "FullyQualifiedName~Review|FullyQualifiedName~Memory" 2>&1 | grep -v "Determining\|restored\|Restored\| -> \|up-to-date" | tail -60
