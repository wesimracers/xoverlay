set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~Cockpit|FullyQualifiedName~GapTests" 2>&1 | grep -E "\[[0-9]+ s\]|\[[0-9]+ m|Total|Passed:|Failed" | sort -t[ -k2 -rn | head -40; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~PanelTests" 2>&1 | grep -E "\[|Total|Passed:|Failed" | head
