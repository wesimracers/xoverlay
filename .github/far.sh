set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -vE "^VSTEST|^Test run|total of 1| -> " | tail -60
