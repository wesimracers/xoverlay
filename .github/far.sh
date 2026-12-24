set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=detailed" --filter "FullyQualifiedName~DirectorSoakPrint" 2>&1 | grep -E "^ ==|^    |error|Passed|Failed|Expected|Actual" | grep -vE "^\s+at " | cut -c1-900
