set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" 2>&1 | grep -aE " error |Error Message|^  Failed|     Passed:|     Failed:" -A40 | grep -av "^  Passed" | tail -150
