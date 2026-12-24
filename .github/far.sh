set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" > run.txt 2>&1; grep -E "Passed:|Failed:|Total tests" run.txt; grep -A14 "\[FAIL\]" run.txt | head -60; grep "QuietRace" run.txt | grep -E "Passed|Failed"; grep "Keys_are_heard" run.txt | grep -E "Passed|Failed"
