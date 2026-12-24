set -o pipefail
mkdir -p out
EVENINGS=1-1000 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'bad, \|BAD\|error' | cut -c1-300 | head -60
