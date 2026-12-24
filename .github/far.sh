set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --filter "FullyQualifiedName~TargetService" --logger "console;verbosity=normal" 2>&1 | grep -E "Passed|Failed|error|Expected|Actual|Range|Total|Assert" | tail -60
