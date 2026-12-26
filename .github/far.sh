set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A20 | grep -v "^  Passed" | tail -150
