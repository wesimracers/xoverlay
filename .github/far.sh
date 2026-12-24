set -o pipefail
mkdir -p out
for m in 11 12 13 14 15; do echo "=== mutation $m"; git checkout -q src 2>/dev/null; cp mut.txt /tmp/mut.py; python3 /tmp/mut.py . $m || continue
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName!~DayOneSearch' 2>&1 | grep 'error\|^  Failed\|Passed:' | cut -c1-200 | head -30; done
