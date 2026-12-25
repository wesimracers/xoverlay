set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -m:4 -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~DebugServiceTests" --logger "console;verbosity=normal" 2>&1 | grep -v "^\[xUnit" | cut -c1-1500
