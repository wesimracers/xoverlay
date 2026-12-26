set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~ClipService" --logger "console;verbosity=normal" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A12 | tail -40; test ${PIPESTATUS[0]} -eq 0
