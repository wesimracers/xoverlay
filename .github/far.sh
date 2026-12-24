set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -vE "^\s+at |^\s*$" | tail -30
