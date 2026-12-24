set -o pipefail
mkdir -p out
EVENINGS=5557-5557 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'BAD\|error' | tr ';' '\n' | cut -c1-260 | head -60
