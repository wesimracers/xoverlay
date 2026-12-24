set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3; do echo "=== round $i"; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "QuietRace|Error Message|Exception|Passed:|Failed:|Expected|Actual|Assert" | grep -v "   at " | head -14; done
