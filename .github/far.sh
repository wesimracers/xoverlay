set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" 2>&1 | grep -E " error |^  Failed|     Passed:|     Failed:|Error Message|^Expected|^Actual|Assert\." -A2 | grep -v "^  Passed\|^--\|Stack Trace" | cut -c1-260 | tail -280
