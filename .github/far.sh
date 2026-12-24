set -o pipefail
mkdir -p out
T='dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter FullyQualifiedName~DayOneHole|FullyQualifiedName~TimingFinish'
$T 2>&1 | grep 'error\|^  Failed\|Passed:\|Expected\|Actual\|Message' -A1 | cut -c1-250 | head -40
for m in 8 12; do echo MUTATION $m; cp /dev/null /dev/null; done
