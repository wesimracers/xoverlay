set -o pipefail
mkdir -p out
EVENINGS=5000-6000 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'bad, \|BAD\|error' | cut -c1-300 | head -60
