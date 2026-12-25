set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" -p:RunAnalyzers=false --filter "FullyQualifiedName~ClaudeCodeWindows|FullyQualifiedName~WorkshopToolsTests" 2>&1 | grep -vE "warning|->" | tail -70
