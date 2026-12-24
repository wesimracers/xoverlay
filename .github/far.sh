set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName~DayOneHole' 2>&1 | grep 'Failed\|Passed!\|Expected\|Actual' | head; for e in 89 101; do EVENINGS=$e-$e dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'BAD\|error' | cut -c1-1900 | head -60; done
