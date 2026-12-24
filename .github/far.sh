set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; for i in 1 2 3 4 5 6 7 8 9 10; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Error Message|Passed:|^Expected|^Actual|^   |Total time" -A2 | grep -vE "System\.|Xunit" | cut -c1-260 | head -24; done
