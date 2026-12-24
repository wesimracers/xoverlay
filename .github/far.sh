set -o pipefail
mkdir -p out
for e in 4200 4212 2034; do CAR=1 EVENINGS=$e dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneFuzz 2>&1 | grep 'FINISHED\|again\|whole\|good\|leader\|x note\|bad' | cut -c1-600 | tail -30; done
