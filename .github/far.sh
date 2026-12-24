set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build -v q --filter "FullyQualifiedName~Cockpit" 2>&1 | grep -vE "^\s+at |^$" | head -150
