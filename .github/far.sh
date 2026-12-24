set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet build tools/Wsr.Strangers -c Release -v q 2>&1 | grep -E " error " | head -3; for i in 1 2; do dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "Failed |Failed!|Passed!|Error Message|Expected|Actual|Passed:|Failed:|QuietRace|InputTests" | head -40; done
