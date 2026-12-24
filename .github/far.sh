set -o pipefail
mkdir -p out
export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~FactsCalls|FullyQualifiedName~Words" 2>&1 | grep -v "^ *at " | cut -c1-500 | head -40
