set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -aE ' error ' | head -3; bad=0; for i in $(seq 1 20); do dotnet test tests/Wsr.App.Tests -c Release --no-build --filter 'FullyQualifiedName~Games_that_come_and_go' 2>&1 | grep -aE 'Passed!|Failed!|Actual' ; [ ${PIPESTATUS[0]} = 0 ] || bad=$((bad+1)); done; echo "failed $bad of 20"; dotnet test tests/Wsr.App.Tests -c Release --no-build 2>&1 | grep -aE 'Passed!|Failed|Actual|Expected'
