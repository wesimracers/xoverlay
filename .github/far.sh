set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -20; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | tail -15
