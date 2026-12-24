set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; for i in 1 2; do dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "FAIL|Failed|Passed:|Total|Assert|Expected|Actual|Error Message" -A3 | cut -c1-400 | head -70; done
