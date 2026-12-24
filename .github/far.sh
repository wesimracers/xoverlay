set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | tail -30; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q 2>&1 | tail -20
