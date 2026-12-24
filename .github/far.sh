set -o pipefail
mkdir -p out
CAR=10 EVENINGS=4212 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneFuzz 2>&1 | grep -A2 ' CAR ' | cut -c1-600
