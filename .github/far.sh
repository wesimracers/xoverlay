set -o pipefail
mkdir -p out
where python; where node; dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~ShopsWindows" --logger "console;verbosity=normal" 2>&1 | grep -E "Passed|Failed|Assert|Expected|Actual" | cut -c1-200
