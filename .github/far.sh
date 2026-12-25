set -o pipefail
mkdir -p out
export MOST=5000; dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
HOURS=6 MOST=$MOST timeout 480 dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build -v q --filter "FullyQualifiedName~TempSixHours" --logger "console;verbosity=detailed" 2>&1 | grep -A60 "Standard Output" | head -60
