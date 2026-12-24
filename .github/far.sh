set -o pipefail
mkdir -p out
F='FullyQualifiedName~DayOneHole|FullyQualifiedName~TimingFinish'
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter "$F" 2>&1 | grep 'error\|^  Failed\|Passed:\|Expected\|Actual\|Message' -A1 | cut -c1-250 | head -40
for m in 8 12; do echo MUTATION $m; git checkout -q src; python3 mut.txt . $m; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter "$F" 2>&1 | grep 'error\|^  Failed\|Passed:' | cut -c1-200; done
