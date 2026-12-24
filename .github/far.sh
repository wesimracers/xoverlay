set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=normal" 2>&1 | grep -vE "^  Passed|Discover|Starting" | tail -80; for i in 1 2 3; do dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "Failed|Error Message|Assert|Expected|Actual|Total tests|Passed:" | head -20; done
