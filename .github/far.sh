set -o pipefail
mkdir -p out
export WSR_WORKSHOP=$GITHUB_SHA WSR_WORKSHOP_BEFORE=be7283fd1c4fb72307fba0e95bfbfa74c251c41b; dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=detailed" -p:RunAnalyzers=false --filter "FullyQualifiedName~WorkshopToolsTests|FullyQualifiedName~ClaudeCodeWindows" 2>&1 | grep -vE "^\s+at |warning|->" | tail -70
