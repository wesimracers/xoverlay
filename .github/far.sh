set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -A12 -E "^  Failed |Passed: |QuietRace" | cut -c1-500; date -u
