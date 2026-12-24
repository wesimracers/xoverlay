set -o pipefail
mkdir -p out
EVENINGS=1-300 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'bad, \|BAD\|error' | cut -c1-1300 | head -40
