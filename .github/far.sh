set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3 4 5; do echo "== $i"; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E -A12 "Error Message|^Failed!|^Passed!|Total tests|     Failed:" | grep -v "^   at System\|^   at Xunit" | head -40; done
