set -o pipefail
mkdir -p out
(dotnet test tests/Wsr.Core.Tests --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~Cockpit" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A9 | grep -v "^  Passed" | tail -60); dotnet test tests/Wsr.Engineer.Tests --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~DirectorStop|FullyQualifiedName~TalkVoice" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A9 | grep -v "^  Passed" | tail -60
