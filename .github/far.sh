set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "\[FAIL\]|Collection:|Expected|Actual|Failed:|Passed:|Total" | cut -c1-600 | head -80
