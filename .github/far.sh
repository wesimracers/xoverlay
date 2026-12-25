set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -vE "VSTEST|Test run for|A total|^$" | tail -60
