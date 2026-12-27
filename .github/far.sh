set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --filter "FullyQualifiedName~OnlyMine|FullyQualifiedName~OverlayHost" --logger "console;verbosity=normal" 2>&1 | grep -aE "OnlyMine|Error Message|Passed:|Failed:|error " -A6 | tail -50; test ${PIPESTATUS[0]} -eq 0
