set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -m:4 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "Debug|ChatSound|Failed|Total|Passed:|Error Message|Assert|Expected|Actual" | cut -c1-500 | tail -90
