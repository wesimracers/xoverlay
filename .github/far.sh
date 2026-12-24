set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~DayOne' 2>&1 | grep 'Passed\|Failed\|error\|Expected\|Actual\|Total' | sed -E 's/^(.*)\[([0-9]+) s\]/SLOW \1[\2 s]/' | grep 'SLOW\|Failed\|error\|Total\|Passed:\|Expected\|Actual' | cut -c1-220 | tail -50
