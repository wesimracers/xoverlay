set -o pipefail
mkdir -p out
for i in 1 2 3; do dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~OverlayPull" --logger "console;verbosity=normal" 2>&1 | grep -v "^ *at System\|^ *at Xunit\|^   at \|xUnit.net\|Restored\| -> " | tail -60; done
