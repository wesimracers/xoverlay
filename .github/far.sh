set -o pipefail
mkdir -p out

dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false -p:TreatWarningsAsErrors=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
export PROBE_OUT="$(cygpath -w $PWD/out)"
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~EdgesWebMemory" 2>&1 | grep -E "Passed!|Failed|Error Message|Range|Actual|\[FAIL|PROBE" | head -40
cat out/probe-web.txt
true

