set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~OverlayPull" --logger "console;verbosity=normal" 2>&1 | grep -v "^ *at System\|^ *at Xunit\|^   at " | tail -150
