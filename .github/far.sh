set -o pipefail
mkdir -p out
export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=detailed" --filter FullyQualifiedName~FactsCalls 2>&1 | cut -c1-900 | head -80
