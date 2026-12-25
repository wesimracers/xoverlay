set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; for i in $(seq 1 25); do dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~QuietRaceTests" 2>&1 | grep -A12 -E "^  Failed |Passed: " | cut -c1-500; done; date -u
