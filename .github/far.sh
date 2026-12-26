set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release 2>&1 | grep -aE 'error|Failed|Passed|Expected|Actual' | tail -30
