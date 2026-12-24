set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -20; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Error Message|Passed:|Total|^Expected|^Actual|^   Assert|Passed .*Views" -A2 | cut -c1-300 | head -60
