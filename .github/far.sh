set -o pipefail
mkdir -p out
export WSR_OUT=$PWD/out; time dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~FactsCalls 2>&1 | grep -vE "^\s+at " | cut -c1-600 | head -60
