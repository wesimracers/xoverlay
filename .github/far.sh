set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -20
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~WindowPlaceTests|FullyQualifiedName~ReviewWindowsTests" --logger "console;verbosity=normal" 2>&1 | grep -E "Passed|Failed|error|Assert|Expected|Actual" | head -40
