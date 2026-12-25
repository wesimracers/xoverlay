set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -m:4 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; for i in 1 2 3; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~DebugServiceTests" --logger "console;verbosity=normal" 2>&1 | grep -vE "^\[xUnit" | grep -E "Passed|Failed|Total|Error Message|Assert|Waited|Expected|Actual" | cut -c1-700; done
