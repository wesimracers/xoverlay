set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A5 | tail -90
