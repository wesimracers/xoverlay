set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; for i in 1 2 3 4; do dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Error Message|Total tests|Passed:|Failed:|^Expected|^Actual|bytes|^   Assert" -A2 | cut -c1-300 | head -60; echo ======; done
