set -o pipefail
mkdir -p out
for e in 15 51 257 360 483 147 211 594 183 255 291 393 576 363; do EVENINGS=$e-$e dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'BAD\|error' | cut -c1-1300 | head -60; done
