set -o pipefail
mkdir -p out
for e in 5516 5268 5557 5028; do EVENINGS=$e-$e dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'BAD\|error' | cut -c1-3500 | head -60; done
