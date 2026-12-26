set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests --nologo -p:RunAnalyzers=false 2>&1 | grep -E "CAUGHT|Passed!|Failed!"
