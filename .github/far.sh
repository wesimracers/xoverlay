set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests --nologo -p:RunAnalyzers=false --blame-hang --blame-hang-timeout 100s --blame-hang-dump-type none --logger "console;verbosity=normal" 2>&1 | grep -E " error |^  Failed|     Passed:|     Failed:|hang|Sequence|not finish|The active test run|was running" -A3 | grep -v "^  Passed" | tail -70; find . -name "Sequence*.xml" | head -3 | while read f; do grep -B1 -A1 "Completed=\"False\"" "$f" | head -20; done
