set -o pipefail
mkdir -p out
for e in 185 223; do EVENINGS=$e-$e dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneSearch 2>&1 | grep 'bad, \|BAD\|error\|Passed\|Failed' | cut -c1-1300 | head -90; done
