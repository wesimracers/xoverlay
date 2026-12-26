set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E ' error ' | head -3; dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo 2>&1 | grep -aE '^  Failed|Passed!|Failed!|Error Message|Assert|did not|: .* in ' -A2 | tail -40
