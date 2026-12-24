set -o pipefail
mkdir -p out
for m in 9 10 11 12; do echo "=== mutation $m"; git checkout -q src 2>/dev/null; cp mut.txt /tmp/mut.py; python3 /tmp/mut.py . $m || continue
EVENINGS=1-300 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~DayOne|FullyQualifiedName~Resources|FullyQualifiedName~Timing' 2>&1 | grep ' bad, \|BAD\|error\|^  Failed\|^Total\|Passed:\|Failed:' | cut -c1-200 | head -40; done
