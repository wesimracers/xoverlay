set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arn.*\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "xUnit.net" | grep -v "  Passed " | cut -c1-900 | tail -90
