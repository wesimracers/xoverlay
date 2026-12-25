set -o pipefail
mkdir -p out

dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false -p:TreatWarningsAsErrors=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
export PROBE_OUT="$(cygpath -w $PWD/out)"
dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~ZzSvmProbe" 2>&1 | grep -E "Passed!|Failed|Error Message|\[FAIL" | head -40
cat out/probe-svm.txt
true

