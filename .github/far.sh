set -o pipefail
mkdir -p out
EVENINGS=1-600 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneSearch 2>&1 | grep 'bad, \|BAD\|error\|Passed\|Failed' | cut -c1-300 | head -90
