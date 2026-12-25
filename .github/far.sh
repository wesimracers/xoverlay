set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo --logger "console;verbosity=detailed" --filter "FullyQualifiedName~ZzLoadCost" | grep -E "round|Failed|Passed" | cut -c1-900
