set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u; for i in $(seq 1 12); do yes > /dev/null & done; for i in $(seq 1 25); do dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo -v m --filter 'FullyQualifiedName~Silence_stops_the_voice' 2>&1 | grep '^  Failed\|Passed!\|Failed!' | cut -c1-160; done | sort | uniq -c; kill $(jobs -p)
