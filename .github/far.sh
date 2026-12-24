set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -5; for i in 1 2 3; do echo "round $i"; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "^$|  Passed" | cut -c1-330 | head -60; done
