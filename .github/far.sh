set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | tail -6
