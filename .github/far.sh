set -o pipefail
mkdir -p out
export PLAN_OUT=$PWD/out; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~ZPlanProbe 2>&1 | tail -15
