set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "SmallPages|ViewsPlace|Views" 2>&1 | grep -vE "^\[xUnit|^\s+at (Xunit|System|Microsoft)|^$|^ *Stack Trace|Error Message:" | grep -vE "^  Passed " | cut -c1-1800 | head -260
